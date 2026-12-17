# Chronotone 已实现功能汇总与优化建议

> 本文档是**已实现功能的汇总**（区别于 `GAME_DESIGN.md` 的「设计/架构」视角与
> `Docs/chart-authoring-design.md` 的「制谱/存档设计」视角），并附一份结合其它音游 / 2D 横板游戏的**优化建议**。
>
> 检查时间：**2026-12-04**（基准 `3e6deb3` 及后续 HUD/西西弗斯改动）；**2026-12-05** 补充 Console 布局对齐与 ConsoleData 计数。检查范围：`Assets/Scripts`（37 个脚本）、`Assets/Editor`（23 个脚本）、
> `Assets/ChartJson` 与 `Assets/Scenes/Music` 的资产清单。**未通读场景文件**。
>
> 按项目规范，本文档只描述现状与建议，**不代改场景 / 不生成临时物体**；需要你在编辑器里手工做的步骤会明确列出。
>
> 更细的工程细节见：[`runtime-systems.md`](runtime-systems.md)（运行时）、[`bake-and-dataflow.md`](bake-and-dataflow.md)（烘焙/偏移）、
> [`editor-tooling.md`](editor-tooling.md)（编辑器）、[`hazards-and-bugs.md`](hazards-and-bugs.md)（隐患台账）。

---

## 目录

- [1. 一句话概览](#1-一句话概览)
- [2. 运行时功能汇总](#2-运行时功能汇总)
- [3. 编辑器（Chart Timeline）功能汇总](#3-编辑器chart-timeline功能汇总)
- [4. 存档与数据流](#4-存档与数据流)
- [5. 关卡场景现状（历史快照）](#5-关卡场景现状历史快照)
- [6. 结合其它音游 / 横板游戏的优化建议](#6-结合其它音游--横板游戏的优化建议)
- [7. 技术债 / 清理候选](#7-技术债--清理候选)

---

## 1. 一句话概览

Chronotone 是一款 2D 横版节奏跳跃游戏：玩家沿一条「完美轨道」前进，在拍点按任意键判定；
判定成功继续跟轨；Bad 同样回到轨道但不算判定成功（不播成功音效、不刷新重生点，连续 Bad 三次仍触发死亡回溯）；
Miss / 脱轨受阻触发死亡回溯。谱面采用「**一场景一关卡 + 场景为唯一来源 + 烘焙一次、运行只读**」的架构，
`Chart Timeline` 编辑器窗口负责摆节点 / 听卡点 / 画 Tilemap / 编辑舞台动画与视效 / JSON 导入导出。

---

## 2. 运行时功能汇总

### 2.1 节点数据模型

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Node/NodeData.cs` | `NodeAction`(None/Jump/FastFall/Respawn/Linear)、`NodeGravity`(None/Normal/Reset)、**`NodeTapMode`(Tap/Hold)**、旧枚举 `NodeType`/`NodeTrigger`（仅迁移用）、`NodeData`（beat/order/action/gravity/auto/visible/tapMode/strength/position/deltaX，含 `MigrateLegacy`） |
| `Assets/Scripts/Node/NodeMarker.cs` | 场景侧编辑源 MonoBehaviour；按 `NodeAppearanceSet` 上色、`gravityDot` 重力圆心、`visible` 运行时显隐、X 由 beat 经 BPM 自动算（`UpdatePos`）、编辑器变更通知、长按/Linear 邻接即时警告 |
| `Assets/Scripts/Node/NodeAppearanceSet.cs` | `ScriptableObject`（`Resources/NodeAppearance/NodeAppearanceSet.asset`），按 `NodeAction` 配场景色 + 时间轴色，含旧配色迁移与缺项自动补齐 |
| `Assets/Scripts/Node/Node.cs` | **遗留**：旧 `Chart` 体系的拍点标记 |

**长按（`tapMode = Hold`）**：按下即判（头判），按住到下一个节点；下一个节点是手动节点时**松开 = 尾判**，
提前松开判 Bad 且脱轨；下一个节点是 `auto` 时越过即自动完成。长按不能是最后一个节点，也不能相邻长按。

### 2.2 时间轴与时钟

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Timing/BpmTimeline.cs` | `BpmSegment{beat,bpm,speed}`；`BeatToSeconds`/`SecondsToBeat`（bpm 管快慢）、`DistanceAtBeat`/`BeatAtDistance`（speed 管疏密）、`RebuildDistanceCache` 前缀缓存 |
| `Assets/Scripts/Timing/SongClock.cs` | 唯一 DSP 时钟；`Schedule`/`Seek`，`SongTime = -TotalOffset + 已播放时间`，调度等待期为负 |
| `Assets/Scripts/Timing/ChartMotionTimeline.cs` | 歌曲时间 → 玩家位置的线性映射（仅用于推导红线起点位置） |

### 2.3 完美轨道模拟

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Player/PerfectRoute.cs` | `PerfectRouteSample`/`PerfectRoute`（二分 + 线性插值采样）；`PerfectRouteBuilder` 用固定步长物理模拟（Jump/FastFall/重力反转/Linear），X 由 beat 时间轴驱动，BoxCast 检测阻挡/支撑，`StageCollisionPresence` 门控「未入场/已退场」碰撞体 |
| `Assets/Scripts/Charts/StageCollisionPresence.cs` | 外观型平台碰撞体的「在场时间表」，供烘焙与编辑器预览按时间忽略不在场碰撞 |

### 2.4 播放、判定与死亡回溯

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Charts/ChartPlayer.cs` | 关卡元数据（clip/bpmTimeline/chartOffset/vfxEvents）、`bakedData` 引用、`Bake()`、`UpdatePos`/`XAtBeat`、节点迁移、免烘焙试玩 `noBakePlaytest`、旧内联数据迁移、编辑器红线起点（SessionState） |
| `Assets/Scripts/Charts/BakedStageData.cs` | `ScriptableObject`，存烘焙节点 + 轨道采样（避免上万条采样写进场景/预制体） |
| `Assets/Scripts/Player/Player.cs` | 播放生命周期、`SongClock` 调度、节点队列、判定分发、死亡回溯（运动历史 + 检查点 + `Seek`）、行动模式切换 |
| `Assets/Scripts/Player/PlayerActionMode.cs` | 行动模式基类（Enter/Exit/FixedTick/RespawnTo/SetRewindPose…） |
| `Assets/Scripts/Player/PhysicsActionMode.cs` | 跟轨时严格跟随唯一完美轨道（`body.simulated=false`），脱轨后自由物理（BoxCast 支撑/阻挡/竖直解算），受阻超窗 / 坠落超距 → 死亡 |
| `Assets/Scripts/Judgement/BasicJudgement.cs` | 判定窗（perfect/great/bad/miss）、任意键/触摸输入、**长按状态机**、自动模式、过期 Miss、空按/Bad 连击、**Combo/PerfectCombo 连击计数 + 最高 Combo/PerfectCombo 累计**、检查点重置 |
| `Assets/Scripts/Judgement/JudgementResult.cs` | 判定结果结构（含 `NoteConsumed`/`Derail`）+ `JudgementGrade` |
| `Assets/Scripts/Judgement/GameplayScore.cs` | 结算得分规则（纯函数）：`GameplayScoreCalculator`（节点分 / 完整度分 / 连击分）+ `GameplayScoreResult`（统计 + 三分项 + 总分，满分 1,000,000） |
| `Assets/Scripts/Player/DeathReason.cs` | 死亡原因枚举：`Miss` / `ClickTooFast` / `ContinuousBad` / `OutOfTrack` |

### 2.5 视觉 / 演出反馈

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Judgement/BasicJudgementFeedback.cs` | 判定弹字（Perfect/Great/Miss 菱形、碎片、叉号）+ 早晚方向回声（对象池） |
| `Assets/Scripts/Player/PlayerVisualFeedback.cs` | 角色表现层：输入脉冲、Perfect 锁定、早/晚反应、判定回轨滑动（纯表现，默认 0.12s，不改判定/死亡） |
| `Assets/Scripts/Player/PlayerGroundTrail.cs` | 着地移动时溅出的方块拖尾（对象池复用子物体） |
| `Assets/Scripts/Player/HoldRouteVisuals.cs` | 运行时为每个长按段生成半透明 `LineRenderer`（跟随动作配色，全曲常显） |
| `Assets/Scripts/Player/PerfectRouteLine.cs` | 可选组件：运行时沿整条烘焙轨道生成 `LineRenderer`（与上者功能重叠） |
| `Assets/Scripts/HUD/GameplayConsole.cs` | Canvas 上的滚动日志：Perfect/Early/Late/Too Early/Too Late + 毫秒、空按 `*N` 累加、死亡原因（`Resynchronize`）；同级 `ConsoleData` 计数条同步 Perfect / Great / Bad·Miss / Total；超长文本按行宽自动缩字号 |
| `Assets/Scripts/HUD/GameplayStatPanel.cs` | Canvas 状态面板：复用 StatPanel 现有文本，只显示复活次数（`Player.ReviveCount`）与歌曲时间（`mm:ss.ff`，如 `00:12.34`），不显示字段名 |
| `Assets/Scripts/HUD/GameplayComboDisplay.cs` | Canvas 中上方的连击提示（Combo 数字 + "Combo" 小字）：`Combo>=3` 才显示；全完美（`Combo==PerfectCombo`）金色，否则白色并在 `PerfectCombo>=3` 时于 "Combo" 下额外显示金色 PerfectCombo 数字；连击增加时整体弹跳、跨升阶阈值(20/50/100/200)猛烈跳、断连时迅速抖动再淡出消失；纯显示，文本子物体运行时自动创建 |
| `Assets/Scripts/HUD/RhythmModeOverlay.cs` | 节奏模式滚动条：挂在 CanvasPrefab 的 `RhythmMode` 节点上，`Bar`/`Notes`/`JudgementLine`/`Popup` 在 Prefab 里可拖拽改布局；判定线在最左（0ms），非 `auto` 节点按拍从右向左滚动（颜色沿用 `NodeAppearanceSet`），判定线旁常驻文字原地刷新最新评价（Perfect 金 / Early·Late 蓝 / Too Early·Too Late 红 / Miss 红 / Empty 灰，`*N` 白色），连续相同评价整段放大回弹并累加 `评价*N`，换评价旧文字向上滑出淡出；纯显示，不影响流程 |
| `Assets/Scripts/HUD/JudgementVignette.cs` | 判定晕影：挂在 CanvasPrefab 的 `Canvas` 根节点上，运行时创建全屏方形边缘渐变 `Image`（中心透明、仅四边着色，作为 Canvas 首个子物体渲染在其它 HUD 之下）；订阅 `JudgementResolved`，每次判定闪一下（快速升到峰值再淡出），Perfect 金 / Great 蓝 / Bad·Miss 红；纯显示 |
| `Assets/Scripts/HUD/ComboEdgeParticles.cs` | 连击里程碑四边飘散粒子：挂在 CanvasPrefab 的 `Canvas` 根节点上，运行时创建全屏容器 + 圆形粒子对象池；`Combo>=20` 开始从四边向内飘粒子、`PerfectCombo>=20` 金色、`>=50` / `>=100` / `>=200` 逐级提高出生速率与粒子尺寸，且档位越高速度越快、生命周期越短；插在其它 HUD 之上、`PausePanel` 之下；纯显示 |
| `Assets/Scripts/HUD/GameplayPauseMenu.cs` | Canvas 左上角暂停键 + `PausePanel`：点击或按 `Esc` 暂停/恢复；暂停冻结 `SongClock` 与音频、停 `Time.timeScale`、丢弃待结算输入，恢复时重新调度音频并为长按补发松开；`Restart` 异步重载当前关卡、`Quit` 异步返回主菜单（`mainMenuSceneName`，默认 `Home`），均经 `AsyncSceneLoader` 加载并带遮罩 |
| `Assets/Scripts/HUD/GameplayResultPanel.cs` | Canvas 结算界面：最后一个可判定节点的时间 + `settlementDelaySeconds`（默认 0.3s）到点自动结算（不要求该节点判定成功，Miss 也结束；期间锁判定），冻结时钟/音频、`timeScale=0`，显示总分与详情（Precision / Integrity / Resonance、死亡次数、Perfect / Great / Bad / Miss 数量、最高 Combo / 最高 Perfect Combo）+「回到主菜单」按钮；`Canvas.prefab` 中已摆好 `ResultPanel`（`Dim` + `Window` → `Title` / `TotalScore` / `Details` / `BackToMenu`），数值走合并 `Details` 文本（也兼容逐项文本） |
| `Assets/Scripts/HUD/HomeLineController.cs` | Home 主菜单指针指示线（挂在 `Line`）：在 `LineCenter` 与 `LineEndpoint` 之间画白线；悬停 `Buttons` 下的按钮时把 `LineEndpoint` 移到该按钮配置的 `LineEndPoint`（`targets` 数组，Line 本地坐标，可用右键 `Snap Targets To Buttons` 快速对齐按钮后微调），不悬停时停在最后位置；切换 Set 后不渲染线，直到悬停到第一个按钮，不生成临时物体 |
| `Assets/Scripts/HUD/AsyncSceneLoader.cs` | Home 主菜单 Canvas 与游玩 `Canvas.prefab` 的异步场景加载：点击「进入场景」按钮（`mappings` 按按钮名映射，未映射则按名自动匹配）或由 `GameplayPauseMenu` / `GameplayResultPanel` 调用 `LoadScene` 后淡入全屏遮罩 + 旋转加载动画，`LoadSceneAsync` 加载到 90% 暂停激活，待遮罩就绪且达到最短展示时长再进入场景；遮罩与动画运行时创建，不依赖美术资源 |
| `Assets/Scripts/HUD/HomeQuitController.cs` | Home 退出按钮：监听 `Exit` 点击，先 `GameSettingsStore.Save` 全量保存设置（含 `PlayerPrefs.Save()`），再在构建中 `Application.Quit()`；Editor Play Mode 默认停止播放；`quitButton` 留空时按名字 `Exit` 兜底查找 |
| `Assets/Scripts/Charts/StageVfxEvent.cs` + `StageVfxDriver.cs` | 视效事件（屏幕震动 / 镜头锁定 / 镜头旋转 / **镜头缩放**）；运行时按 `Player.SongTime` 求值：震动经 `CinemachineBasicMultiChannelPerlin` 线性衰减，锁定/旋转/缩放直接驱动当前 `CinemachineCamera` |

### 2.6 舞台动画（物体式：飞入飞出 / 淡入淡出）

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Charts/StageAnimationDriver.cs` | 场景唯一动画调度器：离散事件 + 连续区间统一驱动，避免各组件每帧 `Update` 空转；`SongTime` 回跳自动 resync |
| `Assets/Scripts/Charts/StageAnimationEvent.cs` | 动画事件结构 + `IStageAnimationEventSource`（供时间轴收集） |
| `Assets/Scripts/Charts/StageFlyAnimation.cs` | 物体式飞入/飞出（只改 `localPosition`），并**自行门控碰撞体**（`collideDuringFly` 运行期生效），暴露 `CollisionEnterBeat`/`CollisionExitBeat` 供烘焙在场判断 |
| `Assets/Scripts/Charts/StageDisplayAnimation.cs` | 物体式淡入/淡出（Tilemap / SpriteRenderer / TextMeshPro 的 `color.a`，不碰碰撞体） |

### 2.7 全局设置

`Assets/Scripts/Settings/GameSettingsSO.cs`（`Resources/GameSettings.asset`）：
判定窗、自动模式与偏移、预调度提前量、**设备偏移**、死亡回溯参数、物理参数（跳跃/重力/角速度/快坠/坠落死亡距离/层掩码/受阻窗口/碰撞皮肤/地面探测）、判定反馈尺寸与成功音效、**节奏模式**（滚动节奏条开关与前瞻拍数），
以及本轮的 **视频**（目标帧率 / 分辨率 / 显示模式）、**HUD 开关**（Console / Time&Death / Combo / Vignette / Combo Level Up Effect）。

设置界面相关新增：

| 文件 | 内容 |
| --- | --- |
| `Assets/Scripts/Settings/GameSettingsStore.cs` | PlayerPrefs 持久化（前缀 `Chronotone.Settings.`）+ 启动恢复偏好 + `ApplyVideo` |
| `Assets/Scripts/HUD/SettingsPanelController.cs` | Home 设置面板控制器：开合 + 四页签 + 控件绑定 → 写回 `GameSettingsSO` → 持久化并应用 |
| `Assets/Editor/SettingsMenuBuilder.cs` | 编辑器菜单 `Tools/Chronotone/Build Settings Panel`：在 Home 场景 Canvas 下一次性生成整个设置面板 UI |
| `Assets/Editor/HomeQuitMenu.cs` | 编辑器菜单 `Tools/Chronotone/Setup Home Quit`：给含 `Exit` 按钮的 Canvas 根节点挂 `HomeQuitController` 并绑定退出按钮 |

> 搭建步骤与命名契约见 [`settings-menu.md`](settings-menu.md)。

---

## 3. 编辑器（Chart Timeline）功能汇总

`Assets/Editor/ChartTimelineWindow.cs` + 全部 partial：

| 文件 | 内容 |
| --- | --- |
| `ChartTimelineWindow.cs` | 窗口骨架、序列化状态、lane 布局、事件订阅、`OnGUI` 总调度 |
| `ChartTimelineWindow.Drawing.cs` | 工具栏、标尺、分隔线、播放头、滚动条、框选 |
| `ChartTimelineWindow.Nodes.cs` | 节点选择/框选/创建/删除/复制粘贴、`order`、Y 对齐完美路径、与 Unity 选中双向同步 |
| `ChartTimelineWindow.Input.cs` | 键盘快捷键、轨道鼠标输入、滚轮缩放/平移、边缘滚动 |
| `ChartTimelineWindow.Bpm.cs` | BPM lane（分段箭头、拖动改 beat、右键插入/删除、详情面板改 bpm/speed） |
| `ChartTimelineWindow.Waveform.cs` | 波形 lane（峰值包络，需音频 Decompress On Load） |
| `ChartTimelineWindow.Preview.cs` | 轨迹预览：Scene 视图画选中节点的物理预测线；Y 对齐完美路径 |
| `ChartTimelineWindow.PreviewBeats.cs` | 预览参考节拍 lane（CSV 导入、延迟拍子、判定声） |
| `ChartTimelineWindow.PreviewOverwrite.cs` | 预览节拍 → 铺面覆盖（仅当原谱面无节点） |
| `ChartTimelineWindow.Vfx.cs` | 视效/镜头 lane（震动/锁定/旋转/**缩放**；多选、框选、复制粘贴、批量拖动/删除、详情面板） |
| `ChartTimelineWindow.AnimationEvents.cs` | 动画 lane（淡入淡出/飞入飞出；拖动改拍、悬停高亮、双击定位 owner、区间带 tooltip） |
| `ChartTimelineWindow.CameraFraming.cs` | Scene 视图「镜头取景」叠加（锁定位置/旋转/跟随推算） |
| `ChartTimelineWindow.Playback.cs` | 试听：音频 `PlayScheduled`、倍速、循环；判定音用独立 AudioSource 池 |
| `ChartTimelineWindow.Resize.cs` / `Import.cs` | lane 高度拖拽 / CSV 导入入口 |

其它编辑器脚本：

| 文件 | 内容 |
| --- | --- |
| `ChartSerializer.cs` | `ChartDocument`(JSON) ↔ 场景 `NodeMarker` + `ChartPlayer` 的覆盖式导入导出（含 `tapMode`） |
| `ChartPlayerEditor.cs` | `ChartPlayer` 自定义 Inspector（Bake Stage、烘焙状态、迁移旧数据、免烘焙试玩） |
| `PlayerEditor.cs` | `Player` 自定义 Inspector（显示共享 GameSettings + 跳转编辑） |
| `ChartUnpackMigration.cs` | 旧谱面一次性迁移：解包 Chart 预制体 + 迁移内联烘焙数据 + 删除预制体 |
| `CinemachineSaveDuringPlayConfig.cs` | 关闭 Cinemachine 的 Save During Play |
| `StagePlatformFactory.cs` | Scene 视图 `Ctrl+Shift+E` 在鼠标处生成空 `Platform (N)` Tilemap（吸附格点 + 自动选中 + 打开 Tile Palette + 画笔） |
| `StageAnimationSceneOverlay.cs` | Scene 视图可视化：选中平台的飞入/飞出轨迹 + 拍点/事件标签 |
| `StageFlyGizmo.cs` | Scene 视图直接拖偏移点改飞入/飞出距离与角度（含 Undo） |
| `StagePlatformCenterGizmo.cs` | 平台中心十字 |

---

## 4. 存档与数据流

- **三层存档**：`ChartDocument`（JSON，`Assets/Scripts/Charts/ChartDocument.cs` + `Assets/ChartJson`，camelCase + 字符串枚举）→
  场景（`ChartPlayer` + `NodeMarker` + Tilemap）→ `BakedStageData`（`<场景名> Baked.asset`，可再生）。
- **烘焙一次、运行只读**：`ChartPlayer.Bake()` 扫描 NodeMarker → 生成 `NodeData[]` → `PerfectRouteBuilder.Build()` 模拟 → 写 `BakedStageData`；
  运行阶段只反序列化，未烘焙则报错，绝不自动重烘焙。
- **免烘焙试玩**：`noBakePlaytest` 进入 Play 时内存重建轨道，便于边改边测。
- **西西弗斯模式**：`GameSettings.sisyphusMode` 开启后**所有 `Respawn` 节点不再保存检查点**；
  死亡时回溯到「死亡时刻 - 4 秒」之前的最后一个节点（位置取完美轨道采样，长按头再退一格），
  该节点视为已判定、不重复判定；不足 4 秒则回播放起点。
- **烘焙签名与过期提示**：`Bake` 把节点 / BPM / 物理参数的签名写进 `BakedStageData`；
  打开 Chart Timeline 后每 0.5 秒比对，过期时在工具栏下方显示「当前铺面烘焙过期：…」（不在 Console 报错）。
- **偏移**：`DeviceOffsetMilliseconds`（全局）+ `ChartOffsetMilliseconds`（单谱面）。
  **改偏移不需要重烘焙**：`SongTime` 同时驱动判定与轨道采样，偏移变化只会让两者一起平移（H-01 已修复）。
- **JSON 现状**：只有 `Assets/ChartJson/HotAbnormal(Remix).json`，且为旧格式（含已删除的 `rhythmSegments`、无 `tapMode`）；
  导出默认目录是 `Assets/Charts/`（当前不存在），与仓库约定不一致（隐患 H-11）。
- **JSON 范围**：节点 + BPM + 视效 + 谱面偏移；舞台动画事件与 Tilemap 几何留在场景。

---

## 5. 关卡场景现状（历史快照）

> 以下是 **2026-12-01** 的抽样检测结果，仅作参考；场景内容随时会变，请以编辑器为准（本文不承诺准确性）。
> 当前 `Assets/Scenes/Music` 下有 4 个关卡场景：`CityBlue`、`Glaxiation`、`HotAbnormal(Remix)`、`LamentRain`，
> 每个场景同级都有一个 `<场景名> Baked.asset`。

### 5.1 当时的对象/组件清单（Glaxiation，已确认）

- **Chart** 物体（`scanRoot`）下 218 个 `NodeMarker`，每个带 `Sprite`/`Apperance` 子物体，部分带 `GravityNode` 重力圆心。
- **ChartPlayer**（挂在 Chart 上）：`clip`、`bpmTimeline`（1 段：bpm 70 / speed 8）、`chartOffsetMilliseconds=200`、`bakedData = Glaxiation Baked.asset`、`vfxEvents`（3 条 ScreenShake）。
- **StageVfxDriver**（挂在 Chart 上，绑 player/brain/perlin）、**Player** 预制体实例、**PlayerTrail**、**Main Camera** + **CinemachineCamera**。
- **Grid** 下 1 个静态 `Platform_0` Tilemap（Layer 6）+ 21 个「Platform (N)」Tilemap，每个挂 `StageFlyAnimation` 或 `StageDisplayAnimation`。

### 5.2 当时的结论（部分已过时）

1. `StageAnimationDriver` 已补上；`StageSceneController`（图层式）已删除。动画统一走物体式。
2. 节点为 200+ 独立 GameObject，各自 `SpriteRenderer` → 200+ 次绘制。
3. 命名不统一：静态地台 `Platform_0`（下划线），动画平台 `Platform (N)`（括号）。
4. `GAME_DESIGN.md` §9 的三层分层（Background/Platform/Frontground）在场景中未体现。
5. JSON 真源未覆盖：当时 `Assets/ChartJson` 只有 HotAbnormal 的一份。

---

## 6. 结合其它音游 / 横板游戏的优化建议

> 更新（2026-12-04）：原先的 P0-1（补 `StageAnimationDriver`）与 P1-3（舞台动画统一）**已完成**，
> 下文保留其中仍适用的部分，并新增与当前代码直接相关的项。

对照对象：
- **ADOFAI**：单路径 + 拍点按键，路径一次性烘焙；本项目「完美轨道」即其等价物。
- **Geometry Dash**：纯物理横板 + 关卡对象网格 + 触发器；关卡数据紧凑，死亡即重开。
- **osu! / Muse Dash / Cytus**：谱面为纯文本（timing point + hit object），音符对象池化。
- **Celeste / Hollow Knight**：Tilemap 平台 + 独立触发动画对象分离。

### P0 —— 立即可做、收益大

> 2026-12-04：原 P0-1（烘焙过期检测）与 P0-2（偏移误报）已完成 —— 见下方「已完成」。
> 现在只剩结束态。

**已完成**

1. ~~给烘焙加「过期检测」~~ ✅：签名写入 `BakedStageData`，Chart Timeline 工具栏显示「当前铺面烘焙过期」。
2. ~~把偏移写进烘焙产物~~ ✅（改为更小的修法）：锚点校验只比较位置，改偏移不再报错、也不需要重烘焙。

**待做**

3. **补「谱面结束」状态**（H-04）。
   `Player` 在最后一颗节点消费 + 歌曲结束后停时钟、锁输入、发事件；`BasicJudgement` 在无待判节点时忽略空按。

### P1 —— 需要你在编辑器操作

4. **统一平台物件形态**：动画平台若只是「整块飞入飞出」，把 `Tilemap + TilemapCollider2D` 换成
   单张 `SpriteRenderer` + `BoxCollider2D`，减少 21 份 Tilemap 碰撞网格的维护成本（`StageFlyAnimation` 已能门控碰撞体）。
5. **节点渲染批处理**：200+ 节点各自 `SpriteRenderer` → 打进 `SpriteAtlas` 减少纹理切换；
   后续可考虑自定义渲染器 + GPU Instancing。
6. **统一命名**：`Platform_0` 与 `Platform (N)` 统一约定后重命名（仅场景操作）。

### P2 —— 渲染 / 数据结构打磨

7. **轨道采样密度**：`<场景名> Baked.asset` 约 1.5–2.8 MB（固定步长密集采样）。
   已用独立资产 + 二分插值，现状可接受；若未来长关卡体积敏感，可考虑「节点事件关键帧 + 运行时按需重放」。
8. **视效驱动去分配**：`StageVfxDriver` 每帧 `new List` + `Sort`（H-20），缓存排序结果即可。
9. **输入采集**：判定每帧遍历全部按键（H-24），可缓存数组或用 Input System 回调。
10. **JSON 真源全覆盖**：把 4 首关卡都导出一份 JSON 进版本库，并统一到 `Assets/ChartJson`（H-11）。

---

## 7. 技术债 / 清理候选

| 项 | 说明 | 建议 |
| --- | --- | --- |
| `Chart.cs` / `Node.cs` | 旧的「单 Chart 组件」体系，与 `ChartPlayer`/`NodeMarker` 并存但互不引用 | 确认无引用后退役 |
| `CameraController.cs` | 简单跟随脚本；`target` 为空时 `Update` 会 NRE | 确认无引用后退役 |
| `ChartPlayer.bakedNodes`/`bakedTrackSamples`（内联旧字段） | 仅为迁移保留，新烘焙只写 `bakedData` | 所有场景迁移完成后可移除 |
| `ChartPlayer.dirty` | 只用于 `MarkDirty()` 去重，没有读取方 | 过期检测已改用烘焙签名，可删掉该字段 |
| `PerfectRouteLine` 与 `HoldRouteVisuals` | 运行时两套轨道线（H-21） | 明确二选一 |
| `Assets/ChartJson/HotAbnormal(Remix).json` | 旧格式，缺 `tapMode`、含 `rhythmSegments` | 重导一次，统一格式 |
| `Assets/Charts/` 导出目录 | 代码默认导出目录，仓库未使用 | 统一到 `Assets/ChartJson` |
| 节点命名 `Platform_0` vs `Platform (N)` | 命名不统一 | 统一约定后重命名（仅场景操作） |

---

*本文档对应核心文件：`Assets/Scripts/Charts/ChartPlayer.cs`、`Assets/Scripts/Player/PerfectRoute.cs`、
`Assets/Scripts/Player/Player.cs`、`Assets/Scripts/Player/PhysicsActionMode.cs`、
`Assets/Scripts/Judgement/BasicJudgement.cs`、`Assets/Scripts/Charts/StageAnimationDriver.cs`、
`Assets/Scripts/Charts/StageFlyAnimation.cs`、`Assets/Scripts/Charts/StageDisplayAnimation.cs`、
`Assets/Scripts/Charts/StageCollisionPresence.cs`、`Assets/Scripts/Charts/StageVfxDriver.cs`、
`Assets/Editor/ChartTimelineWindow.cs`（及全部 partial）、`Assets/Editor/ChartSerializer.cs`、
`Assets/Editor/StagePlatformFactory.cs`、`Assets/Editor/StageAnimationSceneOverlay.cs`、`Assets/Editor/StageFlyGizmo.cs`。*
