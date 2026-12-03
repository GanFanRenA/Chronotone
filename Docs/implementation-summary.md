# Chronotone 已实现功能汇总与优化建议

> 本文档是**已实现功能的汇总**（区别于 `GAME_DESIGN.md` 的「设计/架构」视角与
> `Docs/chart-authoring-design.md` 的「纯设计」视角），并附一份结合其它音游 / 2D 横板游戏
> 的**优化建议**。
>
> 检查时间：2026-12-01。检查范围：`Assets/Scripts`（全部）、`Assets/Editor`（全部）、
> `Assets/Scenes/Music/Glaxiation.unity`（只 grep/抽读关键组件，未全量通读场景）。
>
> 按项目规范，本文档只描述现状与建议，**不代改场景 / 不生成临时物体**；需要你在编辑器里
> 手工做的步骤会明确列出。

---

## 目录

- [1. 一句话概览](#1-一句话概览)
- [2. 运行时功能汇总](#2-运行时功能汇总)
- [3. 编辑器（Chart Timeline）功能汇总](#3-编辑器chart-timeline功能汇总)
- [4. 存档与数据流](#4-存档与数据流)
- [5. Glaxiation 场景现状（检测结果）](#5-glaxiation-场景现状检测结果)
- [6. 结合其它音游 / 横板游戏的优化建议](#6-结合其它音游--横板游戏的优化建议)
- [7. 技术债 / 清理候选](#7-技术债--清理候选)

---

## 1. 一句话概览

Chronotone 是一款 2D 横版节奏跳跃游戏：玩家沿一条「完美轨道」前进，在拍点按任意键判定；
判定成功继续跟轨；Bad 同样回到轨道但不算判定成功（不播成功音效、不刷新重生点，连续 Bad 三次仍触发死亡回溯）；
Miss / 脱轨受阻触发死亡回溯。谱面采用「**一场景一关卡 + 场景为唯一来源 +
烘焙一次、运行只读**」的架构，`Chart Timeline` 编辑器窗口负责摆节点 / 听卡点 / 画 Tilemap /
编辑舞台动画 / JSON 导入导出。

---

## 2. 运行时功能汇总

### 2.1 节点数据模型

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Node/NodeData.cs` | `NodeAction`(None/Jump/FastFall/Respawn/Linear)、`NodeGravity`(None/Normal/Reset)、旧枚举 `NodeType`/`NodeTrigger`（仅迁移用）、`NodeData`（运行缓存：beat/order/action/gravity/auto/visible/strength/position/deltaX，含 `MigrateLegacy` 旧数据迁移）；Linear=直线运动，`strength` 为该段目标 Y |
| `Assets/Scripts/Node/NodeMarker.cs` | 场景侧编辑源 MonoBehaviour；按 `NodeAppearanceSet` 上色、`gravityDot` 重力圆心、`visible` 运行时显隐、X 由 beat 经 BPM 自动算（`UpdatePos`）、编辑器变更通知 |
| `Assets/Scripts/Node/NodeAppearanceSet.cs` | `ScriptableObject`（`Resources/NodeAppearance/NodeAppearanceSet.asset`），按 `NodeAction` 配场景色 + 时间轴色，含旧配色迁移 |

### 2.2 时间轴与时钟

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Timing/BpmTimeline.cs` | `BpmSegment{beat,bpm,speed}`；`BeatToSeconds`/`SecondsToBeat`（bpm 管快慢）、`DistanceAtBeat`/`BeatAtDistance`（speed 管疏密）、`RebuildDistanceCache` 前缀缓存 |
| `Assets/Scripts/Timing/SongClock.cs` | 唯一 DSP 时钟；`Schedule`/`Seek`，`SongTime` 叠加全局偏移，调度等待期为负 |
| `Assets/Scripts/Timing/ChartMotionTimeline.cs` | 歌曲时间 → 玩家位置的映射（开局位置采样用） |

### 2.3 完美轨道模拟

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Player/PerfectRoute.cs` | `PerfectRouteSample`/`PerfectRoute`（二分 + 线性插值采样）；`PerfectRouteBuilder` 用固定步长物理模拟（Jump/FastFall/重力反转/Linear 直线运动），X 由 beat 时间轴驱动，BoxCast 检测阻挡/支撑，`StageCollisionPresence` 门控「未入场/已退场」碰撞体 |
| `Assets/Scripts/Charts/StageCollisionPresence.cs` | 外观型平台碰撞体的「在场时间表」，供烘焙/轨迹预览按时间忽略不在场碰撞 |

### 2.4 播放、判定与死亡回溯

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Charts/ChartPlayer.cs` | 关卡元数据（clip/bpmTimeline/chartOffset/vfxEvents）、`bakedData` 引用、`Bake()` 烘焙、`UpdatePos`/`XAtBeat`、节点迁移、免烘焙试玩 `noBakePlaytest`、旧内联数据迁移 |
| `Assets/Scripts/Charts/BakedStageData.cs` | `ScriptableObject`，存烘焙节点 + 轨道采样（避免上万条采样写进场景/预制体） |
| `Assets/Scripts/Player/Player.cs` | 播放生命周期、`SongClock` 调度、节点队列、判定分发、死亡回溯（运动历史采样 + 检查点回退 + 音频 `Seek`）、行动模式切换 |
| `Assets/Scripts/Player/PlayerActionMode.cs` | 行动模式基类（Enter/Exit/FixedTick/RespawnTo/SetRewindPose…） |
| `Assets/Scripts/Player/PhysicsActionMode.cs` | 跟轨时严格跟随唯一完美轨道（`body.simulated=false`），失轨后自由物理（BoxCast 支撑/阻挡/竖直解算），受阻超窗 → 死亡 |
| `Assets/Scripts/Judgement/BasicJudgement.cs` | 判定窗（perfect/great/bad/miss）、任意键/触摸输入、自动模式、节点过期 Miss、检查点重置 |
| `Assets/Scripts/Judgement/JudgementResult.cs` | 判定结果结构 + `JudgementGrade` |

### 2.5 视觉 / 演出反馈

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Judgement/BasicJudgementFeedback.cs` | 判定弹字（Perfect/Great/Miss 菱形、碎片、叉号） |
| `Assets/Scripts/Player/PlayerVisualFeedback.cs` | 角色表现层：输入脉冲、Perfect 锁定、早/晚反应（位移/倾斜/挤压）、判定回轨滑动（纯表现，0.12s 从落点滑回轨道，水平立即对齐，不改判定/死亡） |
| `Assets/Scripts/Player/PlayerGroundTrail.cs` | 着地移动时溅出的方块拖尾（对象池复用子物体） |
| `Assets/Scripts/Charts/StageVfxEvent.cs` + `StageVfxDriver.cs` | 视效事件（屏幕震动 / 镜头锁定 / 镜头旋转 / 镜头缩放）；运行时按 `Player.SongTime` 驱动：震动经 Cinemachine `CinemachineBasicMultiChannelPerlin` 线性衰减，锁定 / 旋转 / 缩放直接驱动当前 `CinemachineCamera` 的位置、朝向与 `Lens.OrthographicSize` |

### 2.6 舞台动画（物体式：飞入飞出 / 淡入淡出）

> 已统一为**物体式**：`StageSceneController`（图层式）已删除；`StageAnimationDriver` 负责
> 统一调度，飞入飞出 / 淡入淡出组件散落在各自平台物体上。

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Charts/StageAnimationEvent.cs` | 动画事件类型（淡入淡出/飞入飞出）+ `IStageAnimationEventSource` |
| `Assets/Scripts/Charts/StageAnimationDriver.cs` | 场景唯一动画调度器：离散事件 + 连续区间统一驱动，避免各组件每帧 `Update` 空转；死亡回溯自动 resync |
| `Assets/Scripts/Charts/StageFlyAnimation.cs` | 物体式飞入/飞出（改 `localPosition`），并**自行门控碰撞体**（`collideDuringFly` 运行期生效），暴露 `CollisionEnterBeat`/`CollisionExitBeat` 供烘焙在场判断 |
| `Assets/Scripts/Charts/StageDisplayAnimation.cs` | 物体式淡入/淡出（改 Tilemap / SpriteRenderer / TextMeshPro 文本的 `color.a`） |

---

## 3. 编辑器（Chart Timeline）功能汇总

`Assets/Editor/ChartTimelineWindow.cs` + 全部 partial：

| 文件 | 内容 |
| --- | --- |
| `ChartTimelineWindow.cs` | 窗口骨架、toolbar、各 lane 的 rect 布局、吸附（1/N）、playhead、滚动条、框选、边缘滚动、事件订阅 |
| `ChartTimelineWindow.Nodes.cs` | 节点选择/框选/范围选择、创建/删除/复制/粘贴、`order` 调整、与 Unity 选中双向同步 |
| `ChartTimelineWindow.Bpm.cs` | BPM lane（分段色带、编辑 bpm/speed） |
| `ChartTimelineWindow.Waveform.cs` | 波形 lane（音频峰值包络，工具栏开关） |
| `ChartTimelineWindow.Vfx.cs` | 视效/镜头 lane（屏幕震动、镜头锁定、镜头旋转、镜头缩放；多选、矩形框选、Ctrl+C/V 复制粘贴、批量拖动与删除） |
| `ChartTimelineWindow.AnimationEvents.cs` | 动画 lane（淡入淡出/飞入飞出事件的收集、着色、拖动改拍、悬停高亮、区间带 tooltip） |
| `ChartTimelineWindow.Preview.cs` | **轨迹预览**：SceneView 里画选中节点的入/出路线（`BuildEditorPerfectRoute` 带缓存 + 碰撞在场），以及「把选中节点 Y 对齐到完美路径」 |
| `ChartTimelineWindow.Playback.cs` | 时间轴试听：音频预览（`PlayScheduled`）、倍速、循环；判定音用独立 AudioSource 池 + `PlayScheduled` 采样级准时 |
| `ChartTimelineWindow.PreviewBeats.cs` / `Input.cs` / `Resize.cs` / `Import.cs` / `Drawing.cs` | 预览节拍（CSV 导入参考拍）、键盘快捷键、lane 高度拖拽、CSV/JSON 导入入口、通用绘制 |

其它编辑器脚本：

| 文件 | 内容 |
| --- | --- |
| `Assets/Editor/ChartSerializer.cs` | `ChartDocument`(JSON) ↔ 场景 NodeMarker + ChartPlayer 的覆盖式导入导出 |
| `Assets/Editor/ChartPlayerEditor.cs` | ChartPlayer 自定义 Inspector（Bake Stage 按钮、迁移旧数据、免烘焙试玩开关） |
| `Assets/Editor/PlayerEditor.cs` | Player 自定义 Inspector |
| `Assets/Editor/ChartUnpackMigration.cs` | 旧谱面迁移工具 |
| `Assets/Editor/CinemachineSaveDuringPlayConfig.cs` | Cinemachine Play 期间保存配置 |
| `Assets/Editor/StagePlatformFactory.cs` | Scene 视图 `Ctrl+Shift+E`（左手单手）在鼠标处生成空 `Platform (N)` 小 Tilemap（位置吸附到最近整数格点 + 自动选中 + 打开 Tile Palette + 自动切到画笔工具并设为绘制目标） |
| `Assets/Editor/StageAnimationSceneOverlay.cs` | Scene 视图可视化：选中平台的飞入/飞出轨迹线 + beat/事件标签 |
| `Assets/Editor/StageFlyGizmo.cs` | Scene 视图 gizmo：直接拖偏移点改飞入/飞出距离与角度（含 Undo） |

---

## 4. 存档与数据流

- **三层存档**：`ChartDocument`（JSON 真源，`Assets/Scripts/Charts/ChartDocument.cs` + `ChartJson`，camelCase + 字符串枚举）→ 场景（`ChartPlayer` + `NodeMarker` + Tilemap）→ `BakedStageData`（`<场景名> Baked.asset`，可再生）。
- **烘焙一次、运行只读**：`ChartPlayer.Bake()` 扫描 NodeMarker → 生成 `NodeData[]` → `PerfectRouteBuilder.Build()` 模拟 → 写 `BakedStageData`；运行阶段只反序列化，未烘焙则报错，绝不自动重烘焙。
- **免烘焙试玩**：`noBakePlaytest` 进入 Play 时内存重建轨道，便于边改边测。
- **JSON 范围**：节点 + BPM + 视效 + 铺面偏移；舞台动画事件与 Tilemap 几何留在场景。

---

## 5. Glaxiation 场景现状（检测结果）

> 只做了 grep + 关键区域抽读，以下为**已确认的事实**，供优化决策参考。

### 5.1 对象/组件清单（已确认）

- **Chart** 物体（`scanRoot`）下 218 个 `NodeMarker`（`Node_0` ~ `Node_217`），每个带 `Sprite`/`Apperance` 子物体，部分带 `GravityNode` 重力圆心。
- **ChartPlayer**（挂在 Chart 上）：`clip`、`bpmTimeline`（1 段：bpm 70 / speed 8）、`chartOffsetMilliseconds=200`、`bakedData = Glaxiation Baked.asset`（约 1.6 MB）、`vfxEvents`（3 条 ScreenShake）。
- **StageVfxDriver**（挂在 Chart 上，绑 player/brain/perlin）。
- **Player** 预制体实例（含 `PhysicsActionMode`、`BasicJudgement` 等）。
- **PlayerTrail** 预制体实例。
- **Main Camera** + **CinemachineCamera**（`CinemachineBrain` + `CinemachineBasicMultiChannelPerlin`，供屏幕震动）。
- **Grid** 下 1 个静态 `Platform_0` Tilemap（Layer 6）。
- **21 个独立「Platform (N)」Tilemap 物体**（`Platform (1)` ~ `Platform (21)`，命名带括号；少数带 `+` 后缀），每个都挂 `Tilemap` + `TilemapRenderer` + `TilemapCollider2D`（Layer 6），并挂 `StageFlyAnimation`（飞入/飞出）或 `StageDisplayAnimation`（淡入/淡出）。

### 5.2 关键发现

1. **已补上 `StageAnimationDriver`**（挂在 Chart 物体上，chartPlayer/player 留空自动查找）；
   `StageSceneController`（图层式）已删除。动画统一走物体式，由 driver 统一驱动。
2. **舞台动画为「物体式」**：21 个独立 Tilemap 平台（Grid 子物体），每个自带碰撞体 +
   `StageFlyAnimation`/`StageDisplayAnimation`。
3. **节点为 218 个独立 GameObject**，每个至少 1 个 `SpriteRenderer`（本体 + 重力圆心），
   即 200+ 次独立渲染。
4. **命名不统一**：静态地台是 `Platform_0`（下划线），动画平台是 `Platform (N)`
   （括号），但两者都是 Grid 子物体。
5. **`GAME_DESIGN.md` §9 的三层分层（Background/Platform/Frontground）** 在该场景中
   未体现：没有 Background/Frontground Tilemap，所有碰撞体都集中在「Platform」上。
6. **JSON 真源未覆盖**：`Assets/ChartJson` 只有 `HotAbnormal(Remix).json`，Glaxiation 尚无
   对应 `chart.json`。

---

## 6. 结合其它音游 / 横板游戏的优化建议

> 更新（2026-12-01）：P0-1（补 `StageAnimationDriver`）与 P1-3（舞台动画体系统一）已完成——
> `StageAnimationDriver` 已就位、`StageSceneController` 已删除、`StageFlyAnimation` 已自行门控碰撞体。
> 其余建议（P0-2 遗留清理、P1-4 减少碰撞体、P2 渲染/索引/JSON）仍适用。

对照对象：
- **ADOFAI（A Dance of Fire and Ice）**：单路径 + 拍点按键，路径一次性烘焙/铺贴，无逐帧物理；
  本项目「完美轨道」即其「路径」等价物。
- **Geometry Dash**：纯物理横板 + 关卡对象网格 + 触发器；关卡数据紧凑（对象 + 触发，非密集采样），
  死亡即重开。
- **osu! / Muse Dash / Cytus**：谱面为纯文本（timing point + hit object），音符渲染对象池化 / 批处理。
- **Celeste / Hollow Knight 等 2D 横板**：Tilemap 平台 + 独立触发动画对象分离，避免「每个平台一份碰撞网格」。

### P0 —— 立即可做、收益大、几乎零代码

1. **给场景补一个 `StageAnimationDriver`**（不代建，告诉你要加什么）。
   - 现状：21+ 动画组件各自每帧 `Update`（`StageAnimationDriver.WarnMissingDriver` 的降级路径）。
   - 建议：在场景某个常驻物体（如 Chart）上挂 `StageAnimationDriver` 组件即可。
     所有 `StageFlyAnimation`/`StageDisplayAnimation` 已在 `OnEnable` 里 `RegisterWindow`，
     会自动转成「区间内才 tick、区间外零开销」。
   - 影响文件：**仅场景**（无需改代码）。

2. **关闭 `CameraController.cs` / `Chart.cs` / `Node.cs` 的遗留**（见 §7），减少理解成本。

### P1 —— 舞台动画体系统一（需你在编辑器操作）

3. **决定舞台动画统一走哪套**：
   - 方案 A（推荐，贴合同类游戏）：把 21 个「Platform (N)」迁到 `StageSceneController` 的
     图层式（`layers` + `bindings` + 显隐事件），或至少保留飞入飞出但统一由 `StageAnimationDriver` 驱动。
   - 方案 B：保留「物体式」，但把每个平台的 `Tilemap`+`TilemapCollider2D` 换成**单个
     SpriteRenderer 平台预制体**（飞入飞出只改 Transform，平台几何本质是一张静态贴图），
     可显著减少 21 份 Tilemap 碰撞网格的维护成本。
   - 决策点：你更想「按层画图」还是「按物体摆平台」？两者都能用现有代码，但**不要长期两套并存**。

4. **减少独立碰撞体数量**（对应 Geometry Dash 的「单网格 + 触发器」思路）：
   - 动画平台若只是「整块飞入飞出」，不需要每块一个 `TilemapCollider2D`；
   - 静态平台统一进一个 Platform Tilemap，动画平台用 Sprite + `BoxCollider2D`/`PolygonCollider2D`，
     碰撞体随飞入飞出开关（现有 `StageFlyAnimation` 已暴露碰撞窗口）。

### P2 —— 渲染 / 数据结构打磨

5. **节点渲染批处理**（对应 osu!/Muse Dash 的对象池/批处理）：
   - 218 个 `NodeMarker` 各自 `SpriteRenderer` → 200+ 次绘制。
   - 建议：节点统一入 `SpriteAtlas`（减少纹理切换），或后续用单个自定义渲染器 + GPU Instancing
     把节点合并成 1 次 draw call；当前阶段先打图集即可。

6. **轨道采样密度**：
   - `Glaxiation Baked.asset` 约 1.6 MB（固定步长密集采样）。已用独立 `ScriptableObject` +
     二分插值，现状可接受；若未来长关卡体积敏感，可考虑「节点事件关键帧 + 运行时按需重放」
     或降低高速度段的采样率（已具备 `TrySampleAt` 插值，改存储侧即可）。

7. **线性扫描改索引**（可选）：
   - `StageVfxDriver.ApplyShake` 每帧线性扫全部视效事件；事件多了以后可改为「排序 + 二分」
     或复用 `StageAnimationDriver` 的离散调度。

8. **JSON 真源全覆盖**：给 Glaxiation 也导出一份 `chart.json` 进版本库，落地
   `chart-authoring-design.md` 的「唯一可移植真源」目标。

---

## 7. 技术债 / 清理候选

| 项 | 说明 | 建议 |
| --- | --- | --- |
| `Chart.cs` / `Node.cs` | 旧的「单 Chart 组件」体系，当前 Glaxiation 用 `ChartPlayer` + `NodeMarker` | 确认无其它场景引用后退役 |
| `CameraController.cs` | 简单跟随脚本；Glaxiation 用 Cinemachine | 确认无引用后退役 |
| `ChartPlayer.bakedNodes`/`bakedTrackSamples`（内联旧字段） | 仅为迁移保留，新烘焙只写 `bakedData` | 全部场景迁移完成后可移除 |
| 节点命名 `Platform_0` vs `Platform (N)` | 命名不统一 | 统一约定后重命名（仅场景操作） |

---

*本文档对应核心文件：`Assets/Scripts/Charts/ChartPlayer.cs`、`Assets/Scripts/Player/PerfectRoute.cs`、
`Assets/Scripts/Player/Player.cs`、`Assets/Scripts/Player/PhysicsActionMode.cs`、
`Assets/Scripts/Charts/StageAnimationDriver.cs`、`Assets/Scripts/Charts/StageFlyAnimation.cs`、
`Assets/Scripts/Charts/StageDisplayAnimation.cs`、`Assets/Scripts/Charts/StageCollisionPresence.cs`、
`Assets/Editor/ChartTimelineWindow.cs`（及全部 partial）、`Assets/Editor/ChartSerializer.cs`、
`Assets/Editor/StagePlatformFactory.cs`、`Assets/Editor/StageAnimationSceneOverlay.cs`、
`Assets/Editor/StageFlyGizmo.cs`。*
