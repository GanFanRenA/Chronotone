# Chronotone 运行时系统手册

> 覆盖 `Assets/Scripts` 全部 39 个脚本（基准 `3e6deb3` + 西西弗斯模式 + Combo 连击提示，2026-12-04 审计）。
>
> 与 [`implementation-summary.md`](implementation-summary.md) 的分工：那份是「已实现功能清单 + 横向对比建议」，
> 这份是「按调用路径的工程手册」——改了代码该看哪里、运行时谁先谁后、哪些规则不能破。
>
> 看不到的东西：场景里组件怎么挂、坐标多少，不在本文范围（场景问题需在编辑器核对）。

---

## 目录

- [1. 运行时对象图](#1-运行时对象图)
- [2. 生命周期与执行顺序](#2-生命周期与执行顺序)
- [3. 模块速查表](#3-模块速查表)
- [4. 逐模块说明](#4-逐模块说明)
- [5. 必须维持的不变量](#5-必须维持的不变量)
- [6. 事件与扩展点](#6-事件与扩展点)
- [7. 扩展清单](#7-扩展清单)
- [8. 已知问题索引](#8-已知问题索引)

---

## 1. 运行时对象图

```text
场景
├─ ChartPlayer（关卡元数据；通常挂在 Chart / 关卡根物体）
│   ├─ clip / bpmTimeline / chartOffsetMilliseconds
│   ├─ bakedData → "<场景名> Baked.asset"（ScriptableObject）
│   ├─ vfxEvents[]  → StageVfxDriver 读取
│   └─ scanRoot → NodeMarker × N（节点；X 由 beat 派生）
│
├─ Player（角色）
│   ├─ BasicJudgement ── BasicJudgementFeedback（子物体；对象池）
│   ├─ PhysicsActionMode（PlayerActionMode 的具体实现）
│   ├─ PlayerVisualFeedback（挂在 VisualRoot，只改表现）
│   ├─ PlayerGroundTrail（着地拖尾；复用子 SpriteRenderer）
│   ├─ Rigidbody2D(Kinematic) + BoxCollider2D
│   └─ AudioSource（音乐 PlayScheduled + 判定成功音 PlayOneShot）
│
├─ StageAnimationDriver（场景唯一）
│   ├─ StageFlyAnimation × N       （物体飞入 / 飞出）
│   └─ StageDisplayAnimation × N   （Tilemap / Sprite / TMP 淡入淡出）
│
├─ StageVfxDriver（场景唯一）
│   ├─ CinemachineBasicMultiChannelPerlin（屏幕震动）
│   └─ CinemachineCamera（锁定 / 旋转 / 缩放）
│
├─ GameplayConsole（Canvas 的 Console 上，滚动日志；同级 ConsoleData 计数条）
├─ GameplayStatPanel（Canvas 的 StatPanel 上，Revive / Time 状态）
├─ GameplayPauseMenu（Canvas 上的暂停键 + PausePanel：Resume / Restart / Quit）
├─ PerfectRouteLine（可选，运行时画整条轨道）
└─ RhythmModeOverlay（CanvasPrefab 的 RhythmMode 节点上，运行时自初始化；屏幕下方居中的滚动节奏条）
└─ GameplayComboDisplay（CanvasPrefab 的 Combo 节点上，运行时自初始化；屏幕中上方的连击提示）
└─ JudgementVignette（CanvasPrefab 的 Canvas 根节点上，运行时自初始化；判定时全屏边缘晕影闪一下）
└─ ComboEdgeParticles（CanvasPrefab 的 Canvas 根节点上，运行时自初始化；连击阈值触发四边飘散粒子）
```

数据流一句话：

```text
NodeMarker(场景) --Bake--> NodeData[] + PerfectRouteSample[] --写入--> BakedStageData(资产)
                                                                  │
运行时：ChartPlayer.Nodes / CreateBakedRoute() ←──────────────────┘
         ↓                          ↓
   BasicJudgement（beat→秒）   PhysicsActionMode（跟轨采样）
         ↓                          ↓
      Player（判定结果→跟轨/脱轨/死亡回溯）
```

---

## 2. 生命周期与执行顺序

> Unity 不保证同一场景内不同物体之间 `Awake`/`Start` 的先后。下表按**阶段**列，同一列内的顺序不可依赖。

### 2.1 静态缓存重置（进入 Play 前）

| 调用 | 脚本 | 作用 |
| --- | --- | --- |
| `RuntimeInitializeOnLoadMethod(SubsystemRegistration)` | `ChartPlayer.ResetScenePlayerCache` | 清空 `FindScenePlayer` 缓存，避免关闭 Domain Reload 时拿到上一次会话的已销毁引用 |
| `RuntimeInitializeOnLoadMethod(SubsystemRegistration)` | `StageAnimationDriver.ResetDriverCache` | 同上，清空 `FindDriver` 缓存与「已确认没有 driver」标记 |
| `RuntimeInitializeOnLoadMethod(SubsystemRegistration)` | `AudioEngineWarmer.ResetForNewSession` | 复位 `warmed` 标记，保证新会话仍会做一次音频引擎预热 |

### 2.2 Awake

| 脚本 | 做什么 | 失败时 |
| --- | --- | --- |
| `ChartPlayer` | 校验 `clip` + `bpmTimeline`；`noBakePlaytest` 时在内存重建轨道；校验 `HasBakedTrack`；`EnsureNodeDataMigrated()`；`RefreshNodeAppearances()` | 打 `Debug.LogError` 并 `enabled = false` |
| `NodeMarker` | 找节点 `SpriteRenderer` 与重力圆心；按 `NodeAppearanceSet` 上色；按 `visible` 显隐 | 无 renderer 时静默跳过；重力节点找不到圆心时警告一次 |
| `Player` | `AudioEngineWarmer.WarmUpOnce()`（会话级一次性，预热音频引擎）；记录 `OriginalPosition/Rotation`；要求同物体有 `BasicJudgement`；订阅 `BasicJudgement.JudgementResolved`；初始化行动模式；`ResolvePlaybackStartBeat()`（读编辑器红线） | 缺 `BasicJudgement` → 禁用 |
| `BasicJudgement` | 读判定窗（`GameSettings`）；找 `BasicJudgementFeedback` | 缺 Feedback → 报错并禁用 |
| `BasicJudgementFeedback` | 读反馈尺寸；缓存特效模板；建对象池（`effectPoolSize`） | 无 Sprite 时用 1×1 白图兜底 |
| `PhysicsActionMode` | 读 `GameSettings` 物理参数；`Rigidbody2D` 设为 Kinematic、`simulated=false`、插值、连续检测；构建 `ContactFilter2D` | 缺 Rigidbody / BoxCollider2D → 报错 |
| `StageAnimationDriver` | 写静态缓存；解析 `chartPlayer` → `player` | 无 |
| `StageFlyAnimation` / `StageDisplayAnimation` | 解析时间源；记录原始 `localPosition` / 目标与基础颜色 | 无 |
| `StageVfxDriver` | 解析 `chartPlayer` / `player` | 无 |
| `GameplayConsole` | 记录容器（默认自身 `RectTransform`） | Start 里再校验 |
| `GameplayStatPanel` | 记录容器（默认自身 `RectTransform`） | Start 里再校验 |

### 2.3 Start

| 脚本 | 做什么 |
| --- | --- |
| `ChartPlayer` | `HoldRouteVisuals.Create(this, CreateBakedRoute())`：为每个长按段生成半透明 `LineRenderer`（全曲常显）；`NodeRulerVisuals.Create(this)`：标尺线（越过节点后该段转为「角色 → 下一节点」实时线，见 §4.6） |
| `Player` | 校验 `chartPlayer` / `Clip` / `BpmTimeline` / `HasBakedTrack`；初始化节点队列；准备 `AudioSource`；启动 `CountdownThenBeginPlayback` 协程：并行加载音频 + 显示 3 秒倒数（锁输入），归零后 `BeginPlayback()` |
| `BasicJudgement` | 用 `BeatToSeconds` 建 `noteTimes[]` 与 `judged[]`；把播放起点之前的节点标为已判 |
| `StageFlyAnimation` / `StageDisplayAnimation` | `ApplyState(double.NegativeInfinity)` 设置初始态（未开始任何动画） |
| `PerfectRouteLine` | 沿烘焙轨道生成整条线（受 `maxPoints` 抽稀） |
| `GameplayConsole` | 找 `Player` / `BasicJudgement`；`TMP_Settings.LoadDefaultSettings()`；预热字体与对象池；绑定 `ConsoleData` 计数文本并清零；订阅事件 |
| `GameplayStatPanel` | 找 `Player`；`TMP_Settings.LoadDefaultSettings()`；解析字体；创建/复用 `Revive` `Time` 文本；自动禁用同物体上的 `GameplayConsole` |
| `GameplayComboDisplay` | 找 `Player` / `BasicJudgement`；解析字体；创建/复用 `ComboNum` `Label` `PerfectCombo` 文本并初始隐藏 |

> `Player.Start` 与 `ChartPlayer.Start` 的先后不确定：`Player.Start` 只读 `bakedData`，不依赖 `HoldRouteVisuals`，所以安全。

### 2.4 Update（每帧）

| 脚本 | 行为 |
| --- | --- |
| `Player` | 音频未真正开始 → 直接返回。回溯 `Waiting`（按 `respawnDelaySeconds` 计时）/ `Playing`（推进倒放）期间只走回溯；正常播放时 `RecordMotion()` + `basicJudgement.CaptureInput()` |
| `StageAnimationDriver` | `SongTime → beat`，推进离散事件与区间；`beat` 回跳（死亡回溯）时全量 `Resync` |
| `StageVfxDriver` | 震动 / 镜头锁定 / 镜头旋转 / 镜头缩放，全部按 `SongTime` 求值（幂等，可回跳） |
| `StageFlyAnimation` / `StageDisplayAnimation` | **只有在没有 `StageAnimationDriver` 时**才自己每帧 `Update`（回退路径） |
| `GameplayConsole` | 条目淡入、上浮、淡出、回收；`ConsoleData` 计数按节点去重刷新 |
| `GameplayStatPanel` | 每帧刷新 `Revive`（`Player.ReviveCount`）与 `Time`（`mm:ss.ff`） |
| `GameplayComboDisplay` | 每帧读 `BasicJudgement.Combo/PerfectCombo`，按阈值显示/换色；连击增加时弹跳、跨升阶阈值猛烈跳、断连时抖动淡出 |
| `RhythmModeOverlay` | 每帧按 `Player.SongTime → beat` 定位窗口内节点，节点从右向左滚动；判定线旁常驻文字原地刷新最新评价（连续相同 `评价*N` 白色并放大回弹，换评价旧文字滑出淡出） |
| `GameplayPauseMenu` | `Esc` / 暂停键切换面板；暂停时停 `Time.timeScale`，恢复时重排音频；Restart / Quit 经 `AsyncSceneLoader` 异步切换场景 |
| `BasicJudgementFeedback` | 弹字/碎片/叉号/早晚回声动画 |
| `PlayerVisualFeedback`（LateUpdate） | 输入脉冲、Perfect 锁定、早晚反应、命中后回轨滑动 |
| `PlayerGroundTrail`（LateUpdate） | 着地移动时溅出方块拖尾 |

### 2.5 FixedUpdate（`Player` 统一驱动）

```text
Player.FixedUpdate（playbackStarted && !IsControlLocked && 音频已开始）
 ├─ ProcessDueNodes(songTime)        // 推进 nextDueNodeIndex；auto Respawn 存检查点
 ├─ BasicJudgement.Tick(songTime)    // 处理按键/松开队列、自动模式、过期 Miss
 ├─ ReleaseTrackForUnconsumedDueNode // 正拍已过仍未被消费 → 脱轨
 └─ currentActionMode.FixedTick(...) // 跟轨采样 or 自由物理
```

`BasicJudgement` **没有自己的 Update/FixedUpdate**，全部由 `Player` 调用——这是「同一时刻只有一条判定/输入通路」的设计。

### 2.6 死亡回溯时序

```text
Miss / 连续空按×3 / 连续 Bad×3 / 脱轨受阻
   ↓
Player.TriggerDeath → DeathOccurred 事件（HUD 记录）
   ↓
BeginDeathRewind：选定检查点 → 暂停音频 → BasicJudgement.Pause() → 行动模式锁控制
   ↓ respawnDelaySeconds（unscaled）
BeginRewindAnimation：用运动历史拼回溯路径
   ↓ rewindDurationSeconds（unscaled）
CompleteDeathRewind → RespawnToLatestCheckpoint
   ├─ 音频 Stop + `time = 检查点秒 + TotalOffset` + PlayScheduled
   ├─ BasicJudgement.ResetFromCheckpoint(检查点节点)
   ├─ 行动模式 RespawnTo(位置, 歌曲时间, 节点)
   ├─ trackEnabled = true，nextDueNodeIndex = 节点+1
   └─ SongClock.Seek（SongTime 回到检查点）
```

---

## 3. 模块速查表

| 目录 | 脚本 | 一句话职责 |
| --- | --- | --- |
| `Node` | `NodeData.cs` | 运行时节点数据 + 动作/重力/点击方式枚举 + 旧数据迁移 |
| | `NodeMarker.cs` | 场景里的节点：编辑源 + 颜色/显隐/重力圆心 + X 自动定位 |
| | `NodeAppearanceSet.cs` | 按动作配色的 `ScriptableObject`（`Resources/NodeAppearance/NodeAppearanceSet.asset`） |
| | `Node.cs` | **遗留**：旧 Chart 体系的拍点标记 |
| `Timing` | `BpmTimeline.cs` | `bpm` 管时间、`speed` 管空间；beat↔秒、beat↔距离换算 |
| | `SongClock.cs` | 唯一 DSP 时钟：`Schedule` / `Seek` / `SongTime` / `Pause` / `Resume` |
| | `ChartMotionTimeline.cs` | 歌曲时间 → 玩家位置（节点间线性插值，仅用于推导起点位置） |
| `Audio` | `AudioEngineWarmer.cs` | 会话级一次性音频引擎预热：播放极短静音让首个 `PlayScheduled` 不因冷启动而晚于谱面 |
| `Player` | `PerfectRoute.cs` | 烘焙轨道：样本、采样、物理模拟器（离线） |
| | `Player.cs` | 播放生命周期、节点队列、判定分发、死亡回溯、行动模式切换 |
| | `PlayerActionMode.cs` | 行动模式基类（Enter/Exit/FixedTick/RespawnTo/SetRewindPose） |
| | `PhysicsActionMode.cs` | 跟轨（`body.simulated=false`）/ 脱轨后自由物理 / 受阻与坠落死亡 |
| | `PlayerVisualFeedback.cs` | 只改 `VisualRoot` 的表现层（不改判定/死亡） |
| | `PlayerGroundTrail.cs` | 着地时的方块拖尾（复用子物体） |
| | `HoldRouteVisuals.cs` | 运行时为长按段生成半透明轨迹线 |
| | `PerfectRouteLine.cs` | 运行时整条轨道线（可选组件） |
| | `DeathReason.cs` | 死亡原因枚举（HUD 展示用） |
| `Judgement` | `BasicJudgement.cs` | 判定窗、输入采集、长按状态机、空按/Bad 连击、检查点重置、最高连击累计 |
| | `JudgementResult.cs` | 判定结果结构 + `JudgementGrade` |
| | `BasicJudgementFeedback.cs` | 判定弹字/碎片/叉号/早晚回声（对象池） |
| | `GameplayScore.cs` | 结算得分规则（纯函数）：节点分 / 完整度分 / 连击分 + `GameplayScoreResult` |
| `Charts` | `ChartPlayer.cs` | 关卡元数据、烘焙入口、节点迁移、位置刷新、红线起点 |
| | `BakedStageData.cs` | 烘焙产物资产（节点 + 采样） |
| | `BeatMapping.cs` | `BeatAnchor` / `IBeatMappable`（编辑器统一平移拍点） |
| | `ChartDocument.cs` | JSON 数据模型 + `ChartJson` 序列化设置 |
| | `NodeRuler.cs` | 标尺共享几何/格式化（曼哈顿折线、Y/Beat 差、格式化） |
| | `NodeRulerVisuals.cs` | 运行时标尺线（相邻节点 Y 虚线 + Beat 实线；越过节点后该段转「角色 → 下一节点」实时线） |
| | `StageAnimationEvent.cs` | 动画事件结构 + `IStageAnimationEventSource` |
| | `StageAnimationDriver.cs` | 场景唯一舞台动画调度器 |
| | `StageFlyAnimation.cs` | 物体飞入/飞出 + 自行门控碰撞体 |
| | `StageDisplayAnimation.cs` | Tilemap / Sprite / TMP 淡入淡出 |
| | `StageCollisionPresence.cs` | 烘焙/预览用的「碰撞体在场时间表」 |
| | `StageVfxEvent.cs` | 视效事件数据（震动/锁定/旋转/缩放） |
| | `StageVfxDriver.cs` | 视效事件运行时驱动（Cinemachine） |
| | `Chart.cs` | **遗留**：旧 Chart 组件 |
| | `ChartPlayerEditor.cs` | `ChartPlayer` 自定义 Inspector（Bake 按钮、烘焙状态、免烘焙试玩）；位于 `Assets/Editor` |
| `HUD` | `GameplayConsole.cs` | 判定/死亡/空按的滚动日志 + `ConsoleData` 计数条 |
| | `GameplayStatPanel.cs` | 状态面板：复活次数（`Player.ReviveCount`）与当前歌曲时间（`mm:ss.ff`），只显示数值 |
| | `GameplayPauseMenu.cs` | 左上角暂停键 + `PausePanel`：点击 / `Esc` 暂停，冻结时钟与音频、停 `Time.timeScale`；面板内 Restart 异步重载当前关卡、Quit 异步返回主菜单 |
| | `GameplayResultPanel.cs` | 结算界面：最后一个可判定节点后按时间自动结算并显示得分详情（总分 / 三个分项 / 各评价数量 / 最高 Combo / 死亡次数）+ 回主菜单按钮 |
| | `GameplayCountdown.cs` | 开局 3 → 2 → 1 倒数显示（文本缺失时运行时兜底创建），归零后隐藏；开播时机由 `Player` 的倒数协程掌握 |
| | `RhythmModeOverlay.cs` | 节奏模式滚动条：挂在 CanvasPrefab 的 RhythmMode 节点上，判定线 + 非 auto 节点滚动 + 常驻判定文字（最新评价 + 连续 `评价*N`，纯显示，不影响流程） |
| | `GameplayComboDisplay.cs` | 连击提示：Combo 数字 + "Combo" 小字，全完美金色 / 否则白色；连击增加时弹跳、跨升阶阈值猛烈跳、断连时抖动淡出；纯显示 |
| | `JudgementVignette.cs` | 判定晕影：挂在 CanvasPrefab 的 Canvas 根节点上，判定时全屏四边方形晕影闪一下（Perfect 金 / Great 蓝 / Bad·Miss 红）；纯显示 |
| | `ComboEdgeParticles.cs` | 连击里程碑四边飘散粒子：Combo>=20 显示、PerfectCombo>=20 金色、>=50 / >=100 / >=200 逐级加密并提速；纯显示 |
| | `SettingsPanelController.cs` | Home 设置面板控制器：面板开合、四页签切换、下拉/开关控件 → 写回 `GameSettingsSO` → 持久化并应用视频 |
| `Settings` | `GameSettingsSO.cs` | 全局判定/播放/偏移/回溯/物理/反馈 + 视频/HUD 开关参数 |
| | `GameSettingsStore.cs` | PlayerPrefs 持久化 + 启动恢复偏好 + 视频应用 |
| `Camera` | `CameraController.cs` | **遗留**：简单跟随相机 |
| `Background` | `BackgroundScroller.cs` | 平铺背景：贴图自动平铺无限延伸，Offset 跟随参照物体滚动（X/Y 比例可分别设置） |

---

## 4. 逐模块说明

### 4.1 节点

#### `NodeData`（运行时缓存）

| 字段 | 说明 |
| --- | --- |
| `beat` / `order` | 拍点与同拍排序（排序键：先 beat 后 order） |
| `action` | `None` / `Jump` / `FastFall` / `Respawn` / `Linear` |
| `gravity` | `None` / `Normal`（反转、保留竖直速度）/ `Reset`（反转、竖直速度清零）。**永远先于同节点动作执行** |
| `auto` | 不判定、不提示；`Respawn + auto` 表示经过即保存检查点 |
| `visible` | 仅运行时隐藏（编辑模式恒显示） |
| `tapMode` | `Tap`（按下即判）/ `Hold`（按住到下一个节点，松开=尾判） |
| `strength` | Jump=起跳速度；FastFall=速度脉冲；Linear=目标 Y；0（非 Linear）=用默认值 |
| `position` / `deltaX` | 烘焙时派生（世界坐标 / 与上一节点的 X 距离） |

派生：`IsManuallyTriggered = !auto`、`IsHold = tapMode == Hold`、
`HasRouteEffect = action∈{Jump,FastFall,Linear} || gravity != None`。

`MigrateLegacy(NodeType, NodeTrigger, ...)` 把旧 `Jump/Respawn/Gravity/FastFall/GravityFastFall/WeakGravity/GravityJump`
映射到新字段；`EnsureMigrated()` 用 `migrated` 标记做一次性迁移。

#### `NodeMarker`（场景编辑源）

- 字段与 `NodeData` 对齐（含 `tapMode`），另有 `index`（排序号）、`deltaX`、`gravityDot`。
- `UpdatePos(x, deltaX)`：只改 X（Y 自由摆放）；返回是否变化，供编辑器 `SetDirty`。
- `ApplyAppearance(set)`：只改 `SpriteRenderer.color`；`ApplyVisibility()`：运行时按 `visible` 开关节点与重力圆心。
- 重力圆心：优先 Inspector 引用，否则按子物体名 `GravityNode` / `GravityDot` 递归查找；缺失且 `gravity != None` 时**只警告一次**。
- 编辑器：`OnValidate` 里做力度非负修正（Linear 除外）、上色、`EditorChanged` 事件、长按/Linear 邻接校验、`QueueUpdatePos(beat)`。

#### `NodeAppearanceSet`

- `TryGetNodeColor` / `TryGetTimelineColor`（按 `NodeAction`）；缺项会自动补齐默认色。
- `EnsureMigrated()` 把旧 `NodeType` 配色迁到 `NodeAction`；`Changed` 事件让场景节点与时间轴刷新。

#### `Node`（遗留）

旧 `Chart` 体系的最小拍点标记（`beat/order/index`），只被 `Chart.Build()` 扫描。当前关卡不使用。

---

### 4.2 时间

#### `BpmTimeline`

```text
BpmSegment { beat, bpm, speed }
  bpm   → 时间轴：beat → 秒（快慢）
  speed → 空间轴：beat → 世界 X（疏密，1 格 = 1 世界单位）
```

| API | 用途 |
| --- | --- |
| `BeatToSeconds` / `SecondsToBeat` | 拍 ↔ 音频秒；**假定首段 `beat == 0`** |
| `DistanceAtBeat` / `BeatAtDistance` | 拍 ↔ 累计世界距离（带前缀缓存） |
| `DistanceBetweenBeats(a,b)` | 两点间距离 |
| `GetSegmentAtBeat` / `SpeedAtBeat` | 查段 |
| `RebuildDistanceCache()` | 段数组变化后必须重建（`UpdatePos`、BPM lane、JSON 导入都会调） |

#### `SongClock`

- `Schedule(lead, chartOffsetSeconds)`：`scheduledSongTime = -chartOffset`，返回应传给 `PlayScheduled` 的 DSP 时刻。
- `SongTime = scheduledSongTime + (dspTime - scheduledDspTime)`；调度等待期为负。
- `Seek(lead, targetSongTime)`：检查点回退用。
- `Pause()` / `Resume(lead)`：暂停冻结 `PlaybackTime` / `SongTime`；恢复用新的 DSP 时刻重新锚定，
  并在 `lead` 前置期内保持冻结，等 `AudioSettings.dspTime` 到达后再继续。
  `dspTime` 在暂停期间仍前进，所以恢复不能直接 `UnPause`，必须重新 `PlayScheduled`。
- 时钟不会自己停：歌曲结束后继续计时（玩法层自行收尾，目前没有收尾逻辑 → 见 H-04）。
- 首个 `PlayScheduled` 的准时性依赖音频引擎已预热：`Player.Awake` 会先跑一次 `AudioEngineWarmer.WarmUpOnce()`
  （见 H-25），避免会话内第一次调度因引擎冷启动而晚于 `dspTime`。

#### `ChartMotionTimeline`

把「歌曲时间 → 位置」建成点列（起点 + 之后的每个节点位置），`Sample` 做线性插值。
只用于「红线从中间开局时，推导玩家应该站在哪」——不参与跟轨（跟轨用 `PerfectRoute`）。

---

### 4.3 轨道（`PerfectRoute`）

#### 数据结构

```text
PerfectRouteSample { time(秒), position, verticalSpeed, angle, grounded, gravityInverted, gravityAccelerationY }
PerfectRoute { Samples, Count, Blocked, IsComplete, TrySampleAt(time, out sample) }
```

`TrySampleAt`：二分 + 线性插值；**时间在末样本之后返回 `false`**（跟轨会就此停住，见 H-04）。

#### `PerfectRouteBuilder.Build(...)`

输入：起点、`startSongTime`、`NodeData[]`、`BpmTimeline`、`PerfectRouteConfig`、`BoxCollider2D`、`Rigidbody2D`、`endSongTime`、可选的「碰撞体是否在场」回调。

模拟规则：

1. `Physics2D.SyncTransforms()`；固定步长 = `Time.fixedDeltaTime`（烘焙时的值）。
2. X 由 `RouteXTimeline` 按节点时刻与节点 X 线性插值驱动。
3. 竖直：`Grounded` 时贴地；离地后按 `Physics2D.gravity.y × gravityScale × 反转` 加速并旋转。
4. 节点动作在**跨过该时刻的那一步之后**应用（跳跃从下一 tick 开始）。
5. 重力先于动作；`Linear` 段单独用 `StepLinear`：X 照常、Y 向目标 Y 直线推进，允许终点落在平台上，中途被挡即「轨道受阻」。
6. 水平受阻需持续 `BlockedCheckWindow` 才算受阻（避免一帧擦碰误判）。
7. 忽略：触发器、自身碰撞体/刚体、带 `NodeMarker` 父级的碰撞体、以及 `colliderActive` 判为不在场的碰撞体。

失败：返回带 `PerfectRouteBuildFailure`（原因 / 时间 / 位置 / 前后节点 / 挡路物体与法线），`ChartPlayer.LogTrackBuildFailure` 负责翻译成人话。

#### `StageCollisionPresence`

烘焙与编辑器预览时，遍历场景根物体上的 `IStageAppearanceAnimation`（目前只有 `StageFlyAnimation`），
按 `CollisionEnterBeat` / `CollisionExitBeat` 生成「碰撞体 → [入场, 退场)」表；
**场景里初始 `enabled == false` 的碰撞体被视为全程不在场**（见 H-05）。

---

### 4.4 玩家与行动模式

#### `Player`

| 成员 | 说明 |
| --- | --- |
| `SongTime` / `AudioHasStarted` / `IsRunning` | 时钟代理 |
| `VisualPosition` | 表现层当前可见位置（含回轨滑动），供反馈锚点 |
| `Nodes` / `ActionModes` / `CurrentActionMode` | 数据与模式 |
| `IsControlLocked` | 回溯期间为真（输入/物理全停） |
| `IsPaused` / `CanPause` | 暂停状态；调度未开始或死亡回溯期间不可暂停 |
| `PausePlayback()` / `ResumePlayback()` | 冻结/恢复歌曲时钟与音频；恢复时按暂停时刻重新 `PlayScheduled` |
| `IsTrackEnabled` / `TrackReleaseNodeIndex` / `TrackReleaseSongTime` | 是否在轨；脱轨起点 |
| `NextDueNodeIndex` | 下一个尚未到达的节点索引（按 beat 升序，**含 auto**）；全部到达时为 `nodes.Count`，供标尺等表现层判断角色正赶往哪个节点 |
| `AutoModeEnabled` / `AutoPlayOffsetMilliseconds` | 透传 `GameSettings` |
| `SwitchActionMode(mode)` / `SwitchActionMode<T>()` | 切换行动模式 |
| `ReportBlockedDeath()` / `ReportJudgementDeath(reason)` | 外部触发死亡 |
| 事件 `DeathOccurred` / `ActionModeChanged` | 扩展点（`Player` 另外内部订阅 `BasicJudgement.JudgementResolved`） |

播放起点：`ResolvePlaybackStartBeat()` 读编辑器红线（`SessionState`），夹到音频可播放范围，
再**吸附到不晚于它的最后一个节点**（`playbackStartNodeIndex`），因此红线落在两节点之间时实际从**前一个节点**开始。

检查点：默认来自 `Respawn` 节点（`auto` 经过即存；手动需 Perfect/Great）。
开启 `GameSettings.sisyphusMode` 后所有 `Respawn` 节点失效，死亡时改为回溯到
「死亡时刻 - 4 秒」之前的最后一个节点（不会越过 `BasicJudgement.NextPendingNodeIndex` 之前，
避免漏判被白送；位置取完美轨道采样；若落在长按头会再往前退一个节点），
该节点视为已判定、不需要重复判定。详见 [`bake-and-dataflow.md`](bake-and-dataflow.md) §5。

#### `PlayerActionMode`

抽象基类，**没有自己的 Update/FixedUpdate**，由 `Player` 驱动：

```text
OnModeEnter / OnModePrepareForPlayback / OnModeFixedUpdate(songTime, dt)
OnModeRespawn(position, checkpointSongTime, checkpointNodeIndex)
OnModeControlLockChanged(locked) / OnModeRewindPose(position, rotation) / OnModeExit
```

#### `PhysicsActionMode`

- 参数全部来自 `GameSettings`（`EnsureSettings` 延迟读取）：跳跃速度、重力缩放、角速度、快坠脉冲、
  坠落死亡距离、地面层/阻挡层、受阻窗口、最小位移、碰撞皮肤、地面探测距离。
- **跟轨**（`Player.IsTrackEnabled`）：只 `TrySampleAt` 后写 `body.position/rotation`，`body.simulated=false`；
  轨道是唯一权威，物理不推进。
- **脱轨**（第一次发现 `IsTrackEnabled == false`）：`BeginFreeMotion()` 从脱轨点采样出水平速度，`body.simulated=true`，
  之后自己做 BoxCast 支撑/阻挡/竖直解算（与烘焙模拟同一套公式）。
- 死亡（均发生在脱轨后）：横向被挡超过 `blockedCheckWindow` → `ReportBlockedDeath()`；
  从脱轨点下落超过 `fallDeathDistance` 且**不在任何节点判定窗内** → `ReportBlockedDeath()`。
- `Awake` 会把 `Rigidbody2D` 强制设为 Kinematic + `simulated=false`。

---

### 4.5 判定

#### `BasicJudgement`

状态机要点：

```text
nextPendingNodeIndex：下一个「可判定」节点（跳过 auto 节点）
holdActive / holdNodeIndex / holdKey / holdIsTouch：长按状态
pendingPresses / pendingReleaseTimes：输入队列（在 FixedUpdate 里消费）
consecutiveEmptyPresses / consecutiveBads：连续失败计数（阈值 3）
combo / perfectCombo：连续成功（Perfect/Great）/ 连续 Perfect 连击计数；Bad/Miss 清零、ResetFromCheckpoint 清零
maxCombo / maxPerfectCombo：本次游玩最高连击 / 最高 Perfect 连击（跨回溯累计、只增不减）
```

- 输入：`CaptureInput()` 每帧扫描 `Keyboard.current.allKeys` 的 `wasPressedThisFrame` 与 `Touchscreen` 每个触点按下；
  **长按期间忽略其它按键按下**，只监听触发长按的那个键（或触摸主触点）的松开。
- 判定：以 `nextPendingNodeIndex` 为准，`|songTime - noteTime|` 落窗 → Perfect / Great / Bad；
  超出 `badWindow` 的按键 → 空按（`EmptyPressed`），3 次 → `DeathReason.ClickTooFast`。
- Miss：`ExpireMissedNotes` 越过 `noteTime + badWindow` 仍未消费 → Miss（Player 立即死亡回溯）。
- 长按：
  - 头：按下即判（Perfect/Great/Bad 都进入长按），记 `holdNodeIndex`。
  - 尾：下一个节点是手动节点时，**松开**作为尾判（同判定窗）；提前松开 → 判 Bad 且 `Derail=true`（脱轨，等下一个窗口恢复）；
    下一个节点是 `auto` 时，越过该节点自动完成长按（无需松开）。
  - 尾判窗已过仍未松开：由 `ExpireMissedNotes` 判 Miss。
- 自动模式：`Tick` 注入「节点时刻 + `AutoPlayOffset`」的虚拟按下；长按尾用同一偏移作为松开时刻。
- 检查点：`Pause()` 阻塞判定并清空队列；`ResetFromCheckpoint(nodeIndex)` 把 `judged` 重置为「节点之前已判」并解除阻塞，同时把 `combo`/`perfectCombo` 清零。
- 连击计数：`Combo`（连续 Perfect/Great）与 `PerfectCombo`（连续 Perfect）对外只读；Perfect 两者 +1，Great 只 `Combo +1` 且 `PerfectCombo` 清零，Bad/Miss 两者清零。
  `MaxCombo` / `MaxPerfectCombo` 记录本次游玩峰值（跨回溯只增不减，供结算连击分使用）。
- 结束回收：最后一个可判定节点 Miss 时由 `Player.HandleJudgement` 跳过死亡回溯（`NextPendingNodeIndex == -1`），
  不再卡在「打完反而被拉回去」；真正的结算改由 `GameplayResultPanel` 按时间自动触发（见 §4.7）。

#### `GameplayScoreCalculator` / `GameplayScoreResult`

结算得分规则（`Assets/Scripts/Judgement/GameplayScore.cs`，纯函数）。总物量 N = 手动触发（非 `auto`）节点数量。

| 分项 | 规则 | 满分 |
| --- | --- | --- |
| 节点分 Precision | 每节点 `900000/N`；Perfect ×1、Great ×0.6、Bad/Miss ×0 | 900000（全 Perfect 恰好等于） |
| 完整度分 Integrity | `50000 − 回溯扣分`，最低 0；第 1 次回溯 −10000，2-3 每次 −2500，4-5 每次 −2000，6-10 每次 −1000，11-20 每次 −500，21-50 每次 −250，51+ 每次 −100 | 50000 |
| 连击分 Resonance | `(最高Combo + 最高PerfectCombo/5) / N × 50000`，上限 50000 | 50000 |

总分 = 三者之和（满分 1,000,000）。回溯次数 = `Player.ReviveCount`（每次死亡回溯重生 +1）。

#### `JudgementResult`

`NoteIndex / Grade / TimeDelta / SongTime / NoteConsumed / Derail / HasNote / IsSuccessfulHit`
（`IsSuccessfulHit = NoteConsumed && (Perfect || Great)`）。

#### `BasicJudgementFeedback`

- `ShowJudgement(grade, worldPos)`：Perfect → 菱形 + 4 碎片；Great → 菱形；Bad → 叉；Miss → 菱形 + 叉。
- `ShowTimingSuccess(result)`：只在有早晚偏差时生成「方向回声」（Perfect 中心 6ms 内不生成）。
- 尺寸 = 参考像素 × `sizeMultiplier` × `worldUnitsPerReferencePixel`；全部走对象池。

---

### 4.6 表现与反馈

| 脚本 | 关键行为 | 注意 |
| --- | --- | --- |
| `PlayerVisualFeedback` | 输入脉冲（上浮 + 弹缩）、Perfect 锁定、早/晚位移与倾斜、命中后「回轨滑动」（默认 0.12s，水平立即对齐）、落地压扁 | 只改 `VisualRoot` 的 `localPosition/Rotation/Scale`；`IsReattaching` 供拖尾避让；`IsControlLocked`（回溯）时清空 |
| `PlayerGroundTrail` | 仅在 `IsRunning && AudioHasStarted && !IsControlLocked && 不在回轨滑动 && IsGrounded` 时生成；按水平位移步长触发；方块受自定义重力 | 需要预先放好子 `SpriteRenderer` 当池；会同步源 Sprite 的材质/排序层/`sortingOrder-1` |
| `NodeRulerVisuals` | `ChartPlayer.Start` 调用（`MonoBehaviour`）；为每对相邻节点画「Y 虚线（Y 差）+ X 实线（Beat 差）」曼哈顿折线，标注 Beat 差文字（整数或 1/2、1/3、1/4、1/8、1/16 分数，假分数转带分数，如 17/16→1 1/16）；越过节点 N 后，N→N+1 段改为「角色实时位置 → 节点 N+1」且**不显示距离**（起点每帧在动）；已越过的段保持隐藏、不再恢复固定标尺，死亡回溯时按 `NextDueNodeIndex` 回退重新显示为静态段；连续相同 Beat 间隔（≥3 节点）上方或下方画括弧并标注几连（上下取「最高点/最低点到首节点 Y 距离」更近的一侧）——数字始终在左端点右边一点，未进入时左端固定/数字为总数，进入后左端跟随角色/数字按严格判定显示剩余数 | 段状态由 `Player.NextDueNodeIndex` 判定（越过的隐藏 / 当前的实时 / 未到达的静态）；括弧相位与剩余数由 `BasicJudgement.NextPendingNodeIndex` 判定；实时段与括弧左端每帧跟随 `Player.VisualPosition`；虚线材质 `mainTextureScale` 按线长实时更新；括弧只在创建时构建一次，之后仅更新受影响分组的左端与数字；括弧线用 `RulerBracketColor`；材质复制自玩家 Sprite；根物体带 `MaterialOwner` 负责销毁材质 |
| `HoldRouteVisuals` | `ChartPlayer.Start` 调用；为每个「长按头 → 下一节点」区段沿烘焙轨道取点，生成半透明 `LineRenderer` | 全曲常显；材质复制自玩家 Sprite（换白图避免拉伸）；根物体带 `MaterialOwner` 负责销毁材质 |
| `PerfectRouteLine` | 挂在空物体上，`Start` 时沿整条烘焙轨道生成线（`maxPoints` 抽稀） | 与 `HoldRouteVisuals` 功能重叠，二选一即可 |

---

### 4.7 HUD

#### `GameplayConsole`

- 挂在 `Canvas` 的 Console（必须 `RectTransform`），`container` 指向 ConsolePanel；运行时自动生成 `ConsoleEntry`
  （背景 `Image` + `TextMeshProUGUI`，两者是子物体，因为同一 `GameObject` 只能有一个 `Graphic`）。
- 布局：Console 与 StatPanel 同在右侧，右缘 `-8`、宽 `240`；Console 高 `127.8`（6 行 × 20，余 7.8），
  `ConsoleData` 计数条在其正下方（`240 × 20`）。条目宽度取容器宽度，文本左右各留 `textPadding`（默认 4），
  使文字右缘与 StatPanel 的 Time 数值对齐。
- 订阅 `BasicJudgement.JudgementResolved` / `EmptyPressed` 与 `Player.DeathOccurred`：
  - Perfect / Early / Late / Too Early / Too Late + 毫秒偏移；
  - 空按不新增行，在同一行累加 `*1/*2/*3`；
  - 死亡显示 `Resynchronize` + 原因（Miss / Click Too Fast / Continuous Bad / Out of Track）。
- 新条目直接在底部行淡入（`fadeInDuration`），不再从容器下方升起，因此不会穿过 `ConsoleData` 黑条；
  超过 `maxVisibleEntries` 自动淡出、对象池复用。
- 文本超出行宽时按 `minFontSize` 下限等比缩小字号，避免长条目（如 `Resynchronize Continuous Bad`）显示不全。
- `ConsoleData` 计数条：四个 `TextMeshProUGUI`（物体名 `Perfect` / `Great` / `Bad/Miss` / `Total`）按节点索引去重累计；
  同一节点被回溯重判时先扣旧成绩再记新成绩，脱轨的重复结算（`NoteConsumed == false`）不计入；
  `Total` = 已判定节点数。引用可在 Inspector 指定，留空时按名字自动查找；没有 `ConsoleData` 时只保留日志。
- 字体解析顺序：Inspector 指定 → `Resources/Fonts & Materials/LiberationSans SDF` → 任意 TMP 字体 → `TMP_Settings.defaultFontAsset`。
- 会隐藏容器下名为 `Message` 的旧占位物体（见 H-22）。

#### `GameplayStatPanel`

- 挂在 `Canvas` 的 StatPanel（必须 `RectTransform`）；如果同一物体误挂了 `GameplayConsole`，会警告并禁用它，避免与状态文本重叠。
- 优先复用 StatPanel 下名为 `Revive` / `Time` 的现有 `TextMeshProUGUI`，**保留其字体、字号、位置、对齐**，只写入数值；缺失时才按兜底样式创建。
- 只显示数值，不显示字段名文字：`Revive` = `Player.ReviveCount`（纯数字，每次死亡回溯重生 +1，见 `CompleteDeathRewind`）；
  `Time` = `Player.SongTime`，格式 `mm:ss.ff`（如 `00:12.34`），负时间按 `00:00.00` 显示。
- 每次 `Update` 刷新文本；`Start` 里找不到 `Player` 时只警告一次、不更新。

#### `GameplayComboDisplay`

- 挂在 `CanvasPrefab`（`Assets/Prefabs/Scene/Canvas.prefab`）的 `Combo` 节点上（屏幕中上方，锚点 top-center），运行时自初始化；
  文本子物体（`ComboNum` / `Label` / `PerfectCombo`）缺失时按兜底样式创建（复用字体解析链，见 §4.7 的 `GameplayConsole`）。
- 每帧读 `BasicJudgement.Combo` / `PerfectCombo`（连击计数见 §4.5）：
  - `Combo >= 3` 且 `Combo == PerfectCombo`：`ComboNum` 与 `Label`（"Combo"）金色；
  - `Combo >= 3` 且 `Combo != PerfectCombo`：两者白色，且 `PerfectCombo >= 3` 时在 `Label` 下方额外显示金色 `PerfectCombo` 数字；
  - `Combo < 3`：不显示。
- 连击每增加一次，根节点整体弹跳一次（`localScale` 用 `sin` 曲线放大再回缩，`bounceScale` / `bounceDuration` 可调）；
  跨越升阶阈值（`tierThresholds`，默认 20/50/100/200）时改用更大的 `tierJumpScale` 猛烈弹跳一次。
- 连击断开（`Combo` 回落）时：冻结当前数字，按 `breakShakeDuration` 迅速抖动（位移 `breakShakeStrength` + 旋转 `breakShakeRotation`，
  衰减振荡 `breakShakeCycles` 次），并从 `breakFadeStart` 起经 `CanvasGroup` 淡出，结束后隐藏。
- 纯显示层：不改判定、轨道、物理、计分；只在 `Player.IsRunning && !IsPaused && !IsRewinding` 时显示（与 `RhythmModeOverlay` 一致），
  暂停 / 死亡回溯期间整组隐藏。连击计数本身由 `BasicJudgement` 在判定结算与检查点重置时维护。

#### `RhythmModeOverlay`

- 挂在 `CanvasPrefab`（`Assets/Prefabs/Scene/Canvas.prefab`）的 `RhythmMode` 节点上，运行时自初始化；
  布局（条的位置/大小、判定线、节点容器、判定文字模板）都在 Prefab 里直接摆好、可拖拽调整。
  层级约定：`RhythmMode` → `Bar`（Image 背景）→ `Notes`（节点容器，拉伸到 Bar）/ `JudgementLine`（判定线）/ `Popup`（判定文字模板）。
- `Start` 里读 `GameSettings.RhythmModeEnabled`：未开启时隐藏 `Bar` 并 `enabled = false`；
  开启后自动找 `Player`（→ `chartPlayer` / `BasicJudgement` / `BpmTimeline` / `Nodes`）。
- 判定线在最左（0ms，完美点击时刻）；窗口为「当前拍 → 当前拍 + `rhythmModeLookaheadBeats`（默认 5）」，
  节点按 `fraction = (beat - currentBeat) / lookaheadBeats` 映射到 `[判定线X, Notes右缘]`：beat 越远越靠右，
  随时间推进向左滚动，滚到判定线即为其正拍。
- 只显示需要判定（非 `auto`）的节点；颜色沿用 `NodeAppearanceSet` 的动作配色（alpha 强制 1）。
  节点标记走对象池（`notePoolSize` 个圆形 `Image`，运行时生成并挂在 `Notes` 下），不随音符数量新建/销毁。
- 订阅 `BasicJudgement.JudgementResolved` / `EmptyPressed` 与 `Player.DeathOccurred`：
  在判定线旁的常驻文字上原地刷新最新评价——`Perfect`（金）/ `Early`·`Late`（Great，蓝）/ `Too Early`·`Too Late`（Bad，红）/
  `Miss`（红）/ `Empty` 空打（灰），不显示毫秒延迟；`*N` 始终白色（RichText 分色），首次显示纯评价、连续相同才带 `*N`。
  连续相同评价：`*N` 累加且整段文字做一次「放大再快速回弹」（正弦曲线，`popScale`/`popDuration`）。
  换成不同评价：旧文字作为滑出弹字从原位置向上飘并淡出（`slideRise`/`slideDuration`，对象池 `slidePoolSize` 份），
  新评价在原位置显示；死亡回溯时清空常驻文字、滑出弹字与连续计数，重生后从下一条评价重新开始。
- 纯显示层：不改判定、轨道、物理、计分；只在 `Player.IsRunning && !IsPaused && !IsRewinding` 时显示，
  暂停/死亡回溯期间整条隐藏。时间源是 `Player.SongTime`（死亡回溯 `Seek` 后节点会跟着回跳，与轨道同步）。

#### `JudgementVignette`

- 挂在 `CanvasPrefab`（`Assets/Prefabs/Scene/Canvas.prefab`）的 `Canvas` 根节点上，运行时自初始化；
  会在运行时创建（或复用名为 `Vignette` 的）全屏 `Image` 子物体，并生成一张中心透明、仅四边着色的方形边缘渐变贴图。
- 晕影作为 Canvas 的第一个子物体，渲染在其它 HUD 之下；`raycastTarget = false`，不拦截任何点击。
- 订阅 `BasicJudgement.JudgementResolved`：每次判定结算闪一下，`attackDuration`（默认 0.03s）快速升到峰值 alpha，
  再在 `duration`（默认 0.3s）内线性衰减；颜色 Perfect 金、Great 蓝、Bad/Miss 红。
- 渐变形状由 `innerEdge` / `outerEdge` 控制（中心透明 → 仅四边着色，smoothstep 过渡）；强度由 `peakAlpha` 控制；
  贴图边长为 `spriteSize`（运行时一次性生成，`HideFlags.DontSave`，不落盘）。
- 纯显示层：不改判定、轨道、物理、计分；使用 `unscaledDeltaTime`，暂停 / 死亡回溯期间同样会闪并自然淡出。

#### `ComboEdgeParticles`

- 挂在 `CanvasPrefab`（`Assets/Prefabs/Scene/Canvas.prefab`）的 `Canvas` 根节点上，运行时自初始化；
  创建（或复用名为 `ComboParticles` 的）全屏容器与圆形粒子对象池（`poolSize` 个 `Image`，`raycastTarget = false`）。
- 每帧读 `BasicJudgement.Combo` / `PerfectCombo`，阈值分级：
  - `Combo < comboThreshold1`（20）：不生成粒子；
  - `>= 20`：开始生成；`>= comboThreshold2`（50）、`>= comboThreshold3`（100）、`>= comboThreshold4`（200）
    逐级提高出生速率与粒子尺寸；
  - `PerfectCombo >= perfectComboThreshold`（20）时粒子金色，否则普通色。
- 档位越高粒子越「急」：移动速度按 `speedScaleLv2/3/4` 递增、生命周期按 `lifetimeScaleLv2/3/4` 递减
  （更快但更早淡出，避免飘进视野中心）。
- 粒子从四边随机边缘向内漂移（`driftSpeedMin/Max` + `jitterStrength` 抖动），生命周期内淡出并缩小（`shrinkRatio`）。
- 容器插在其它 HUD 之上、`PausePanel` 之下（`SetSiblingIndex`），保证暂停菜单仍盖在粒子之上。
- 纯显示层：只在 `Player.IsRunning && !IsPaused && !IsRewinding` 时生成；连击被清零（Bad/Miss/检查点重置）后自然淡出。

#### `GameplayPauseMenu`

- 挂在 `Canvas` 上；`PauseButton`（左上角 `32 × 32`，距左/上 `8 / 9`）与 `PausePanel`（全屏遮罩，默认隐藏）都在 Canvas 预制体里。
- 点击暂停键或按 `Esc` 暂停 / 恢复。`Esc` 在 `BasicJudgement.CaptureInput` 中被排除，不会当成判定按键。
- 暂停：`Player.PausePlayback()` 冻结 `SongClock` 并暂停音频；`BasicJudgement.ClearPendingInput()` 丢弃本帧待结算的按下/松开；
  `Time.timeScale = 0` 停住物理、动画与 Cinemachine；面板遮罩拦住左上角按钮与指针点击。
- 恢复：`Player.ResumePlayback()` 按暂停时刻重新调度音频；`BasicJudgement.ResumeInput(pauseSongTime)`
  为「暂停期间松开的长按」补一条松开，避免长按状态卡死。
- 死亡回溯期间（`Player.CanPause == false`）忽略暂停请求。
- 场景里没有 `EventSystem` 时，`Awake` 会补一个 `EventSystem + InputSystemUIInputModule`
  （旧场景只挂了 `GraphicRaycaster`，按钮点不到）。
- 面板按钮：`Resume`（恢复）、`Restart`（异步重载当前关卡，曲子从头开始）、`Quit`（异步返回主菜单，
  场景名由 `mainMenuSceneName` 配置，默认 `Home`）。三个按钮都在 Canvas 预制体里，引用留空时按名字自动查找。
- `Restart` / `Quit` 统一走 `StartAsyncLoad`：先用 `Application.CanStreamedLevelBeLoaded` 校验场景在 Build Settings 中；
  优先调用 Canvas 上的 `AsyncSceneLoader.LoadScene`（带加载遮罩，异步加载），找不到时退回 `SceneManager.LoadSceneAsync`。
  加载前恢复 `Time.timeScale = 1` 并收掉暂停面板，同时用 `leaving` 锁住 `Esc` / 暂停键，防止加载期间重复触发；
  暂停状态保留，音频与时钟仍冻结，直到新场景激活。

#### `GameplayResultPanel`

- 已在 `Assets/Prefabs/Scene/Canvas.prefab` 里摆好：`Canvas` → `ResultPanel`（默认隐藏）→ `Dim`（全屏遮罩，拦截点击）
  + `Window`（居中面板）→ `Title` / `TotalScore` / `Details` / `BackToMenu`（按钮，子 `Label`）。
  `GameplayResultPanel` 组件挂在 `Canvas` 根上，按「最后一个可判定节点时间 + `settlementDelaySeconds`」自动触发结算。
- 触发改为按时间：`Update` 检查 `player.SongTime >= 最后一个可判定节点的时间 + settlementDelaySeconds`（默认 0.3s），
  到点即结算（不要求最后一个节点判定成功，Miss 也结束）；`Player.IsPaused/IsRewinding` 时跳过，避免回溯重置的 SongTime 误触发。
  最后一个可判定节点被消费后立刻 `BasicJudgement.Pause()` 锁判定，避免等待期间空按致死；最后一个节点 Miss 时
  `Player.HandleJudgement` 跳过死亡回溯（见 §4.5），交给结算收尾（该节点仍计为 Miss）。
- 数值绑定：`TotalScore`（总分）+ `Details`（一块多行文本，`BuildDetails` 拼出 Precision / Integrity / Resonance、
  Perfect / Great / Bad / Miss 数量、Max Combo / Max Perfect、Deaths）。也兼容逐项文本模式（`Precision`/`Integrity`/…
  各自 `TextMeshProUGUI`）：给了 `Details` 就用它，否则回落到逐项文本；引用留空时按名字在 `ResultPanel` 下自动查找。
- 计分数据来源：订阅 `JudgementResolved` 按节点索引去重累计各评价数量（回溯重判覆盖旧成绩，脱轨 `NoteConsumed==false` 不计入）；
  `MaxCombo`/`MaxPerfectCombo` 取 `BasicJudgement`；死亡次数取 `Player.ReviveCount`；总物量取手动触发节点数量。
- 暂停方式：`Player.PausePlayback()` 冻结时钟与音频 → `BasicJudgement.Pause()` 锁判定 → `Time.timeScale = 0`；
  此后 `Player.IsPaused` 为真，`Esc` / 暂停键因 `CanPause == false` 不再生效（无法再判定、无法再暂停）。
- `BackToMenu` 点击：先 `Time.timeScale = 1`，再经 `AsyncSceneLoader.LoadScene`（找不到则 `SceneManager.LoadSceneAsync`）
  加载 `mainMenuSceneName`（默认 `Home`）；场景卸载时 `OnDisable` 兜底恢复 `timeScale = 1`。

#### `ClockShadowController`

- 挂在 Home 场景 Canvas 下的 `ClockShadow`（`Clock` 的子物体，`Image`）上；`center` 指向 `Clock`，
  留空时自动取父物体的 `RectTransform`。
- 每帧只写 `RectTransform.position`，**不改自身旋转**：`angle += speed × dt`，
  偏移 = `(cos(angle) × radiusX, sin(angle) × radiusY) + centerOffset`，再用 `Clock.TransformPoint` 换算到世界坐标。
- 因此幅度是 `Clock` 的本地单位，椭圆的两个轴跟随 `Clock` 的旋转（Home 里是 -12.7° 倾斜）。
- `speed` 为度/秒（360 = 1 秒一圈，负值反向）；`clockwise` 控制方向；`startAngle` 为起始相位；
  `radiusX` / `radiusY` 分别是左右 / 上下幅度；`centerOffset` 微调圆心。
- `previewInEditMode`（默认开）让它在编辑模式的 Game 视图里也转，便于调参，代价是持续把场景标脏；
  `OnValidate` 改参数时会回到起始角度。
- 对外暴露 `Speed` / `RadiusX` / `RadiusY` / `Angle` 与 `Apply()`，方便其它脚本驱动或立即定位。

#### `HomeLineController`

- Home 主菜单的指针指示线：在 `LineCenter` 与 `LineEndPoint` 之间画白线，悬停按钮时把 `LineEndPoint`
  移到该按钮对应的时钟小时点（I~XII），移出后停在最后悬停位置。
- **切换 Set 后不渲染线**：`SetTargets` 会把内部 `waitingForFirstHover` 置 true，`OnPopulateMesh` 直接不画线，
  直到玩家悬停到第一个按钮才清掉该标记并重新渲染。
- 小时点：`clockEndPoints`（`Vector2[12]`，Clock 本地坐标，索引 0 = XII、1 = I … 11 = XI）；`clock` 指向 Clock 容器。
  悬停时 `clock.TransformPoint(小时点)` 转世界再 `InverseTransformPoint` 转 Line 本地，因此会随 Clock 的位置/缩放/旋转自动适应。
- 12 个点在 Inspector 里直接手填。
- 线宽 = `lineThickness × ClockScaleFactor()`（Clock 相对 Line 的 x/y 平均缩放），所以线宽会随 Clock 缩放一起变。
- 每个 `HomeLineTarget` = `button` + `hour`（1~12 对应 I~XII），不再存自由坐标。
- 是 `MaskableGraphic`（`OnPopulateMesh` 直接画四边形），`raycastTarget = false`，不拦截鼠标、不创建临时物体。
- 悬停检测在 `Update` 里用 `Pointer.current` + `RectTransformUtility.RectangleContainsScreenPoint` 完成。
- 公开事件 `HoveredButtonChanged`：当 Line 实际指向的按钮发生变化时触发（含第一次悬停；移出再移回同一按钮不触发），
  供音效等其它系统订阅，保持画线逻辑与表现解耦。
- `SetTargets(IReadOnlyList<HomeLineTarget>)`：换一组悬停目标（button + 小时编号），供 `CanvasSetSwitcher` 切换 Set 时使用；
  调用后进入「等待首个悬停」状态，线不渲染，直到悬停到第一个按钮。

#### `CanvasSetSwitcher`

- 挂在 Canvas 上；`clock` 指向 Background 下的 Clock 容器，`lineController` 指向 Line 上的 `HomeLineController`。
- 每个 `CanvasSet` 存：`name` + `buttonsRoot`（如 `Set-Home` / `Set-LevelEasy`）+ `clockPosition`（目标 anchoredPosition）
  + `clockScale`（目标缩放，1 = 原始大小）+ `hoverTargets`（该 Set 的 `HomeLineTarget[]`，button + I~XII 编号）。
  因此可逐 Set 修改 Clock 的位置和大小，并逐 Set 配置按钮与小时点。
- 切换用 `SwitchTo(int)` / `Next()` / `Previous()`（供按钮 OnClick 或代码调用）；`duration` 与 `ease` 控制动画。
- `Update` 监听 Input System 的 `Keyboard.current.escapeKey`（与 `GameplayPauseMenu` 同一套输入）：
  当前不在第一个 Set 时按 `Esc` 立即回到 Set 0（走同一套平滑切换），已在该 Set 或尚未初始化时无反应；
  `returnToFirstOnEscape`（Inspector 开关，默认开）可关闭；`ReturnToFirst()` 公开，供按钮等其它入口复用。
- 切换时：`Clock` 的 `anchoredPosition` 与 `localScale` 平滑插值到目标；旧 Set 的 `CanvasGroup.alpha → 0`、
  新 Set `alpha → 1`，同时旧 Set `interactable/blocksRaycasts = false`、新 Set 置 true（交互立即切换）。
- 切换瞬间调用 `HomeLineController.SetTargets(新 Set 的 hoverTargets)`，Line 悬停目标跟着换组，并进入「等待首个悬停」状态（不渲染线）。
- 切换期间先把 `HomeLineController.enabled = false` 取消 Line 渲染（避免线跟着正在动画的 Clock 摆动而穿帮），
  动画结束后再恢复；恢复后 Line 仍不渲染，直到玩家悬停到第一个按钮（见 `HomeLineController`）。
- `CanvasGroup` 缺了会在 `Awake` 自动补（沿用 `GameplayPauseMenu` 补 EventSystem 的做法）。
- `Start` 时把 Set 0 立即应用为初始状态（不播动画）。
- 编辑器定位：`ToSet(int)` 只把 Clock 的 `anchoredPosition` / `localScale` 立刻设成该 Set 的值（不播动画、不动按钮/Line）；
  `CanvasSetSwitcherEditor` 在 Inspector 底部为每个 Set 生成一个按钮，点击即调用（带 Undo）。

#### `ClockTickOnHover`

- 挂在 Line 物体上，订阅 `HomeLineController.HoveredButtonChanged`；引用留空时自动取同一物体上的
  `HomeLineController` / `AudioSource`。
- 触发时 `audio.Stop(); audio.PlayOneShot(tickClip)`：**覆盖语义**，重复悬停不会叠加音效。
- `tickClip` 需要在 Inspector 赋值；只在 Play 模式播放。

#### `AsyncSceneLoader`

- 挂在 Home 场景的 `Canvas` 上，也挂在游玩用的 `Canvas.prefab`（`Assets/Prefabs/Scene/Canvas.prefab`）根节点上；
  点击「进入场景」按钮（或由 `GameplayPauseMenu` 的 Restart / Quit 调用 `LoadScene`）后淡入全屏遮罩并播放旋转加载动画，
  同时异步加载目标场景。
- 映射用 `mappings`（`SceneMapping[]`：`buttonName` + `sceneName`）显式声明：命中则加载 `sceneName`；
  未列出的按钮按自身名字自动匹配场景（普通按钮 Back / Next / Setting 等因匹配不到场景而静默跳过）。
  当前配置：`CityBlue → CityBlue`、`Doomer → Glaxiation`、`HotAbnormal → HotAbnormal(Remix)`、`LamentRain → LamentRain`。
- 只接 Build Settings 里真实存在的场景（用 `SceneManager.sceneCountInBuildSettings` + `SceneUtility.GetScenePathByBuildIndex`
  按文件名比对）；显式映射到不存在的场景会警告并跳过。
- 加载流程：`LoadSceneAsync(sceneName, Single)` 设 `allowSceneActivation = false`，加载到 90%（`progress ≥ 0.9`）
  且遮罩完全淡入、达到 `minShowDuration` 后才 `allowSceneActivation = true` 进入场景；期间遮罩用 `unscaledTime`
  驱动，场景加载卡顿也不影响动画。
- 遮罩与动画都在运行时创建（`LoadingOverlay`：全屏 `Dim` 遮罩 + `Spinner`（圆环 `Ring` + 绕中心旋转的 `Hand`）），
  不依赖美术资源；圆环 Sprite 由 `CreateRingSprite` 程序化生成（带简单抗锯齿）。参数可在 Inspector 调：
  `overlayColor` / `fadeInDuration` / `minShowDuration` / `spinnerRadius` / `ringThickness` / `spinSpeed` / `spinnerColor`。
- `LoadScene(string)` 公开，也可由按钮 onClick 直接以字符串参数调用；`IsLoading` 防重入，重复点击会被忽略。
  `GameplayPauseMenu`（Restart / Quit）与 `GameplayResultPanel`（BackToMenu）都优先经它做异步切换。

---

### 4.8 舞台动画与视效

#### `StageAnimationDriver`

- 场景唯一；各动画组件在 `OnEnable` 注册「离散点（`RegisterDiscrete`）」或「区间（`RegisterWindow`）」，`OnDisable` 注销。
- 每帧把 `SongTime` 转 beat：正常前进只处理跨过的点/区间（O(1) 摊销）；beat 回跳时全量 `Resync`。
- 同一个组件在同一帧跨过多个离散点时**只调用一次** `ApplyAt`；区间在 `[start, end)` 内每帧调用，到达 `end` 定帧一次。
- 没有 driver 时：`FindDriver()` 返回 null（且本次会话不再重试），组件退回每帧 `Update`，只警告一次。

#### `StageFlyAnimation`

- 语义：原始位置 = 场景摆放；偏移点 = 原始位置 + 方向(`angle`) × `distance`。
  - 飞入：`飞入结束拍 - 时长` 时在偏移点，经 `时长` 拍在结束拍抵达原位。
  - 飞出：从 `飞出开始拍` 原位出发，经 `时长` 拍飞到偏移点。
- 只改 `localPosition`；按 beat 自行开/关自身及子物体的非触发器 `Collider2D`：
  - 窗口 = `[CollisionEnterBeat, CollisionExitBeat)`；
  - `collideDuringFly = true` 时窗口包含飞行过程，否则只在「飞入结束 → 飞出开始」之间可碰撞。
- 实现 `IBeatMappable`：飞入/飞出拍点可被编辑器整体平移；
  实现 `IStageAnimationEventSource`：给时间轴提供事件；实现 `IStageAnimationSource`：被 driver 驱动。

#### `StageDisplayAnimation`

- 目标解析优先级：本物体 `Tilemap` → 本物体 `SpriteRenderer` → 本物体 `TMP_Text` → 子 `Tilemap` → 子 `Apperance`（Sprite）→ 子文本 → 第一个子 Sprite。
- 只改 `color.a`（Tilemap / SpriteRenderer / TMP）；**从不碰碰撞体**。
- `baseColor` 在 `Start` 里取（等 `NodeMarker.Awake` 上色完成后），淡入淡出 = `baseColor.a × fadeIn × fadeOut`。

#### `StageVfxEvent` / `StageVfxDriver`

| 类型 | 关键字段 | 运行时 |
| --- | --- | --- |
| `ScreenShake` | `strength`、`frequency`、`durationBeats` | 窗口内线性衰减写 `CinemachineBasicMultiChannelPerlin.AmplitudeGain/FrequencyGain` |
| `CameraLock` | `positionX/Y`、`durationBeats`（= 保持时长，不含缓入/缓出）、`enterBeats`（缓入）、`leaveBeats`（缓出） | 暂存 `Follow` 并置空；`SmoothStep` 缓入（进入）→ 保持 `durationBeats` → `SmoothStep` 缓出（离开），结束后恢复；连续两个锁定交叠（上一个离开 / 当前进入）时按交叠区间交叉淡化，消除切换跳变；两个锁定之间空档（上一个完全结束到下一个开始）≤ `cameraLockBridgeMaxGapBeats` 时，上一个锁定结束后**不恢复 `Follow`**，而是从相机当前所在位置（缓出为 0 时即锁定位置）直接 `SmoothStep` 过渡到下一个锁定的保持开始 |
| `CameraRotate` | `rotationAngle`（绝对）、`counterClockwise`、`rotationBeats`（拍） | 从当前角转到「连续目标角」，方向由 ccw 决定 |
| `CameraZoom` | `orthographicSize`、`durationBeats` | 在过渡拍数内改 `CinemachineCamera.Lens.OrthographicSize`，结束后保持 |

- 全部按 `SongTime` 求值（幂等），因此死亡回溯会自动回到正确状态。
- 输入事件：`ChartPlayer.VfxEvents`；时间源：`Player.SongTime`；输出：当前激活的 `CinemachineCamera` / `CinemachineBrain`。

---

### 4.9 设置

#### `GameSettingsSO`

`Resources/GameSettings.asset`（`LoadDefault()` 静态缓存；缺失时创建内存默认值并警告）。

| 分组 | 字段（默认） | 影响 |
| --- | --- | --- |
| Judgement | `perfectWindowSeconds` 0.06 / `greatWindowSeconds` 0.14 / `badWindowSeconds` 0.24 | 判定窗；`Validate()` 强制递增 |
| Auto Play | `autoModeEnabled` false / `autoPlayOffsetMilliseconds` 0（限制在 Great 窗内） | 自动模式 |
| Difficulty | `sisyphusMode` false | 西西弗斯模式：忽略所有 `Respawn` 检查点，死亡回溯到「死亡时刻 - 4 秒」之前的最近节点，该节点不重复判定 |
| Playback | `scheduleLeadSeconds` 0.15 | 音频预调度提前量 |
| Offset | `deviceOffsetMilliseconds` 0（-300~500） | **所有谱面**的偏移；叠加到烘焙锚点 |
| Death Rewind | `respawnDelaySeconds` 0.35 / `rewindDurationSeconds` 0.65 / `motionSamplesPerSecond` 30 / `motionHistorySeconds` 30 / `rewindTint` / `rewindPulseFrequency` 18 | 回溯 |
| Physics | `jumpVelocity` 8 / `gravityScale` 3 / `angularSpeed` 220 / `fastFallImpulse` 60 / `fallDeathDistance` 12 / `groundLayers ~0` / `blockingLayers 1<<6` / `blockedCheckWindow` 0.12 / `minMoveDistance` 0.001 / `collisionSkin` 0.002 / `groundProbeDistance` 0.03 | 同时供烘焙模拟与运行时自由物理 |
| Judgement Feedback | `sizeMultiplier` 1 / `worldUnitsPerReferencePixel` 0.01 / 菱形与碎片尺寸 / `crossSize` / `judgementSuccessClip` | 判定弹字与音效 |
| Rhythm Mode | `rhythmModeEnabled` false / `rhythmModeLookaheadBeats` 5 | 开启后游玩时显示滚动节奏条（纯显示）；窗口为「当前拍 + 前瞻拍数」 |
| Video | `targetFrameRate` 60（0=不限帧）/ `resolutionWidth`·`resolutionHeight` 0（0=原生）/ `displayMode` `FullScreenWindow` | 设置面板的视频项，经 `GameSettingsStore.ApplyVideo` 作用到引擎 |
| HUD Toggles | `showConsole` / `showTimeDeath` / `showCombo` / `showVignette` / `showComboLevelUpEffect` 均 true | 对应 HUD 在各自 `Start` 读取并自行禁用 |

> 物理参数同时被「烘焙」和「运行时自由物理」读取。烘焙产物不会随参数更新；
> 改过参数后 Chart Timeline 会显示「物理参数已修改」（见 H-02），需重新 Bake。

#### `GameSettingsStore`（持久化与应用）

- `PlayerPrefs`（前缀 `Chronotone.Settings.`）存运行时偏好；`ApplyPreferences` 只在键存在时覆盖 `.asset` 默认值。
- `Save` 全量写回；`ApplyVideo`（fps / 分辨率 / 显示模式，分辨率与全屏切换仅发布版生效）。
- `Save` 调用方：`SettingsPanelController`（每次控件变化）、`HomeQuitController`（退出前再保存一次）。
- `[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]`：进入 Play Mode / 发布版启动时恢复偏好并应用视频。

#### `SettingsPanelController`（Home 覆盖面板）

- 挂在 Canvas 上；运行时按名字解析面板控件（由 `SettingsMenuBuilder` 生成，或手工命名一致），绑定开合 / 页签 / 控件事件。
- 视频 / 音频改动即时应用并 `Save`；功能开关只 `Save`（由各 HUD 在 `Start` 读取）。
- 四个页签：Visual（FPS / Resolution / Display Mode）、Sound（占位）、Feature（8 个开关）、Latency（占位「Coming soon」）。

#### `SettingsMenuBuilder`（编辑器工具，`Assets/Editor`）

- 菜单 `Tools/Chronotone/Build Settings Panel`：在打开的 Home 场景 Canvas 下一次性生成整个设置面板 UI，并挂 `SettingsPanelController`。
- 生成的是真实场景物体（命名与控制器按名字解析一一对应），生成后可持续在编辑器里拖动微调。

#### `HomeQuitController`（Home 退出按钮）

- 挂在 Home 的 Canvas 上（由 `HomeQuitMenu` 一键挂载）；`quitButton` 留空时在本物体及子物体中按
  `quitButtonName`（默认 `Exit`）兜底查找。
- `Awake` 绑定 `quitButton.onClick`，`OnDestroy` 解绑；`Quit()` 先调用
  `GameSettingsStore.Save(GameSettingsSO.LoadDefault())`（内部含 `PlayerPrefs.Save()`），再 `Application.Quit()`；
  重复调用由 `quitting` 标记忽略。
- 编辑器 Play Mode：`stopPlayModeInEditor`（默认 true）为 true 时不调用 `Application.Quit()`，
  而是 `EditorApplication.isPlaying = false` 停止播放；这段仅编辑器编译，构建里始终走 `Application.Quit()`。
- `Assets/Editor/HomeQuitMenu.cs`：菜单 `Tools/Chronotone/Setup Home Quit`，找到含 `Exit` 按钮的 Canvas 根节点，
  补挂 `HomeQuitController` 并把 `Exit` 的 `Button` 赋给 `quitButton`。

---

### 4.10 存档与烘焙资产

#### `BakedStageData`

`ScriptableObject`：`NodeData[] nodes`、`PerfectRouteSample[] samples`、`blocked`、`complete`，
以及烘焙签名 `signatureVersion / nodeDigest / bpmDigest / physicsDigest`。

- `HasRoute = samples.Length > 0 && complete && !blocked`（运行可用的判据）。
- `HasSignature`：是否为新版产物；旧资产为 false（只提示、不校验）。
- `ChartPlayer.InspectBakedData()`：比对场景节点 / BPM / 物理参数与签名，返回 `BakedDataStatus`
  （`MissingData` / `LegacySignature` / `NodesChanged` / `BpmChanged` / `PhysicsChanged` / …）。
  **只被 Chart Timeline 调用**，运行时不报错、不阻断。
- 单独成资产的原因写在类注释里：把上万条采样内联在场景/预制体上，Unity 会写成逐元素覆盖，场景膨胀、打开极慢。

#### `ChartDocument` / `ChartJson`

JSON 契约（`camelCase` + 字符串枚举，`NullValueHandling.Ignore`）：

```jsonc
{
  "schemaVersion": 1,
  "song": { "id": "CityBlue", "clip": "Assets/Audio/...", "chartOffsetMilliseconds": 0 },
  "bpm":  [ { "beat": 0, "bpm": 120, "speed": 5 } ],
  "nodes":[ { "beat": 4, "order": 0, "action": "Jump", "gravity": "None",
              "auto": false, "visible": true, "tapMode": "Tap",
              "strength": 0, "positionY": 0.8 } ],
  "vfx":  [ { "beat": 8, "kind": "ScreenShake", "durationBeats": 1,
              "strength": 0.25, "frequency": 1 } ]
}
```

- X **不存**：由 `beat + speed` 派生（`ChartPlayer.XAtBeat`），只存 `positionY`。
- 视效字段按类型只读对应子集（锁定用 `positionX/Y/enterSeconds/leaveSeconds`，旋转用 `rotationAngle/counterClockwise/rotationDuration`，缩放用 `orthographicSize/durationBeats`）。
- 舞台动画、Tilemap 几何、音频二进制**不进 JSON**。

---

### 4.11 遗留脚本

| 脚本 | 状态 | 说明 |
| --- | --- | --- |
| `Chart.cs` / `Node.cs` | 遗留 | 旧「单 Chart 组件」体系，与 `ChartPlayer` / `NodeMarker` 并行但互不引用 |
| `CameraController.cs` | 遗留 | 简单跟随；关卡使用 Cinemachine。`target` 为空时会抛空引用（`Update` 直接解引用） |

退役前请先确认场景里确实没有引用（编辑器搜索组件即可）。

---

### 4.12 背景（`BackgroundScroller` + `Chronotone/ScrollingBackground`）

- 挂在带 `SpriteRenderer` 的物体上（`[RequireComponent(typeof(SpriteRenderer))]`），让背景贴图
  「自动平铺、无限循环延伸」，并让纹理 Offset 跟随参照物体移动。
- **材质前提（重要）**：必须使用 `Assets/Material/ScrollingBackground.mat`（shader `Chronotone/ScrollingBackground`）。
  URP 2D 默认的 Sprite 材质（`Sprite-Lit-Default` / `Sprite-Unlit-Default`）不读取 `_MainTex_ST`，
  普通材质平铺/偏移方案无效；该自定义 shader 在采样前做 `uv * _Tiling.xy + _Offset.xy`。
- **自动平铺**：以 `sprite.bounds.size`（一个 tile 的自然尺寸，可用 `tileWorldSize` 覆盖）为基准，
  每帧按 `spriteRenderer.bounds.size / tileWorldSize` 算出平铺数，经 `MaterialPropertyBlock.SetVector`
  写 `_Tiling`（scale）与 `_Offset`（offset）。因此把 SpriteRenderer 放大，贴图就会按原始分辨率自动重复延伸；
  不创建材质实例、不生成临时物体。
- **Offset 移动**：`offset = baseOffset + target.position * parallax / tileWorldSize`，X / Y 分别计算，
  再 `Mathf.Repeat` 归一化到 `[0,1)`（配合 Wrap=Repeat 无限循环，且避免浮点精度丢失）。
  `parallax`（`Vector2`）是 X/Y 各自的跟随比例：`0` = 静止、`1` = 与 target 1:1、`0.5` = 半速视差、负值反向；
  `baseOffset`（`Vector2`）用于初始对位。
- **跟随目标**：`target` 留空时自动用 `Camera.main`；没有目标时只应用平铺与 `baseOffset`（警告一次）。
- **贴图 Wrap**：建议在贴图 Import Settings 里把 Wrap Mode 设为 Repeat（编辑器预览也正确）；
  运行时会兜底把 `sprite.texture.wrapMode` 设为 Repeat（仅 Play 模式，不污染资源）。
- 执行时机：`LateUpdate`（相机 / 玩家移动后采样）；`OnValidate` 在编辑模式应用一次供预览。
- 对外暴露 `Parallax` / `BaseOffset`（可写）与 `CurrentTiling` / `CurrentOffset`（只读）及 `Apply()`。
  前提：Sprite 用独立贴图（未打包进 Atlas）。

---

## 5. 必须维持的不变量

1. **一个场景一个 `ChartPlayer`**：`ChartPlayer.FindScenePlayer()` 只取首个；多关卡仍是一场景一关卡。
2. **节点 X 完全由 beat 派生**：手改 X 会在下一次 `UpdatePos`/烘焙时被覆盖。
3. **`scanRoot` 不能有旋转/缩放**：`XAtBeat` 只用 `root.position.x` 与累计距离，不考虑旋转与缩放。
4. **同拍不能有多个手动节点**：时间轴拖动/创建都会拒绝重复 beat；`order` 字段已预留但未放开多押。
5. **长按必须「长按头 → 手动节点（尾判）或 Auto 节点（自动完成）」**，不能相邻长按、不能是最后一个节点。
6. **Linear 必须有下一节点且不同拍**，否则烘焙前报错。
7. **重力转换先于同节点动作**（Jump/FastFall 基于新重力方向执行）。
8. **烘焙首点的位置 = 玩家起点**；时间锚点由烘焙偏移决定，运行时偏移变化会让判定与轨道一起平移（不需要重烘焙）。
9. **运行时只读烘焙数据**：`Awake` 不重烘焙，`Bake()` 只在编辑器执行。
10. **判定只有一个「下一个待判节点」**；输入只对它结算，越窗即空按。
11. **舞台动画 / 视效按 `SongTime` 幂等求值**：任何状态下都能从当前时间重算，因此回溯安全。
12. **表现层不得改物理**：`PlayerVisualFeedback` / `PlayerGroundTrail` 只读状态。

---

## 6. 事件与扩展点

| 事件 | 定义 | 订阅方 |
| --- | --- | --- |
| `BasicJudgement.JudgementResolved` | 每次判定结算（含 Miss/Derail） | `Player`、`PlayerVisualFeedback`、`GameplayConsole`、`RhythmModeOverlay`、`JudgementVignette`、`GameplayResultPanel` |
| `BasicJudgement.InputPressed` | 本帧采集到按键/触摸按下（长按期间不触发，因为按下被忽略） | `PlayerVisualFeedback` |
| `BasicJudgement.EmptyPressed` | 空按，参数为连续次数 | `GameplayConsole`、`RhythmModeOverlay` |
| `Player.DeathOccurred` | 死亡原因 | `GameplayConsole`、`RhythmModeOverlay` |
| `Player.ActionModeChanged` | 行动模式切换 | 目前无订阅者 |
| `NodeAppearanceSet.Changed` | 配色改动 | Chart Timeline |
| `ChartPlayer.BakedDataChanged` | 烘焙产物变化（Bake / 清空 / 迁移） | Chart Timeline（立即重算过期提示） |
| `NodeMarker.EditorChanged` / `StageFlyAnimation.EditorChanged` / `StageDisplayAnimation.EditorChanged` | 编辑器字段变化 | Chart Timeline（失效预览） |
| `StageAnimationDriver.RegisterDiscrete/RegisterWindow/Unregister` | 动画注册 | 舞台动画组件 |

---

## 7. 扩展清单

### 新增一种 `NodeAction`

1. `NodeData.cs`：`NodeAction` 枚举 + `HasRouteEffect` + `GetDefaultStrength`（如需默认力度）。
2. `NodeMarker.cs`：`HasRouteEffect`（与 `NodeData` 保持一致）+ 必要时邻接校验。
3. `PerfectRoute.cs`：`ApplyNodeAction` 与（如需）`RouteAction` 新字段、`PerfectRouteBuilder.Build` 的 action 收集分支。
4. `NodeAppearanceSet.DefaultTimelineColor`：补默认配色。
5. 编辑器：节点属性在 Inspector 编辑（Chart Timeline 没有节点详情面板）；时间轴绘制/着色自动跟随枚举与 `NodeAppearanceSet`；
   `ChartDocument` 的 JSON 由字符串枚举自动支持，无需改契约。
6. 文档：本文 §4.1/§4.3、`bake-and-dataflow.md` 的节点字段表。

> 运行时 `PhysicsActionMode` **不执行节点动作**——动作只影响烘焙轨道形状。

### 新增一种 `StageVfxEventKind`

1. `StageVfxEvent.cs`：枚举 + 所需字段。
2. `StageVfxDriver.cs`：新增 `ApplyXxx(songTime)` 并在 `Update` 调用；保持「按时间求值、可回跳」。
3. `ChartDocument.cs` 的 `ChartVfxEvent` + `ChartSerializer` 的读写（若字段不同）。
4. `ChartTimelineWindow.Vfx.cs`：绘制、命中、详情面板、复制粘贴结构体。
5. 文档：本文 §4.8。

### 新增舞台动画组件

实现三个接口即可被现有工具自动纳入：

```csharp
IStageAnimationSource        // ApplyAt(songTime)：幂等求值
IStageAnimationEventSource   // CollectAnimationEvents：给时间轴显示
IBeatMappable                // CollectBeatAnchors（可选）：支持统一平移拍点
```

在 `OnEnable` 里 `StageAnimationDriver.FindDriver()` 并注册区间/离散点，`OnDisable` 注销。

### 新增判定反馈 / HUD

订阅 `BasicJudgement.JudgementResolved` 与 `Player.DeathOccurred` 即可；不要在 `Player` 里加表现代码。

---

## 8. 已知问题索引

运行时层面的隐患（偏移、过期烘焙、结束态、长按边界、HUD、性能）统一记录在
[`hazards-and-bugs.md`](hazards-and-bugs.md) 的 A–D 类，编号 `H-xx`；E 类是文档偏差 `D-xx`。

---

*相关文档：[`bake-and-dataflow.md`](bake-and-dataflow.md)（烘焙与偏移）、[`hazards-and-bugs.md`](hazards-and-bugs.md)（隐患台账）、[`editor-tooling.md`](editor-tooling.md)（编辑器）。*
