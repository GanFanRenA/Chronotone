# Chronotone 游戏设定与架构文档

> 本文档记录 Chronotone 的游戏设定（玩法规则、数据结构）与场景架构。
>
> 当前阶段目标：把项目从「单场景多关卡 + 数据/场景双份 + 运行时反复重建」重构为
> **「一场景一关卡 + 场景为唯一来源 + 烘焙一次、运行只读」**。
>
> 状态：**代码实现已完成**；Player 共享 Prefab 提取与场景迁移需在 Unity 编辑器手动完成（见 §10、§11）。
>
> **2026-12-04 校订**：本文部分章节落后于实现，已就地修正（`NodeTapMode`、烘焙产物改为独立资产、
> 物体式舞台动画、`GameSettings` 字段）。更细的运行时/烘焙/编辑器行为以 `Docs/runtime-systems.md`、
> `Docs/bake-and-dataflow.md`、`Docs/editor-tooling.md` 为准；隐患见 `Docs/hazards-and-bugs.md`。

---

## 目录

- [1. 项目概述](#1-项目概述)
- [2. Node（节点）定义](#2-node节点定义)
- [3. 时间轴与时钟](#3-时间轴与时钟)
- [4. 全局设置 GameSettingsSO](#4-全局设置-gamesettingsso)
- [5. 判定与玩法流程](#5-判定与玩法流程)
- [6. 旧架构（迁移前基线）](#6-旧架构迁移前基线)
- [7. 新架构：一场景一关卡](#7-新架构一场景一关卡)
- [8. 烘焙一次、运行只读](#8-烘焙一次运行只读)
- [9. Tilemap 分层 + 动画演出](#9-tilemap-分层--动画演出)
- [10. 场景内组件结构与编辑器操作](#10-场景内组件结构与编辑器操作)
- [11. 迁移路径](#11-迁移路径)
- [12. 版本与后续](#12-版本与后续)

---

## 1. 项目概述

- 类型：2D 横版节奏跳跃游戏（Unity，URP）。
- 核心玩法：玩家角色沿一条“完美轨道”前进，在拍点按任意键（键盘任意键 / 触摸）完成判定；
  判定成功继续跟轨，Miss / 脱轨受阻触发死亡回溯。
- 数据流（目标）：
  `场景（NodeMarker + Tilemap + 烘焙缓存）` → `ChartPlayer` → `Player`（物理 + 判定）。

---

## 2. Node（节点）定义

节点是谱面的最小单位。**逻辑数据**用 `NodeData`（序列化类），**场景表现**用 `NodeMarker`
（挂在 `Assets/Prefabs/Node.prefab` 上的 MonoBehaviour）。

> 新架构下：`NodeMarker` 是**唯一编辑来源**（直接摆在场景里）；
> `NodeData` 是烘焙时从 `NodeMarker` 生成的**运行缓存**，序列化在场景组件里，运行时只读。

### 2.1 枚举

```csharp
public enum NodeAction { None = 0, Jump = 1, FastFall = 2, Respawn = 3, Linear = 4 }
public enum NodeGravity { None = 0, Normal = 1, Reset = 2 }
public enum NodeTapMode { Tap = 0, Hold = 1 }   // 点击方式：点击 / 长按

// 以下两个枚举仅用于旧谱面迁移，不再参与运行逻辑
public enum NodeType    { Jump = 0, Respawn = 1, Gravity = 2, FastFall = 3,
                          GravityFastFall = 4, WeakGravity = 5, GravityJump = 6 }
public enum NodeTrigger { Manual = 0, Auto = 1, None = 2 }
```

### 2.2 NodeData 字段（运行缓存）

| 字段 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `beat` | `float` | — | 拍点（逻辑时间） |
| `order` | `int` | — | 同一 beat 内的排序号 |
| `action` | `NodeAction` | `Jump` | 动作：None / Jump（起跳）/ FastFall（快速下落）/ Respawn（重生检查点）/ Linear（直线运动：从本节点沿直线到下一节点，抵达 `strength` 指定的 Y） |
| `gravity` | `NodeGravity` | `None` | 重力：None / Normal（反转方向并保留竖直速度）/ Reset（反转方向并清零竖直速度）。**重力转换永远先于同节点动作执行** |
| `auto` | `bool` | `false` | 自动节点：不判定、不计分、不显示判定提示，始终跟随轨道；Respawn 自动时经过即保存检查点 |
| `visible` | `bool` | `true` | 关闭后运行时隐藏节点，编辑模式仍可见 |
| `tapMode` | `NodeTapMode` | `Tap` | 点击方式：`Tap` 按下即判；`Hold` 按住到下一个节点，松开触发尾判（下一个节点是 Auto 时越过即自动完成） |
| `strength` | `float` | `0` | 动作力度：Jump = 起跳速度，FastFall = 沿当前重力方向的速度脉冲；Linear = 目标 Y 坐标（0/负数有效）；其余动作 `0` 表示使用 `GameSettings` 默认值 |
| `position` | `Vector2` | — | 世界坐标（烘焙时派生） |
| `deltaX` | `float` | — | 与上一节点的 X 距离（派生） |
| `type` / `trigger` | 旧枚举 | — | 旧数据迁移用 |

派生语义：

- `IsManuallyTriggered` → `!auto`（手动节点才参与判定）。
- `HasRouteEffect` → `action` 为 Jump / FastFall / Linear，或 `gravity != None`（影响轨道形状）。
- `ResolveStrength(strength, default)`：`strength > 0` 用之，否则用默认（Linear 不经过这里）。
- `GetDefaultStrength(action, settings)`：Jump → `settings.JumpVelocity`；FastFall → `settings.FastFallImpulse`；其余（含 Linear）→ 0。

### 2.2.1 直线运动（Linear）

- 语义：本节点时刻起，角色沿直线运动；到**下一节点**时刻抵达 `strength` 指定的 Y，之后恢复物理（竖直速度 0，进入重力）。
- 轨迹：X 仍由 `BpmTimeline` 的拍点时间轴驱动；Y 按 X 进度在「起点 Y → `strength`」间线性插值，因此变速 BPM 下也是一条空间直线。
- 碰撞：保留平台碰撞检测。横向被平台挡住超过 `blockedCheckWindow`、或直线被平台挡住（含中途落在平台上），都会按「轨道受阻」让烘焙失败并报出挡路的物体，避免穿模；终点那一帧允许正常落在平台上。
- 约束：Linear 节点必须有下一节点；与下一节点不能同拍（否则直线段时长为 0）。最后一个节点设为 Linear 会在烘焙前报错。
- `strength` 在 Linear 下就是目标 Y，`0` 与负数都有效（不再表示默认力度）。

### 2.2.2 长按（`tapMode = Hold`）

- 语义：**头判**在按下时结算（与普通节点同判定窗，Perfect/Great/Bad 都会进入长按）；
  之后必须按住到下一个节点——**下一个节点是手动节点**时，松开即对下一个节点做**尾判**（同判定窗）；
  **下一个节点是 Auto 节点**时，越过该节点自动完成，无需松开。
- 提前松开：判 Bad 且**脱轨**（`JudgementResult.Derail = true`），等待在下一个节点窗口内重新输入恢复跟轨；
  连续 Bad 计数照常累计。
- 约束：长按不能是最后一个节点（没有尾判目标）；不能相邻两个长按（松开=尾判与按下=下一个头会冲突）。
  编辑期只警告，`Bake Stage` 时硬报错并中止。
- 自动模式：虚拟按下/松开都按 `autoPlayOffsetMilliseconds` 平移，因此尾判最多只能拿 Great（见隐患 H-07）。

### 2.3 NodeMarker 字段（场景编辑源）

逻辑字段与 `NodeData` 一致（`beat/order/action/gravity/auto/visible/tapMode/strength`），另有：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `index` | `int` | 排序后的序号（烘焙写入） |
| `deltaX` | `float` | 与上一节点的 X 距离 |
| `gravityDot` | `SpriteRenderer` | Gravity ≠ None 时显示的白色圆心 |

`NodeMarker` 行为：按 `NodeAppearanceSet` 上色；按 `visible` 控制运行时显隐（编辑模式恒显示）；
X 坐标由 `beat` 经 BPM 自动计算（`UpdatePos`），Y 坐标自由摆放。

### 2.4 旧字段迁移规则（NodeData.MigrateLegacy）

| 旧 `NodeType` | 新 `action` | 新 `gravity` | 新 `auto` |
| --- | --- | --- | --- |
| Jump | Jump | None | 由 trigger 决定 |
| Respawn | Respawn | None | 由 trigger 决定 |
| Gravity | None | Reset | 由 trigger 决定 |
| FastFall | FastFall | None | 由 trigger 决定 |
| GravityFastFall | FastFall | Reset | 由 trigger 决定 |
| WeakGravity | None | Reset | 由 trigger 决定 |
| GravityJump | Jump | Reset | 由 trigger 决定 |

`auto = (trigger != Manual)`；`Auto/None` 均不参与判定。

---

## 3. 时间轴与时钟

### 3.1 BpmTimeline —— BPM / 速度时间轴

`BpmSegment`：

| 字段 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `beat` | `float` | — | 该段起始拍，第一段必须为 0 |
| `bpm` | `float` | `120` | 该段 BPM |
| `speed` | `float` | `5` | 每拍沿 X 轴跨越的格数（每格 = 1 世界单位） |

`BpmTimeline` 持有 `List<BpmSegment> segments`，提供 `BeatToSeconds` / `SecondsToBeat` /
`DistanceAtBeat` / `DistanceBetweenBeats` 等换算。

> 新架构下 `BpmTimeline` 作为 `[Serializable]` 字段直接嵌入场景组件（`ChartPlayer`），不再放 ChartSO。

### 3.2 SongClock —— 播放时钟

- 唯一 DSP 时钟：`PlaybackTime = dspTime - scheduledDspTime`（调度等待期为负）。
- `SongTime = scheduledSongTime + PlaybackTime`（叠加全局偏移）。
- `Schedule(lead, offset)` 安排开始；`Seek(lead, targetSongTime)` 用于检查点回退。

### 3.3 ChartMotionTimeline —— 时间→位置

将歌曲时间映射到玩家位置；起点用游戏开始位置，后续点来自节点；查询只依赖绝对歌曲时间。

---

## 4. 全局设置 GameSettingsSO

路径：`Assets/Resources/GameSettings.asset`（`Resources` 下，`GameSettingsSO.LoadDefault()` 全局共享，不随场景变化）。

| 分组 | 字段 | 默认 | 说明 |
| --- | --- | --- | --- |
| Judgement | `perfectWindowSeconds` | `0.06` | Perfect 判定窗（秒） |
| Judgement | `greatWindowSeconds` | `0.14` | Great 判定窗 |
| Judgement | `badWindowSeconds` | `0.24` | Bad 判定窗（也是 Miss 越界） |
| Auto Play | `autoModeEnabled` | `false` | 自动模式开关 |
| Auto Play | `autoPlayOffsetMilliseconds` | `0` | 自动输入偏移（限制在 Great 窗内） |
| Difficulty | `sisyphusMode` | `false` | 西西弗斯模式：忽略所有 `Respawn` 检查点；死亡回溯到「死亡时刻 - 4 秒」之前的最后一个节点，该节点不重复判定 |
| Playback | `scheduleLeadSeconds` | `0.15` | 音频预调度提前量 |
| Offset | `deviceOffsetMilliseconds` | `0` | 设备偏移（毫秒，-300~500），对**所有谱面**生效；与 `ChartPlayer.ChartOffsetMilliseconds` 叠加 |
| Death Rewind | `respawnDelaySeconds` | `0.35` | 死亡后等待回溯的延迟 |
| Death Rewind | `rewindDurationSeconds` | `0.65` | 回溯动画时长 |
| Death Rewind | `motionSamplesPerSecond` | `30` | 运动记录采样率 |
| Death Rewind | `motionHistorySeconds` | `30` | 运动历史保留时长 |
| Death Rewind | `rewindTint` | `(0.35,0.85,1,1)` | 回溯着色 |
| Death Rewind | `rewindPulseFrequency` | `18` | 回溯脉冲频率 |
| Physics | `jumpVelocity` | `8` | Jump 默认起跳速度 |
| Physics | `gravityScale` | `3` | 重力缩放 |
| Physics | `angularSpeed` | `220` | 空中旋转角速度（度/秒） |
| Physics | `fastFallImpulse` | `60` | FastFall 默认速度脉冲 |
| Physics | `fallDeathDistance` | `12` | 掉落死亡距离 |
| Physics | `groundLayers` | `~0` | 地面层掩码（全部） |
| Physics | `blockingLayers` | `1 << 6` | 阻挡层掩码（Layer 6） |
| Physics | `blockedCheckWindow` | `0.12` | 受阻判定窗口 |
| Physics | `minMoveDistance` | `0.001` | 最小移动距离 |
| Physics | `collisionSkin` | `0.002` | 碰撞皮肤厚度 |
| Physics | `groundProbeDistance` | `0.03` | 地面探测距离 |
| Judgement Feedback | `sizeMultiplier` | `1` | 反馈缩放 |
| Judgement Feedback | `worldUnitsPerReferencePixel` | `0.01` | 参考像素→世界单位 |
| Judgement Feedback | `perfectDiamondSize` | `42` | Perfect 菱形大小 |
| Judgement Feedback | `greatDiamondSize` | `36` | Great 菱形大小 |
| Judgement Feedback | `missDiamondSize` | `30` | Miss 菱形大小 |
| Judgement Feedback | `shardSize` | `13` | Perfect 碎片大小 |
| Judgement Feedback | `shardDistance` | `74` | Perfect 碎片飞出距离 |
| Judgement Feedback | `crossSize` | `(64,10)` | 失败叉号尺寸 |

---

## 5. 判定与玩法流程

### 5.1 判定

- 手动节点（`!auto`）参与判定；输入为键盘任意键 `wasPressedThisFrame` 或触摸按下。
- 按 `|输入时刻 - 节点时刻|` 落窗：`≤ perfect` → Perfect；`≤ great` → Great；`≤ bad` → Bad；超过 bad 窗 → Miss。
- Perfect / Great 为成功命中（`IsSuccessfulHit`）；Miss 触发死亡回溯。

### 5.2 轨道模拟（PerfectRoute）

- `PerfectRouteBuilder.Build()` 用固定步长物理模拟推进竖直运动（Jump/FastFall/重力），
  X 由 `RouteXTimeline`（beat→x）驱动，生成 `PerfectRouteSample[]`。
- 受阻或未完成则烘焙失败并报错。
- **新架构下该模拟只在「烘焙」时运行一次，运行时不重跑。**

### 5.3 死亡回溯

- 死亡后记录运动历史，等待 `respawnDelaySeconds`，再按 `rewindDurationSeconds` 播回溯动画，
  回到最近 `Respawn` 检查点（无检查点则回起点），并 `Seek` 音频与时钟。
- **西西弗斯模式**（`GameSettings.sisyphusMode`）：`Respawn` 检查点全部失效，改为回溯到「死亡时刻 - 4 秒」
  之前的最后一个节点；该节点视为已判定、不重复判定。位置取完美轨道采样。

---

## 6. 旧架构（迁移前基线）

> 本节仅用于迁移时读取旧数据；迁移完成后相关资产/逻辑退役。

### 6.1 旧资产

| 资产 | 内容 |
| --- | --- |
| `ChartSO` | `clip` + `nodes(List<NodeData>)` + `bpmTimeline` + `globalOffsetBeats` |
| `ChartTrackSO` | `samples(List<PerfectRouteSample>)` + `blocked` + `complete` + `routeVersion` |
| `StageDefinitionSO` | 只捆 `ChartSO` + `ChartTrackSO` |

### 6.2 旧工作流（将被移除）

- `ChartPlayer.LoadFromChart()`：删除重建场景 `NodeMarker`（从 `ChartSO.nodes`）。
- `ChartPlayer.Bake()`：场景 `NodeMarker` → `NodeData` → 模拟 → 写回 `ChartSO` / `ChartTrackSO`。
- `SampleScene` 单场景多关卡切换（`StageDefinitionSO` 切换 + 脏标记 + 弹窗）。

### 6.3 旧场景

`Assets/Scenes/SampleScene.unity`：一个 `Grid` + 一个子 Tilemap `Platform`（Layer 6，
挂 `Tilemap`/`TilemapRenderer`/`TilemapCollider2D`）；`ChartPlayer.surfaceTilemap` 指向它。
物理检测靠 `groundLayers`/`blockingLayers` 层掩码，不依赖 `surfaceTilemap` 字段。

---

## 7. 新架构：一场景一关卡

### 7.1 核心原则

1. **每个关卡一个独立 `.unity` 场景**，场景即关卡，不再有跨关卡切换。
2. **Node 与 Tilemap 场景化为唯一来源**，直接在场景里编辑、持久化，不反复重建。
3. **烘焙一次、运行只读**：物理模拟只发生在“烘焙”这个显式步骤，产物序列化进场景，运行时只反序列化。
4. **Player 与全局设置统一**：Player 用共享 Prefab，GameSettings 用 Resources 全局资产。
5. **退役 ChartSO / ChartTrackSO / StageDefinitionSO**，关卡数据全部收进场景组件。

### 7.2 存储映射（旧 → 新）

| 数据 | 旧位置 | 新位置 |
| --- | --- | --- |
| 音频 clip | `ChartSO.clip` | 场景组件字段（引用 AudioClip 资产） |
| BPM 时间轴 | `ChartSO.bpmTimeline` | 场景组件字段（`[Serializable]` 直接序列化） |
| 全局偏移 | `ChartSO.globalOffsetBeats` | `GameSettingsSO.deviceOffsetMilliseconds`（全局）+ `ChartPlayer.chartOffsetMilliseconds`（单谱面） |
| 节点（编辑源） | `ChartSO.nodes` + 场景 `NodeMarker`（双份） | **仅场景 `NodeMarker`** |
| 节点（运行缓存） | 无（运行时读 `ChartSO.nodes`） | `BakedStageData.nodes`（独立资产，烘焙生成） |
| 完美路径 | `ChartTrackSO.samples` | `BakedStageData.samples`（独立资产，烘焙生成） |
| Player | 场景手搭组件堆 | **共享 Prefab** `Assets/Prefabs/Player.prefab` |
| GameSettings | `Resources/GameSettings.asset` | 不变（全局共享） |
| 关卡引用 | `StageDefinitionSO` | 无（场景即关卡） |

### 7.3 场景内组件结构

每个关卡场景包含：

```
<StageScene>                         (关卡根，可无单独对象)
├─ Grid
│   ├─ Background1 / Background2 …   (Tilemap + TilemapRenderer，纯视觉)
│   ├─ Platform1 / Platform2 …       (Tilemap + TilemapRenderer + TilemapCollider2D，Layer 6)
│   └─ Frontground1 / Frontground2 …(Tilemap + TilemapRenderer，纯视觉)
├─ <Nodes>                           (NodeMarker 实例，直接摆放)
│   ├─ Node_0 …
│   └─ …
├─ <ChartPlayer>  (ChartPlayer 组件)
│   ├─ clip / bpmTimeline                             ← 关卡元数据（收进场景）
│   ├─ chartOffsetMilliseconds                        ← 单谱面偏移
│   └─ bakedData: BakedStageData                      ← 烘焙产物引用（独立资产，不内联）
└─ <Player>  (Player.prefab 实例)
```

---

## 8. 烘焙一次、运行只读

### 8.1 编辑（作者在场景里）

- 摆 `NodeMarker`（X 由 `beat` 经 BPM 自动算，Y 自由）。
- 画三层 Tilemap（Background / Platform / Frontground）。

### 8.2 烘焙（显式、一次性，作者点一下）

烘焙按钮/菜单执行：

1. 扫描 `scanRoot` 下所有 `NodeMarker` → 按 `beat/order` 排序 → 用 `BpmTimeline` 算每个节点 X。
2. 生成 `NodeData[]`（beat/order/action/gravity/auto/visible/strength/position/deltaX）。
3. 跑 `PerfectRouteBuilder.Build()` 生成 `PerfectRouteSample[]`。
4. 把 `NodeData[]` 与 `PerfectRouteSample[]` **写入独立资产** `<场景名> Baked.asset`（场景旁），
   `ChartPlayer` 只保存一个 `bakedData` 引用。
   > 不内联在场景组件里的原因：上万个采样会被 Unity 写成逐元素覆盖，`.unity` 膨胀到十几 MB、打开极慢。

### 8.3 运行（只读）

1. 从 `ChartPlayer.bakedData` 读 `BakedStageData`（`Nodes` / `Samples`）。
2. `Player` / `BasicJudgement` / `PhysicsActionMode` 使用缓存数据。
3. `NodeMarker` 照常作为可视节点显示（受 `visible` 控制）。
4. **不重新扫描、不重新物理模拟。**

### 8.4 未烘焙 / 过期

- 编辑器：Chart Timeline 打开后会在工具栏下方提示「当前铺面烘焙过期：节点 / BPM / 物理参数已修改」，
  旧版产物提示「无签名」。提示只用于提醒，**不会**在 `Awake` 报错或阻止运行。
- 运行时：给出明确错误并停止（`enabled=false`），**绝不自动重烘焙**。

---

## 9. Tilemap 分层 + 动画演出

### 9.1 分层命名与渲染

- 三个分类（组）：`Background`（背景）、`Platform`（平台/地面）、`Frontground`（前景）。
- 每组下编号变体：`<组名><序号>`，例如 `Background1`、`Platform1`、`Frontground2`…
- 渲染顺序（`TilemapRenderer.sortingOrder` 分带）：`Background < Platform < Frontground`。
  建议：Background `0–9`，Platform `10–19`，Frontground `20+`；同组内序号越大越靠前。

### 9.2 碰撞规则

- **只有 `Platform` 组**的 Tilemap 挂 `TilemapCollider2D`，并保持 **Layer 6**
  （`blockingLayers = 1<<6`，且被 `groundLayers = ~0` 覆盖 → 地面 + 阻挡）。
- `Background` / `Frontground` **不得挂任何 `Collider2D`**（否则会被 `groundLayers = ~0` 误判为地面）。

### 9.3 动画演出：物体式组件（按拍点）

> 历史：原设计的「`StageSceneController` 图层式 + 硬切换显隐」**已删除**。现为**物体式**：
> 每个平台自己挂动画组件，由 `StageAnimationDriver` 统一按 `SongTime` 调度。

- 组件：
  - `StageFlyAnimation`：飞入 / 飞出（只改 `localPosition`），并**自行门控自身碰撞体**；
    `collideDuringFly` 决定飞行过程中是否可撞。
  - `StageDisplayAnimation`：淡入 / 淡出（只改 `Tilemap.color` / `SpriteRenderer.color` / `TMP_Text.color` 的 alpha，不碰碰撞体）。
- 语义（拍点都在组件上）：
  - 飞入：`结束拍 - 时长` 时在偏移点，经 `时长` 拍在结束拍抵达原位；
  - 飞出：从开始拍原位出发，经 `时长` 拍飞到偏移点；
  - 淡入 / 淡出同理，按 alpha 插值，可叠加。
- 调度：`StageAnimationDriver`（场景唯一）在 `OnEnable` 收集各组件注册的区间/离散点，按 `SongTime` 驱动；
  `SongTime` 回跳（死亡回溯）时全量 resync。没有 driver 时组件退回每帧 `Update` 并只警告一次。
- 烘焙一致性：`StageFlyAnimation` 暴露 `CollisionEnterBeat` / `CollisionExitBeat`，
  `StageCollisionPresence` 据此在轨道模拟中忽略「尚未入场 / 已退场」的碰撞体。

---

## 10. 场景内组件结构与编辑器操作

> 按项目规范，场景物体/组件的搭建与 Prefab 提取需要你在 Unity 编辑器里手动完成；
> 我会提供清单与步骤，并写好对应的 C# 脚本。

### 10.1 Player 共享 Prefab（需在编辑器提取）

1. 打开现有 `SampleScene`，把 Player 根物体（含 VisualRoot、PhysicsActionMode、BasicJudgement、
   BasicJudgementFeedback、PlayerVisualFeedback、PlayerGroundTrail、Rigidbody2D、BoxCollider2D、AudioSource 等）
   整体拖到 `Assets/Prefabs/` 生成 `Player.prefab`。
2. 每个关卡场景实例化该 `Player.prefab`；起始位置按关卡摆放。
3. 后续对 Player 的组件/参数改动只改 Prefab，所有场景自动一致。

### 10.2 关卡模板场景（需在编辑器创建）

- 新建一个“关卡模板”场景：`Grid` + 空的三组 Tilemap（Background/Platform/Frontground）+ `ChartPlayer` + `Player.prefab` 实例。
- 新关卡 = 复制模板场景，改名，再摆节点 / 画 Tilemap / 填 clip 与 BPM。

### 10.3 已实现的脚本（代码）

- `ChartPlayer.cs`：`clip` / `bpmTimeline` / `chartOffsetMilliseconds` / `bakedData`（`BakedStageData` 引用）、
  `Bake()`、`UpdatePos()`/`XAtBeat()`、节点迁移、免烘焙试玩、旧内联烘焙数据迁移。
- `BakedStageData.cs`：烘焙产物资产（节点缓存 + 轨道采样），替代内联数组。
- `Player.cs` / `BasicJudgement.cs` / `PhysicsActionMode.cs`：从 `ChartPlayer`（`bakedData`）读节点与轨道，而非 `ChartSO.nodes`。
- `StageAnimationDriver.cs` + `StageFlyAnimation.cs` + `StageDisplayAnimation.cs`：物体式舞台动画（替代 `StageSceneController`）。
- `StageVfxDriver.cs` + `StageVfxEvent.cs`：屏幕震动 / 镜头锁定 / 旋转 / 缩放。
- `ChartTimelineWindow.*`：从场景 `NodeMarker` 读，含 BPM / 波形 / 视效 / 动画 / 预览 / CSV 等 lane。

---

## 11. 迁移路径

1. 提取 Player 共享 Prefab。
2. 建关卡模板场景。
3. 把现有 Glaciaxion 迁成独立场景（复用 SampleScene 里已有 NodeMarker 与 Platform Tilemap；
   旧 `ChartSO.nodes` / `ChartTrackSO.samples` 作为迁移数据源读入）。
4. 让 `ChartPlayer` 从场景读节点、烘焙写入场景，退役三个 SO。
5. 跑通一次烘焙 + 播放验证无回归，逐项 git commit。

---

## 12. 版本与后续

- 当前工程提交版本沿用 `1.0.0`（见 git 提交历史）。
- 本文档为设计基线；实现时字段/命名调整需同步更新本文档。
- 后续待办（视需求确认）：
  - 谱面结束态（`Docs/hazards-and-bugs.md` H-04）与存档治理（H-11 / H-12 / H-13）。
  - 是否需要支持「平台层也随演出开关碰撞」（`StageFlyAnimation.collideDuringFly` 已能按拍点门控）。
  - 是否需要更多过渡（`StageDisplayAnimation` 已支持淡入淡出；可扩展位移/缩放类）。
