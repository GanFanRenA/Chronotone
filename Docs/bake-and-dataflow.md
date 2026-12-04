# 烘焙与数据流

> 讲清楚三件事：**数据存在哪三层**、**烘焙到底做了什么**、**时间（偏移/起点/检查点）怎么算**。
> 基准 `b220acd` / 2026-12-04；相关代码：`Assets/Scripts/Charts/ChartPlayer.cs`、`Assets/Scripts/Player/PerfectRoute.cs`、
> `Assets/Scripts/Timing/*`、`Assets/Editor/ChartSerializer.cs`。

---

## 目录

- [1. 三层数据](#1-三层数据)
- [2. 烘焙流程](#2-烘焙流程)
- [3. 时间与偏移模型](#3-时间与偏移模型)
- [4. 开局起点（红线）](#4-开局起点红线)
- [5. 检查点与死亡回溯](#5-检查点与死亡回溯)
- [6. JSON 往返](#6-json-往返)
- [7. 故障排查表](#7-故障排查表)
- [8. 资产清单](#8-资产清单)

---

## 1. 三层数据

| 层 | 载体 | 内容 | 进 git？ | 可再生？ |
| --- | --- | --- | --- | --- |
| **A. 场景（编辑源）** | `<关卡>.unity` | `NodeMarker`（beat/action/gravity/auto/visible/tapMode/strength/Y）、Tilemap、舞台动画、`ChartPlayer` 元数据 | ✅ 工程内部 | 可由 JSON 重建节点 |
| **B. 烘焙产物** | `<场景名> Baked.asset` | `NodeData[]`（用 X/Y 补齐）+ `PerfectRouteSample[]` | ✅（当前仓库里就在） | ✅ 随时重烘焙 |
| **C. JSON 真源** | `*.json` | 节点 + BPM + 视效 + 谱面偏移 | ✅ | 手工/工具生成 |

> 设计文档 [`chart-authoring-design.md`](chart-authoring-design.md) 把 JSON 定为「唯一可移植真源」，
> 但**当前实际状态是「场景为主、JSON 为辅助」**：只有 `Assets/ChartJson/HotAbnormal(Remix).json` 一份，
> 且是旧格式（见 §6.3）。这一点不要被设计文档误导。

### 为什么烘焙产物不写在场景里

`ChartPlayer` 的注释与 `BakedStageData` 的类注释都写了原因：上万个 `PerfectRouteSample` 直接内联在场景/预制体实例上时，
Unity 会写成**逐元素覆盖**，`.unity` 膨胀到十几 MB、打开几十秒。因此：

- `ChartPlayer` 只保存一个 `bakedData` 引用；
- 旧的 `bakedNodes` / `bakedTrackSamples` 内联字段**仅为迁移保留**；
- 迁移入口：`ChartPlayer.MigrateLegacyBakedData()`（Inspector 按钮 / `ChartUnpackMigration` 自动调用）。

---

## 2. 烘焙流程

### 2.1 触发方式

- `ChartPlayer` Inspector 底部 **`Bake Stage`** 按钮（Play 模式下禁用）。
- 组件右键菜单 **`Bake Stage`**（`[ContextMenu]`）。

### 2.2 步骤与校验

```text
Bake()
 ├─ 1. 若在 Play 模式 → 直接返回（不会运行）
 ├─ 2. TryCollectNodes()
 │     ├─ 需要 bpmTimeline
 │     ├─ scanRoot 下取「启用的」NodeMarker；0 个则报错
 │     ├─ EnsureNodeDataMigrated() + UpdatePos()
 │     ├─ 按 (beat, order) 排序；写 index / 重命名 Node_{i}:{beat}_{order} / 重排 sibling
 │     ├─ 生成本地 NodeData[]（含 position、deltaX）
 │     ├─ 校验长按邻接：最后一个节点是长按 / 相邻长按 → 报错中止
 │     └─ 校验 Linear 邻接：最后一个节点是 Linear / 与下一节点同拍 → 报错中止
 ├─ 3. TrySimulateRoute()
 │     ├─ 需要场景里有 Player + PhysicsActionMode + BoxCollider2D
 │     ├─ 计算 endSongTime = max(最后节点秒, clip.length - TotalOffset) + max(1, 2×fixedDeltaTime)
 │     ├─ 用当前 PhysicsActionMode 参数构造 PerfectRouteConfig
 │     ├─ 构建 StageCollisionPresence（飞入/飞出平台的在场窗口）
 │     ├─ PerfectRouteBuilder.Build(...)
 │     ├─ 失败（受阻/未完成）→ 报错并中止
 │     └─ 校验首点：时间 = -TotalOffset、位置 = 玩家起点，否则报错中止
 ├─ 4. GetOrCreateBakedDataAsset()
 │     └─ 路径 = 场景同级的 "<场景名> Baked.asset"；场景未保存则报错
 ├─ 5. data.SetData(nodes, samples, blocked, complete, 节点签名, BPM 签名, 物理签名) + SaveAssets
 ├─ 6. bakedData = data；清空旧内联数组；NotifyBakedDataChanged()（标记场景/预制体脏）
 └─ 7. 日志：节点数 / 样本数 / 资产路径
```

### 2.3 烘焙时用到的「当前值」

这些值会被**写死**进产物，之后改动不会自动同步：

| 写入值 | 来源 | 改动后果 |
| --- | --- | --- |
| 每个节点的 X | `BpmTimeline.DistanceAtBeat` | 改 BPM/speed 后轨道与场景节点 X 不一致（节点会被 `UpdatePos` 重排，但轨道采样不变） |
| 首样本时间 | `-TotalOffsetSeconds`（设备偏移 + 谱面偏移） | **不需要重烘焙**：运行时偏移改变会让判定与轨道一起随 `SongTime` 平移（H-01 已修复） |
| 跳跃高度/重力/角速度/受阻窗口等 | `GameSettings` + `PhysicsActionMode` | 改物理参数后轨道不变，自由物理变了；Chart Timeline 会提示「物理参数已修改」（H-02 已修复） |
| 平台在场窗口 | 场景里 `StageFlyAnimation` 的拍点与 `collideDuringFly` | 改动画拍点后必须重烘焙，否则轨道会穿过/绕开平台 |
| 采样密度 | `Time.fixedDeltaTime` | 改 Fixed Timestep 后建议重烘焙（运行时跟轨读采样，不受影响；自由物理步长会变） |
| 签名 | 烘焙时的节点 / BPM / 物理参数 | 用于 Chart Timeline 判断「烘焙过期」；旧版产物没有签名 |

> **烘焙过期提示**：`Bake` 会把节点 / BPM / 物理参数的签名写进 `BakedStageData`；
> 打开 Chart Timeline 后，工具栏下方每 0.5 秒比对一次并显示「当前铺面烘焙过期：…」。
> 运行时**不会**因为过期而报错或停止（按项目要求，提示统一放在 Chart Timeline）。

### 2.4 免烘焙试玩（`noBakePlaytest`）

- 进入 Play 时 `ChartPlayer.Awake` 调 `PrepareRuntimePreview()`：用当前场景 `NodeMarker` 在内存里重跑 `TryCollectNodes` + `TryBuildRoute`。
- 不写资产、不需要保存场景；轨道被阻挡/未完成时只警告，并沿用已生成的样本继续跟轨。
- 仍需场景里有 `Player` + `PhysicsActionMode` + `BoxCollider2D`。
- 编辑器里勾选后 Inspector 会显示说明；自动模式由 `GameSettings.autoModeEnabled` 控制。
- 代价：每次进 Play 都要跑一遍模拟（200+ 节点约数秒），不适合反复调参。

---

## 3. 时间与偏移模型

### 3.1 两层偏移

```text
TotalOffsetSeconds = GameSettings.DeviceOffsetMilliseconds / 1000
                   + ChartPlayer.ChartOffsetMilliseconds / 1000
```

| 偏移 | 作用范围 | 典型用途 |
| --- | --- | --- |
| `DeviceOffsetMilliseconds` | 全局（`Resources/GameSettings.asset`） | 设备音频/输入延迟补偿 |
| `ChartOffsetMilliseconds` | 单谱面（`ChartPlayer` 字段，进 JSON） | 该曲目音画对齐微调 |

### 3.2 时钟定义

```text
t         = 音频已播放时间（PlayScheduled 起算）
SongTime  = -TotalOffsetSeconds + t
```

因此：

- 拍点 `b` 落在**音频** `BeatToSeconds(b) + TotalOffsetSeconds` 处；
- `TotalOffsetSeconds > 0` → 谱面（节点、轨道、判定）整体**晚于**音乐（与工具提示一致）；
- 调度等待期 `t < 0` → `SongTime` 为负，此时 `Player.Update` 直接返回（不采输入、不记运动）。

### 3.3 偏移与烘焙：不需要重烘焙

`PerfectRouteBuilder.Build` 的 `startSongTime = -TotalOffsetSeconds`，所以首样本时间就是「烘焙时的 `-TotalOffset`」。
运行时的锚点校验**只比较位置**：

```text
|Samples[0].Position - Player.OriginalPosition|² <= 0.000001
```

时间不参与校验。原因：`SongTime` 同时驱动判定与轨道采样，

```text
判定：SongTime == BeatToSeconds(beat) 时结算
轨道：TrySampleAt(SongTime)
```

偏移改变 → 两者一起平移 → 判定与画面始终自洽；偏移本来就是「谱面相对音乐」的延迟。
**因此调设备偏移 / 谱面偏移都不需要重新烘焙**（H-01 以前报错是校验写错）。

> 唯一需要注意的边角：偏移变大时，轨道最后会先于音频结束（角色在曲尾停住），
> 偏移变小时会略微跳过轨道开头；这属于偏移语义本身，不影响判定对齐。

---

## 4. 开局起点（红线）

编辑器 → 运行时：

```text
Chart Timeline（试听/红轴）
   └─ ChartPlayer.SetEditorPlayStartBeat(player, beat)
         → SessionState.SetFloat("Chronotone.ChartTimeline.StartBeat.<url-encoded 场景路径>", beat)

进 Play → Player.Awake → ResolvePlaybackStartBeat()
   ├─ TryConsumeEditorPlayStartBeat：读到即擦除（一次性）
   ├─ 夹取到 [0, SecondsToBeat(clip.length - 0.001 - TotalOffset)]
   ├─ 找最后一个 beat < startBeat 的节点 → playbackStartNodeIndex
   │     └─ 找到：实际起点改为该节点的 beat
   └─ 没找到：plays from OriginalPosition，位置用 ChartMotionTimeline 在该 beat 采样
```

`BeginPlayback()`：

- 起点在 0 且无前序节点：`SongClock.Schedule(lead, TotalOffset)`，音频 `time=0`；
- 否则：`SongClock.Seek(lead, startSongTime)`，音频 `time = startSongTime + TotalOffset`（夹到 `clip.length - 0.001`）。

注意：

1. 红线落在两个节点之间时，**实际从上一个节点开始**（`playbackStartBeat` 被改写为该节点 beat），
   玩家看到的起始时间可能比红线早。
2. SessionState 是**编辑器会话级**：关掉 Unity 就没了；键按场景路径区分，未保存场景键为空字符串（多场景会互相覆盖）。
3. 红线起点会跳过起点之前的节点（`BasicJudgement` 把它们标为已判），因此不会补判。

---

## 5. 检查点与死亡回溯

### 5.1 检查点来源

| 节点 | 何时保存 |
| --- | --- |
| `action = Respawn` 且 `auto = true` | `Player.ProcessDueNodes` 越过该节点时 |
| `action = Respawn` 且 `auto = false` | 判定成功（Perfect/Great）时 |

没有检查点 → 回退到 `playbackStartPosition` / `playbackStartSongTime`（红线起点）。

**西西弗斯模式**（`GameSettings.sisyphusMode`，默认关）：上面两条都**失效**，不再保存 `Respawn` 检查点。
死亡时改为「时间回溯」：

```text
cutoff = 死亡时刻 - 4 秒
检查点 = 最后一个 nodeTime <= cutoff 的节点（节点按 beat 升序）
       → 若它早于本次播放起点，则夹到播放起点
       → 若它越过「下一个未判定节点」，则夹到该节点之前（防止漏判被白送）
       → 若它是长按头，再往前退一个节点（避免尾判退化成普通点击）
位置 = 该时刻的完美轨道采样（取不到才退回 NodeData.position）
该节点视为已判定：ResetFromCheckpoint(index) 会把 i <= index 全部标成已判
```

死亡时不足 4 秒（cutoff 早于第一个节点）→ 回退到播放起点。

### 5.2 回溯时序

```text
TriggerDeath(reason)
 ├─ Debug.Log("[死亡] ...")
 ├─ DeathOccurred?.Invoke(reason)          // HUD
 └─ BeginDeathRewind()
      ├─ TryBuildCheckpoint：节点位置 = NodeData.position（西西弗斯模式用轨道采样）；时间 = BeatToSeconds(beat)
      ├─ rewindStartSongTime = 当前 SongTime
      ├─ audioSource.Pause()（如果正在播）
      ├─ BasicJudgement.Pause()  → blocked = true，清空输入队列/长按
      └─ 行动模式 SetControlLocked(true)
   ↓ respawnDelaySeconds（unscaled，暂停期间不前进）
BeginRewindAnimation
 └─ 拼路径：[检查点] + 记录的运动样本(检查点之后, 死亡之前) + [当前位置]
   ↓ rewindDurationSeconds（unscaled）
RespawnToLatestCheckpoint
 ├─ audioSource.time = clamp(检查点秒 + TotalOffset)
 ├─ BasicJudgement.ResetFromCheckpoint(检查点节点)
 ├─ 行动模式 RespawnTo(检查点位置, 检查点秒, 节点索引)
 ├─ trackEnabled = true；nextDueNodeIndex = 节点 + 1
 ├─ 清空运动历史
 └─ SongClock.Seek(lead, 检查点秒) + PlayScheduled
```

### 5.3 重新同步（Resync）

- 舞台动画：`StageAnimationDriver` 检测到 beat 回跳 → 全量 `Resync`（每个组件 `ApplyAt(songTime)`）。
- 视效：`StageVfxDriver` 每帧都按 `SongTime` 求值，天然回到正确状态。
- 判定：`judged[]` 重置为「检查点节点之前已判」，检查点节点本身视为已消费。
- 表现：`PlayerVisualFeedback` 在 `IsControlLocked` 时清空回轨滑动；音频与时钟同时 Seek，保证下一拍对齐。

---

## 6. JSON 往返

### 6.1 入口

| 位置 | 菜单 |
| --- | --- |
| `ChartPlayer` 组件右键 | `导出 Chart JSON…` / `导入 Chart JSON…` / `导出到 Assets/Charts/ 目录` |
| 顶部菜单 `Window/Rhythm` | `导出选中 ChartPlayer JSON…` / `导入 Chart JSON 到选中 ChartPlayer…` |

### 6.2 导入行为（覆盖式）

```text
ApplyDocument
 ├─ Undo 分组 "Import Chart JSON"
 ├─ BPM：整段替换；空则回退 120/5；首段 beat != 0 只警告
 ├─ 节点：删除 scanRoot 下「启用中的」NodeMarker，再按 beat/order 实例化 Node.prefab
 │     └─ 写入 beat/order/action/gravity/auto/visible/tapMode/strength/positionY
 ├─ 视效：清空 VfxEvents 后重建
 ├─ 谱面偏移：写回 ChartPlayer.chartOffsetMilliseconds
 ├─ ClearBakedData()：bakedData = null + 清内联数组（**不会删除旧 Baked.asset**）
 └─ UpdatePos(0) + 标脏
```

**导入不会**：恢复 `song.id`、恢复舞台动画/Tilemap、删除旧烘焙资产、重置节点命名与 sibling 顺序（这些在下一次 `Bake` 或试玩时才补齐）。

### 6.3 仓库现状（2026-12-04）

| 事实 | 说明 |
| --- | --- |
| 只有 `Assets/ChartJson/HotAbnormal(Remix).json` | 其余三首（CityBlue / Glaxiation / LamentRain）没有 JSON |
| 该文件是**旧格式** | 含已删除的 `rhythmSegments`；节点有 `segmentTemplateId/segmentInstanceId/segmentTemplateNodeIndex`；**没有 `tapMode`**；`vfx` 为空 |
| 导出默认目录是 `Assets/Charts/` | 仓库实际用 `Assets/ChartJson/`；`Assets/Charts/` 目前不存在（导出时会创建） |
| 导入不校验 `schemaVersion` | 未来格式升级只能靠字段容错 |

→ 详见 H-11 / H-13。再次导入该旧 JSON 会按当前结构重建（旧字段被忽略），但导出的新文件将不含 `rhythmSegments`，
产生一次性大 diff；建议先决定「JSON 放哪个目录、旧文件是否重导」。

---

## 7. 故障排查表

| 现象 / 报错 | 原因 | 处理 |
| --- | --- | --- |
| `ChartPlayer 未配置 AudioClip 或 BpmTimeline（关卡元数据）。` | 字段为空 | 补 `clip` 与 `bpmTimeline` |
| `关卡尚未烘焙：请先在编辑器里对 ChartPlayer 执行 “Bake Stage”…` | `bakedData` 为空或 `HasRoute` 为假 | 执行 Bake，或勾选免烘焙试玩 |
| `构建节点需要先配置 BpmTimeline` | Bake 时 `bpmTimeline == null` | 补 BPM 段 |
| `构建节点已取消：扫描范围内没有任何启用的 NodeMarker。` | `scanRoot` 选错 / 节点全被禁用 | 检查 `scanRoot` 与节点 `active` |
| `长按节点 Node_i 是最后一个节点…` / `相邻均为长按…` | 长按邻接非法 | 改 `tapMode` 或补节点 |
| `直线运动节点 Node_i 是最后一个节点…` / `在同一拍…` | Linear 邻接非法 | 补下一节点或改拍点 |
| `构建轨道需要 Player、PhysicsActionMode 和 BoxCollider2D。` | 场景里没有 Player 或缺组件 | 补 Player 实例 |
| `轨道构建失败…移动受阻（横向被挡，或直线运动被平台挡住）` | 平台挡路 / Blocking Layers 配错 | 按日志里的物体名与法线调整平台或层 |
| `轨道首点必须等于角色起点和歌曲起始时刻。`（Bake 时） | 玩家起点/偏移与模拟起点不一致 | 检查 Player 初始位置；确认偏移 |
| `烘焙轨道首点位置与角色起点不一致…`（运行时） | 角色被移动过，或产物来自别的场景 | 把角色放回原位，或重烘焙 |
| `Player 没有绑定 ChartPlayer，或关卡未配置 / 未烘焙` | `chartPlayer` 为空或未烘焙 | 绑定并 Bake |
| `Player 缺少 AudioSource 组件` / `Player 缺少 BasicJudgement 组件` | 预制体缺组件 | 补组件 |
| `场景缺少 StageAnimationDriver…`（警告） | 场景没有调度器 | 在常驻物体上挂 `StageAnimationDriver` |
| `StageVfxDriver 找不到 CinemachineBasicMultiChannelPerlin` | 相机上没有噪声组件 | 在 CinemachineCamera 上加并赋 NoiseProfile |
| 节点 X 与时间轴对不上 | BPM/speed 改了但没刷新位置 | 时间轴里改 BPM 会自动 `QueueUpdatePos`；否则右键 `Bake`/重开窗口 |
| 改完偏移后判定仍偏 | 偏移值本身没对齐（设备延迟 / 谱面延迟） | 微调 `deviceOffsetMilliseconds` 或 `ChartOffsetMilliseconds`，不需要重烘焙（§3.3） |

---

## 8. 资产清单

| 路径 | 类型 | 说明 |
| --- | --- | --- |
| `Assets/Scenes/Music/<曲名>.unity` | 场景 | 一场景一关卡 |
| `Assets/Scenes/Music/<曲名> Baked.asset` | `BakedStageData` | 烘焙产物，与场景同名同目录 |
| `Assets/ChartJson/<曲名>.json` | JSON | 现有的唯一一份（旧格式） |
| `Assets/Charts/` | 目录 | 导出默认目录，**当前不存在** |
| `Assets/Resources/GameSettings.asset` | `GameSettingsSO` | 全局参数 |
| `Assets/Resources/NodeAppearance/NodeAppearanceSet.asset` | `NodeAppearanceSet` | 节点配色 |
| `Assets/Prefabs/Node.prefab` | 预制体 | 节点（含 `Sprite/Apperance` 与 `GravityNode` 子物体） |
| `Assets/Prefabs/Scene/Player.prefab` | 预制体 | 玩家（判定/物理/表现/音频） |

---

*相关文档：[`runtime-systems.md`](runtime-systems.md)、[`chart-authoring-design.md`](chart-authoring-design.md)、[`hazards-and-bugs.md`](hazards-and-bugs.md)。*
