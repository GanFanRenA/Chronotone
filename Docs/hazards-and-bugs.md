# 隐患与 Bug 台账

> 这是**唯一**记录「可能出问题的地方」的文档：运行时隐患、数据一致性、编辑器工具、性能与文档偏差。
>
> - 基准：`b220acd`（2026-12-03），审计日期 **2026-12-04**。
> - 来源：对 `Assets/Scripts`（37 个脚本）与 `Assets/Editor`（23 个脚本）的逐文件通读 + 交叉引用 grep。
>   **均为代码审查结论，未做实机复现**；场景内组件挂载/坐标问题不在本文范围。
> - 编号规则：`H-xx` 永不回收；`D-xx` 只记文档与实现不一致。
> - 严重度：**高**＝运行时报错/轨道错位/存档损坏；**中**＝特定操作下行为出错；**低**＝体验/性能/提示缺失。

---

## 目录

- [0. 摘要表](#0-摘要表)
- [A. 烘焙与数据一致性](#a-烘焙与数据一致性)
- [B. 判定与玩法](#b-判定与玩法)
- [C. 编辑器与存档](#c-编辑器与存档)
- [D. 性能与生命周期](#d-性能与生命周期)
- [E. 文档偏差（D-xx）](#e-文档偏差d-xx)
- [F. 已排除的「伪问题」](#f-已排除的伪问题)
- [G. 修复优先级建议](#g-修复优先级建议)

---

## 0. 摘要表

| 编号 | 隐患 | 严重度 | 状态 |
| --- | --- | --- | --- |
| H-01 | 改偏移后误报「需要重新烘焙」 | 高 | ✅ 已修复 |
| H-02 | 烘焙过期无检测（节点 / BPM / 物理参数） | 高 | ✅ 已修复（Chart Timeline 提示） |
| H-03 | 检查点位置取自 `NodeData.position`，与轨道/场景可能不一致 | 中 | 未修复（设计假设） |
| H-04 | 谱面结束后无收尾：角色停在末点、按键算空按致死 | 中 | ✅ 已修复（结算界面） |
| H-05 | 初始关闭的碰撞体被烘焙视为「全程不在场」 | 中 | 未修复 |
| H-06 | 长按 / Linear 邻接只在烘焙时硬报错 | 低 | 未修复（体验） |
| H-07 | 自动模式长按尾判固定落在 Great 窗 | 中 | 未修复 |
| H-08 | 长按期间其它按键被丢弃（无输入缓冲） | 中 | 设计如此（记录） |
| H-09 | 越窗按键算空按，三次直接死亡 | 中 | 未修复（设计风险） |
| H-10 | 长按头判 Bad 仍进入长按 | 低 | 待确认 |
| H-11 | 导出目录 `Assets/Charts` 与仓库 `Assets/ChartJson` 不一致；现有 JSON 旧格式 | 高 | 未修复（已记录） |
| H-12 | 导入只删除启用中的节点 → 重复导入叠加 | 中 | 未修复 |
| H-13 | 导入不校验 `schemaVersion` | 中 | 未修复 |
| H-14 | 导入清 `bakedData` 但保留旧 `Baked.asset` | 低 | 未修复 |
| H-15 | BPM 首段 `beat≠0` 只警告 | 中 | 未修复 |
| H-16 | BPM 首段比较用精确浮点 `!= 0f` | 低 | 未修复 |
| H-17 | `ChartUnpackMigration` 硬编码场景并删除 `Chart.prefab` | 低 | 历史工具 |
| H-18 | 波形不可读时无 UI 提示 | 低 | 未修复 |
| H-19 | 无 `StageAnimationDriver` 时永久回退（缓存 null） | 中 | 未修复 |
| H-20 | `StageVfxDriver` 每帧 `new List` + `Sort` | 中 | 未修复 |
| H-21 | `HoldRouteVisuals` 与 `PerfectRouteLine` 功能重叠 | 低 | 设计重叠 |
| H-22 | `GameplayConsole` 会隐藏名为 `Message` 的物体 | 中 | 未修复 |
| H-23 | 缺失重力圆心只警告一次（静态 bool 不重置） | 低 | 未修复 |
| H-24 | 判定每帧遍历全部按键 | 低 | 未修复 |
| H-25 | 首次播放音频引擎冷启动，音乐整体落后于谱面 | 中 | ✅ 已修复 |
| H-26 | `ChartPlayerEditor.cs` 在运行时目录引用 `UnityEditor`，构建报 CS0246 | 高 | ✅ 已修复（移至 `Assets/Editor`） |

---

## A. 烘焙与数据一致性

### H-01 改偏移后误报「需要重新烘焙」 · **高**（已修复）

- **位置**：`Assets/Scripts/Player/PhysicsActionMode.cs`（`EnsurePerfectRoute` 的首点校验）。
- **现象（修复前）**：改 `GameSettings.DeviceOffsetMilliseconds` 或 `ChartPlayer.ChartOffsetMilliseconds` 后进入 Play，
  报「烘焙轨道首点必须对应角色起点和音乐起始时刻，请重新烘焙 Stage」，`perfectRoute` 被置空，角色无法跟轨。
- **原因**：校验拿**当前** `TotalOffsetSeconds` 去比对烘焙时写入的首样本时间
  （`Samples[0].Time = -烘焙偏移`）。
  但 `SongTime` 同时驱动判定（`BasicJudgement`）与轨道采样（`PhysicsActionMode`），
  偏移改变会让两者**一起平移**——偏移本来就只表示「谱面相对音乐」的延迟，**不需要重新烘焙**。
  这是校验写错，不是数据模型问题。
- **修复**（2026-12-04）：
  - 锚点校验只比较**位置**（`Samples[0].Position` 与角色起点），时间不再参与；
  - 改偏移后轨道随 `SongTime` 一起平移，判定与画面保持一致；
  - 只有「角色被移动 / 产物不属于本场景」才会报错，且错误文案改成了对应说明。
- **验证建议**：`Bake Stage` → 改 Device Offset → Play，应正常游玩且不报错。
- **状态**：✅ 已修复。

---

### H-02 烘焙过期无检测（节点 / BPM / 物理参数） · **高**（已修复）

- **位置**：`Assets/Scripts/Charts/ChartPlayer.cs`（`InspectBakedData` / 签名计算）、
  `Assets/Scripts/Charts/BakedStageData.cs`（签名字段）、`Assets/Editor/ChartTimelineWindow*.cs`（工具栏提示）。
- **现象（修复前）**：
  - 改完节点 / 动作 / 力度 / BPM 后直接 Play：运行时**完全看不到改动**——`Player.Nodes` 取自 `bakedData.Nodes`，
    `BasicJudgement.noteTimes` 也随之来自旧数据。没有警告、没有红字，容易误判为「改了没生效」。
  - 改 `GameSettings` 物理参数（跳跃/重力/角速度）后：跟轨段仍按旧参数生成的轨道走，
    脱轨后的自由物理却用新参数——**同一次游玩里两套物理**。
- **原因**：`dirty` 只在 `MarkDirty()` 内部做去重，没有任何读取方；编辑器与运行时都没有「产物是否仍对应当前谱面」的判据。
- **修复**（2026-12-04）：
  1. `Bake` 时把 **节点签名 / BPM 签名 / 物理签名** 写进 `BakedStageData`（FNV-1a，跨进程稳定）；
  2. `ChartTimelineWindow` 每 0.5 秒比对一次（节流，不打断布局），在工具栏下方显示一行提示：
     - 「当前铺面烘焙过期：节点已修改、BPM 已修改、物理参数已修改（运行时仍使用旧产物，请重新 Bake Stage）」
     - 「当前铺面尚未烘焙：进入 Play 前请点击 Bake Stage」
     - 「旧版产物（无签名）：建议重新 Bake Stage 以启用过期校验」
  3. 按你的要求**不在 `Awake` 里加任何报错/禁用**，运行时行为不变，只把提示统一放在 Chart Timeline。
- **边界**：
  - 旧版 `Baked.asset` 没有签名 → 显示「旧版产物」，不误报；
  - 场景里没有 `Player` → 物理部分跳过校验，不误报；
  - 需要先打开 Chart Timeline 才能看到提示（Inspector 未改动）。
- **状态**：✅ 已修复。

---

### H-03 检查点位置取自 `NodeData.position` · **中**

- **位置**：`Assets/Scripts/Player/Player.cs:730-740`（`TryBuildCheckpoint`）、`Player.cs:891-894`（`RespawnTo`）。
- **现象**：死亡回溯后角色瞬移到检查点节点的**作者摆放 Y**。若烘焙后挪过节点、或节点 Y 与轨道实际 Y 不同
  （节点没按 `A` 对齐完美路径），重生位置会偏离轨道；偏差大时可能卡在平台内、立刻再次受阻死亡。
- **原因**：检查点用「节点编辑坐标」而不是「该时刻的轨道采样」。
- **建议**：优先用 `perfectRoute.TrySampleAt(checkpointSongTime)` 的位置；取不到再退回 `NodeData.position`，
  并在差值超过阈值时警告。
- **状态**：未修复（属设计假设：作者会把节点摆在完美路径上）。
  注：西西弗斯模式的回溯点已改用 `PerfectRoute.TrySampleAt` 采样位置；普通 `Respawn` 路径仍用 `NodeData.position`。

---

### H-04 谱面结束后无收尾 · **中**（已修复）

- **位置**：`Assets/Scripts/Player/PerfectRoute.cs:160-170`（末样本之后返回 `false`）、
  `Assets/Scripts/Player/PhysicsActionMode.cs:288-298`（采样失败即 `body.simulated = false` 并 `return`）、
  `Assets/Scripts/Judgement/BasicJudgement.cs:328-330`（无待判节点时按键记空按）、
  `Assets/Scripts/Judgement/BasicJudgement.cs:532-542`（3 次空按→死亡）、
  `Assets/Scripts/Player/Player.cs:301-326`（无结束判断）。
- **现象**：
  1. 最后一颗节点被消费后，轨道 X 停在末节点位置——角色**原地不动**直到歌曲结束；
     歌曲结束后 `TrySampleAt` 返回 `false`，`PhysicsActionMode` 直接 `body.simulated=false` 并 `return`，连拖尾/表现都停住；
  2. 此时 `nextPendingNodeIndex == -1`，任何按键都被记为「空按」；连按 3 次触发 `ClickTooFast` 死亡回溯，
     角色被拉回上一个检查点——玩家会看到「打完了反而倒回去」；
  3. 没有「完成 / 结算 / 停止时钟」的状态或事件。
- **原因**：`SongClock` 设计上不自行停止（注释明确「玩法层可据此做收尾处理」），但玩法层没有实现收尾。
- **复现**：打完最后一颗节点后按 3 次任意键。
- **建议**：
  1. `PerfectRoute` 增加 `IsFinishedAt(songTime)`，或在 `TrySampleAt` 末段保持最后样本；
  2. `Player` 在「最后一个节点已消费 + 歌曲结束」时进入 Finished 状态：停时钟、锁输入、发 `ChartCompleted` 事件；
  3. `BasicJudgement` 在没有待判节点时忽略空按（或只显示提示不计数）。
- **修复**（2026-12-12）：改为「最后一个可判定节点的时间 + 0.3s」自动收尾（不要求该节点判定成功）：
  1. `BasicJudgement` 新增 `MaxCombo` / `MaxPerfectCombo`（跨回溯累计），供结算连击分使用。
  2. 新增 `GameplayScore.cs`（`GameplayScoreCalculator` / `GameplayScoreResult`）：节点分 900000、完整度分 50000−回溯扣分、连击分 50000 封顶，总分 1,000,000。
  3. 新增 `GameplayResultPanel.cs`：按「最后一个可判定节点的时间 + `settlementDelaySeconds`（默认 0.3s）」自动结算
     （不要求该节点判定成功），先锁判定、到点再 `Player.PausePlayback()` + `timeScale=0`，显示总分与详情，
     并借 `Player.IsPaused` 使 `Esc` / 暂停键失效；最后一个节点 Miss 时 `Player` 不再回溯。「回到主菜单」按钮恢复 `timeScale` 后加载 `Home` 场景。
  4. 结算面板已在 `Canvas.prefab` 中摆好（`Canvas` → `ResultPanel` → `Dim` / `Window` → `Title` / `TotalScore` / `Details` / `BackToMenu`，见 `runtime-systems.md` §4.7），脚本按名字自动绑定数值文本与 `BackToMenu` 按钮。
- **状态**：✅ 已修复。

---

### H-05 初始关闭的碰撞体被烘焙视为「全程不在场」 · **中**

- **位置**：`Assets/Scripts/Charts/StageCollisionPresence.cs:96-106`（`if (!collider.enabled) → absentColliders`）。
- **现象**：烘焙时若某平台碰撞体处于 `disabled`（手工关掉、或曾在 Play 中保存过场景导致状态残留），
  该碰撞体被记入 `absentColliders`，**整首歌都不参与轨道模拟**。烘焙出来的轨道会穿过该平台；
  而运行时 `StageFlyAnimation` 又会按拍点把它打开，自由物理被挡 → 跟轨时穿模、脱轨时撞墙。
- **原因**：用「当前启用状态」推断「是否属于外观动画控制」，属于过度推断。
- **建议**：烘焙前扫描并列出 `enabled == false` 的碰撞体，要求确认；或改为只看 `IStageAppearanceAnimation` 的窗口，
  忽略当前 enabled（但需处理「本来就该全程关闭」的平台，可用单独标记）。
- **状态**：未修复（概率低，但排查成本高）。

---

### H-06 长按 / Linear 邻接只在烘焙时硬报错 · **低**

- **位置**：`Assets/Scripts/Node/NodeMarker.cs:270-357`（编辑期仅 `Debug.LogWarning`）、
  `ChartPlayer.cs:573-599`（长按校验）、`ChartPlayer.cs:605-633`（Linear 校验）。
- **现象**：编辑期把长按放在最后一个节点、或把两个长按挨在一起、或把 Linear 放在最后，都只是 Console 警告；
  直到点 `Bake Stage`（或勾免烘焙试玩进 Play）才中止，错误信息虽然清楚，但反馈太晚。
- **建议**：时间轴保存/切换目标/进入 Play 前做一次聚合校验并阻断，或在节点 Inspector 上给出红色提示。
- **状态**：未修复（体验问题）。

---

## B. 判定与玩法

### H-07 自动模式长按尾判固定落在 Great 窗 · **中**

- **位置**：`BasicJudgement.cs:508-530`（`GetHoldAutoReleaseTime`）、`BasicJudgement.cs:441-457`（尾判）、
  `BasicJudgement.cs:312-318`（自动输入偏移）。
- **现象**：`autoModeEnabled = true` 且 `autoPlayOffsetMilliseconds != 0` 时，长按头判按偏移判为 Great，
  尾部松开时刻 = `tailTime + offset`，`timeDelta = offset` → `GradeFor` 必然返回 Great。
  自动模式下长按**永远拿不到 Perfect**。
- **原因**：尾判复用了「自动输入偏移」，把「模拟输入时刻」直接当成「判定误差」。
- **建议**：自动模式下尾判强制 Perfect（或松开时刻取 `tailTime`，偏移只作用于按下）。
- **状态**：未修复。

---

### H-08 长按期间其它按键被丢弃 · **中**

- **位置**：`BasicJudgement.cs:174-199`。
- **现象**：`holdActive` 时 `continue` 掉所有其它按键的按下；松开只监听触发长按的那个键（触摸则只看主触点）。
  玩家在长按中提前按下一颗（想抢拍）完全没有反馈，且不进入队列。移动端多指操作时尤其明显。
- **原因**：长按状态机刻意只维护「一个按住源」。
- **建议**：至少保留「其它键按下 → 提前释放长按」的语义；或缓存按下事件，长按结束当帧消费。
- **状态**：设计如此，记录为体验隐患。

---

### H-09 越窗按键算空按，三次直接死亡 · **中**

- **位置**：`BasicJudgement.cs:341-347`（超出 `badWindow` → `RegisterEmptyPress`）、`BasicJudgement.cs:532-542`。
- **现象**：玩家在节点前 >`badWindow`（默认 0.24s）连按三次，直接 `ClickTooFast` 回溯；
  判定窗内按错（太早/太晚）反而不算空按。新手试玩时很容易「连续按几下就死」。
- **建议**：按「距离窗口的远近」分级（例如超出 1s 才计空按），或给空按加音效/屏幕提示，让玩家知道是空按而不是漏拍。
- **状态**：未修复（设计风险，`GameplayConsole` 已有 `*N` 提示可缓解）。

---

### H-10 长按头判 Bad 仍进入长按 · **低（待确认）**

- **位置**：`BasicJudgement.cs:387-412`（`ResolveHoldHead` 不检查 grade）。
- **现象**：头判为 Bad（仍在 badWindow 内）时仍 `holdActive = true`，`Player` 对 Bad 走 `AttachTrack()`。
  即「按早了但没脱轨」。这与文档里「Bad 不算判定成功」的表述不冲突（Bad 不计成功），
  但与「长按必须按准」的直觉有出入，需要作者确认是否符合设计。
- **建议**：若规则应为「Bad 不进入长按」，则 `ResolveHoldHead` 只在 `Perfect/Great` 时置 `holdActive`。
- **状态**：待确认（无代码改动）。

---

### H-25 首次播放音频引擎冷启动，音乐整体落后于谱面 · **中**（已修复）

- **位置**：`Assets/Scripts/Player/Player.cs`（`Awake` / `CountdownThenBeginPlayback` / `BeginPlayback`）、
  `Assets/Scripts/Audio/AudioEngineWarmer.cs`、`Assets/Scripts/HUD/GameplayCountdown.cs`、`Assets/Prefabs/Scene/Canvas.prefab`（Countdown 节点）。
- **现象（修复前）**：会话内**第一条命**的音乐比谱面晚出声——玩家按 `SongTime` 准点开跑、已经走了一段前奏，
  音乐才进来，导致「音乐和节点卡不上」；死亡重生一次后恢复对齐。LamentRain 最明显，CityBlue 暂未暴露。
- **原因**：`SongClock` 与玩家/节点/判定都跑在 `AudioSettings.dspTime` 上，音乐用 `PlayScheduled` 同源调度；
  但 Unity 的混音器 / DSP 图在**会话内第一次真正播放音频时才初始化**，首个 `PlayScheduled` 会比计划时刻晚。
  原来的协程只等 `clip.loadState == Loaded`（等数据），没有预热引擎本身，
  所以冷启动那一发仍偏；重生时 `RespawnToLatestCheckpoint` 重新 `Seek` + `PlayScheduled`，引擎已热，就对齐了。
- **修复**（2026-12-11）：
  1. 新增 `AudioEngineWarmer`（会话级一次性）：在 `Player.Awake` 最前面播一段约 0.1 秒静音片段
     （`AudioClip.Create` 全零采样 + 隐藏宿主 `AudioSource`，播完自毁），把引擎焐热；
  2. 开局改为 `CountdownThenBeginPlayback`：先显示 3 秒倒数（`GameplayCountdown`，期间锁输入），
     并行 `LoadAudioData` 并借这 3 秒窗口完成引擎预热，归零后再 `BeginPlayback`，保证首个 `PlayScheduled` 采样级准时。
- **验证建议**：冷启动（重新 Play / 重新打包）后直接进 LamentRain，第一条命应音画对齐，无需先死一次。
- **状态**：✅ 已修复。

---

### H-26 `ChartPlayerEditor.cs` 在运行时目录引用 `UnityEditor` · **高**（已修复）

- **位置**：`Assets/Scripts/Charts/ChartPlayerEditor.cs` → 现 `Assets/Editor/ChartPlayerEditor.cs`。
- **现象（修复前）**：构建播放器时编译报 `CS0246`：`Editor` / `CustomEditor` / `SerializedProperty` 找不到
  （`using UnityEditor;` 所在的脚本位于非 `Editor` 文件夹）。
- **原因**：`Assets/Scripts/Charts` 属运行时程序集，播放器构建不引用 `UnityEditor`；同目录的
  `ChartPlayer.cs` / `Chart.cs` / `StageFlyAnimation.cs` 等都用 `#if UNITY_EDITOR` 保护了编辑器代码，
  唯独这个自定义 Inspector 漏了保护。
- **修复**（2026-12-17）：将 `ChartPlayerEditor.cs` 及其 `.meta` 移至 `Assets/Editor/`，
  编入编辑器程序集，不再进入播放器构建。文件位置说明已同步到 `editor-tooling.md` / `runtime-systems.md`。
- **验证建议**：重新编译并构建播放器，`ChartPlayerEditor` 相关 `CS0246` 应全部消失。
- **状态**：✅ 已修复。

---

## C. 编辑器与存档

### H-11 导出目录不一致 + 现有 JSON 是旧格式 · **高**

- **位置**：`Assets/Editor/ChartSerializer.cs:106`（`Path.Combine(Application.dataPath, "Charts")`）、
  `ChartSerializer.cs:113`（日志写死 `Assets/Charts/`）、菜单 `导出到 Assets/Charts/ 目录`。
  仓库实际：`Assets/ChartJson/HotAbnormal(Remix).json`；`Assets/Charts` **不存在**。
- **现象**：
  1. 用「导出到目录」会把 JSON 写到新建的 `Assets/Charts/`，与仓库约定位置分裂；
  2. 仓库里唯一一份 JSON 是旧格式：含已删除的 `rhythmSegments`、节点带
     `segmentTemplateId/segmentInstanceId/segmentTemplateNodeIndex`、**没有 `tapMode`**、`vfx` 为空；
  3. 重新导出会丢掉旧字段，产生一次性大 diff；重新导入旧文件则静默丢弃节奏段字段。
- **原因**：目录常量与仓库约定未同步；节奏段删除后没有重导存量 JSON。
- **建议**：统一为 `Assets/ChartJson`（常量 + 菜单文案）；补一个「重导全部关卡 JSON」的编辑器菜单，
  在版本控制里一次性完成格式迁移；并在 `chart-authoring-design.md` 里注明「JSON 目前是辅助，不是唯一真源」。
- **状态**：未修复，已在文档中记录。

---

### H-12 导入只删除启用中的节点 · **中**

- **位置**：`ChartSerializer.cs:254`：`root.GetComponentsInChildren<NodeMarker>(false)`。
- **现象**：未激活（Hierarchy 里灰色）的 `NodeMarker` 不会被删除。重复导入后同一 beat 出现两个节点，
  后续 `Bake` 的排序/命名（`Node_{i}`）与判定顺序会变得不可预测。
- **建议**：改为 `GetComponentsInChildren<NodeMarker>(true)`（与 `Bake` 的「只烘焙启用节点」是两回事，
  导入需要彻底清空）。
- **状态**：未修复（潜在数据污染，建议优先修）。

---

### H-13 导入不校验 `schemaVersion` · **中**

- **位置**：`Assets/Scripts/Charts/ChartDocument.cs:13`（写出 `schemaVersion = 1`）、
  `ChartSerializer.cs:195-221`（`ApplyDocument` 无版本分支）。
- **现象**：任意版本的 JSON 都按当前结构反序列化；字段改名/删除时静默丢数据，且没有任何提示。
- **建议**：`ApplyDocument` 开头读 `doc.schemaVersion`，未知版本弹窗并列出差异；预留 `migrate` 钩子。
- **状态**：未修复。

---

### H-14 导入清 `bakedData` 但保留旧资产 · **低**

- **位置**：`ChartPlayer.cs:1073-1078`（`ClearBakedData` 只置空引用与内联数组）。
- **现象**：导入后 `bakedData = null`，磁盘上的 `<场景名> Baked.asset` 仍在。重新 Bake 会覆盖同路径（`GetOrCreateBakedDataAsset`），
  一般无害；但场景复制/改名后会留下孤儿资产（每个约 1.5–2.8 MB）。
- **建议**：导入后提示「需重新烘焙」；可选加一个「清理未引用 Baked.asset」菜单。
- **状态**：未修复（低）。

---

### H-15 BPM 首段 `beat≠0` 只警告 · **中**

- **位置**：`ChartSerializer.cs:241`（警告）、`Assets/Scripts/Timing/BpmTimeline.cs:171-186`（`BeatToSeconds` 从首段起按 0 秒累加）。
- **现象**：首段 `beat = 2` 时，`BeatToSeconds(2) = 0`，所有节点/视效相对音乐**整体提前约 2 拍**；
  轨道 X 仍从 `root.position.x` 起算，画面与音乐对不上；导入只打一行警告。
- **建议**：导入时强制 `segments[0].beat = 0`（或弹窗要求确认），并在 BPM lane 里禁止把首段拖离 0。
- **状态**：未修复。

---

### H-16 BPM 首段比较用精确浮点 · **低**

- **位置**：`ChartSerializer.cs:241`：`segments[0].beat != 0f`。
- **现象**：`1e-7` 的误差（甚至 `-1e-7`）也会触发警告；不影响正确性，只是噪音，容易让人误以为 JSON 有问题。
- **建议**：`Mathf.Abs(segments[0].beat) > 1e-4f`。
- **状态**：未修复。

---

### H-17 `ChartUnpackMigration` 硬编码场景并删除预制体 · **低**

- **位置**：`Assets/Editor/ChartUnpackMigration.cs:16-20`（两个场景路径）、`:87-91`（删除 `Assets/Prefabs/Scene/Chart.prefab`）。
- **现象**：新增关卡不会被处理；重复执行时「删除预制体」逻辑仍在；对未迁移过的工程误执行会改变资产结构。
- **建议**：改为遍历/选择场景；删除前二次确认；或在已完成后从菜单移除。
- **状态**：历史一次性工具，保留但需注意。

---

### H-18 波形不可读时无 UI 提示 · **低**

- **位置**：`Assets/Editor/ChartTimelineWindow.Waveform.cs:41-45`（`loadType != DecompressOnLoad` → `waveformUnreadable`）、`:70-75`（`GetData` 失败仅 `Debug.LogWarning`）。
- **现象**：波形 lane 空白，没有文字说明；用户会以为工具坏了。
- **建议**：在 lane 内画 `HelpBox`：「音频需设为 Decompress On Load 才能显示波形」。
- **状态**：未修复（体验）。

---

## D. 性能与生命周期

### H-19 无 `StageAnimationDriver` 时永久回退 · **中**

- **位置**：`Assets/Scripts/Charts/StageAnimationDriver.cs:98-110`（找不到就把 `driverLookupDone = true`，本会话不再重试）、
  `StageFlyAnimation.cs:77-127` / `StageDisplayAnimation.cs:76-142`（回退为每帧 `Update`）。
- **现象**：场景缺 driver → 每个动画组件每帧自算，200+ 平台时开销明显；
  且即使运行中途补上 driver（或 driver 晚启用），组件也不会重新注册。
- **建议**：允许周期性重试（例如每 N 帧）或在 driver `OnEnable` 时广播；至少提示一次已经足够显眼。
- **状态**：未修复。

---

### H-20 `StageVfxDriver` 每帧分配 · **中**

- **位置**：`Assets/Scripts/Charts/StageVfxDriver.cs:283-289`（旋转事件 `new List` + `Sort`）、`:370-376`（缩放同理）。
- **现象**：每帧两次 `List` 分配 + 排序，即使没有旋转/缩放事件；长时间游玩产生 GC 峰值。
- **建议**：启动时按类型缓存排序后的数组；无事件时直接返回；或复用 `StageAnimationDriver` 的离散调度。
- **状态**：未修复。

---

### H-21 `HoldRouteVisuals` 与 `PerfectRouteLine` 功能重叠 · **低**

- **位置**：`Assets/Scripts/Player/HoldRouteVisuals.cs:21-94`（长按段）+ `PerfectRouteLine.cs:42-46`（整条轨道）。
- **现象**：两者都在运行时生成 `LineRenderer`；同时启用会重复绘制，宽度/颜色/排序不同会视觉打架。
- **建议**：明确用途：`HoldRouteVisuals`（长按提示）默认开；`PerfectRouteLine`（调试）默认关或只在编辑器预览使用。
- **状态**：设计重叠，文档化。

---

### H-22 `GameplayConsole` 会隐藏名为 `Message` 的物体 · **中**

- **位置**：`Assets/Scripts/HUD/GameplayConsole.cs:619-626`。
- **现象**：`Start()` 无条件查找容器（ConsolePanel）下名为 `Message` 的子物体并 `SetActive(false)`；若该节点承担其它 HUD 用途会被静默隐藏。`ConsoleData` 是 ConsolePanel 的兄弟节点，不受影响。
- **建议**：改为 Inspector 显式引用「旧占位物体」，或只在编辑器（`#if UNITY_EDITOR`）执行一次。
- **状态**：未修复（低概率但难排查）。

---

### H-23 缺失重力圆心只警告一次 · **低**

- **位置**：`Assets/Scripts/Node/NodeMarker.cs:44`（`static bool missingGravityDotReported`）、`:200-217`。
- **现象**：静态标记跨场景、跨 Play 会话不重置；第一个节点警告后，其余节点静默，批量新增节点时容易漏配。
- **建议**：`[RuntimeInitializeOnLoadMethod]` 重置，或按 `NodeMarker` 实例去重。
- **状态**：未修复（体验）。

---

### H-24 判定每帧遍历全部按键 · **低**

- **位置**：`Assets/Scripts/Judgement/BasicJudgement.cs:167-181`（`Keyboard.current.allKeys`）。
- **现象**：每帧遍历 100+ 个 `KeyControl`（`wasPressedThisFrame`），移动端/低端机有固定开销。
- **建议**：缓存按键数组；或改用 Input System 的 `onAnyButtonPress` 回调。
- **状态**：未修复（量级小，但属于每帧固定成本）。

---

## E. 文档偏差（D-xx）

> 本轮已处理；保留记录以便追溯「为什么文档改了」。

| 编号 | 位置 | 原问题 | 处理 |
| --- | --- | --- | --- |
| D-01 | `GAME_DESIGN.md` §9.3 | 仍把「硬切换显隐 / `StageSceneController`」当现状，组件已删除 | 改为物体式演出并注明历史 |
| D-02 | `GAME_DESIGN.md` §10.3 | 声称「新增 `StageSceneController.cs`」 | 标注为历史实现，已删除 |
| D-03 | `GAME_DESIGN.md` §7.3 / §8.2 | 说烘焙数组直接序列化在场景组件上 | 改为独立 `BakedStageData` 资产 |
| D-04 | `GAME_DESIGN.md` §4 | 列出已不存在的 `globalOffsetSeconds` / `timelineNodeClickVolume` | 改为 `deviceOffsetMilliseconds` 等真实字段 |
| D-05 | `GAME_DESIGN.md` §2 | 缺 `NodeTapMode`（长按） | 补枚举与语义 |
| D-06 | `chart-authoring-design.md` §4.1 | 用 `globalOffsetSeconds`，与实现不符 | 改为 `chartOffsetMilliseconds` |
| D-07 | `chart-authoring-design.md` §4.3 | 节点契约缺 `tapMode` | 补字段与说明 |
| D-08 | `chart-authoring-design.md` §5–§7 | 把已实现的 BPM lane / 波形 / CSV / JSON 仍列为待做，并引用不存在的文件 | 标注实现状态与真实文件 |
| D-09 | `implementation-summary.md` | 缺长按、Linear、镜头缩放、HUD、长按轨迹、`PerfectRouteLine` 等；§6 仍引用已删组件 | 补齐并刷新 |
| D-10 | 全仓 | 无运行时手册 / 编辑器手册 / 隐患台账 | 新增 4 份文档 |

---

## F. 已排除的「伪问题」

审计中出现过、但**确认不是 bug** 的项，避免以后重复怀疑：

| 现象 | 为什么不是问题 |
| --- | --- |
| `SongTime` 在调度等待期为负数 | `SongClock` 的设计：`-TotalOffset + t`，`t<0` 时本来就是负的；`Player.Update` 会直接返回 |
| 首样本时间 = `-TotalOffsetSeconds` | 烘焙锚点的定义；偏移变化不需要重烘焙（H-01 已修复） |
| `Bake` 用 `GetComponentsInChildren<NodeMarker>(false)` | 有意只烘焙启用节点；与 H-12 的「导入」场景不同 |
| `BasicJudgement` 没有 `Update` | 由 `Player.Update` 调 `CaptureInput`、`FixedUpdate` 调 `Tick`，保证单一路径 |
| 跟轨时 `body.simulated = false` | 轨道是唯一权威，物理不推进是设计 |
| `PhysicsActionMode` 忽略带 `NodeMarker` 父级的碰撞体 | 防止节点自带的装饰碰撞体挡路 |
| `PerfectRoute.TrySampleAt` 末样本之后返回 `false` | 语义正确；缺少收尾逻辑是 H-04 |
| `StageDisplayAnimation` 对节点 `Apperance` 的额外识别 | 历史兼容（节点预制体把本体放在 `Sprite/Apperance`），不是冗余代码 |
| `CameraController.cs` 存在但关卡用 Cinemachine | 遗留脚本；只要场景里没挂就不参与运行（挂了且 `target` 为空会 NRE，属于「别用」而非 bug） |
| `ChartPlayer.dirty` 没用上 | 这是 H-02 的证据，不是「已实现过期检测」（现已由签名 + Chart Timeline 替代） |
| 「改偏移必须重烘焙」 | 错误认知（随 H-01 修正）：SongTime 同时驱动判定与轨道采样，偏移变化只是让两者一起平移 |
| 回溯期间不采集输入 | 预期：回溯锁控制（`IsControlLocked`） |

---

## G. 修复优先级建议

> **已修复（2026-12-04）**：H-01（偏移误报）、H-02（烘焙过期提示）。
> 下面只剩未修复项。

| 顺序 | 编号 | 理由 |
| --- | --- | --- |
| 1 | **H-12 / H-13 / H-11** | 存档正确性与目录治理；JSON 是长期资产，越晚迁移越痛 |
| 2 | **H-04** | 结束态缺失会让玩家在曲末莫名回溯，属于可感知的玩法缺陷 |
| 3 | **H-07 / H-09** | 判定体验；改动小（自动模式尾判、空按分级） |
| 4 | **H-19 / H-20 / H-24** | 性能；在长关卡/低端机上体感明显 |
| 5 | 其余 | 体验与工具打磨，可按需排期 |

### 建议加一个「编辑器自检」菜单

把以下检查收进一个 `Window/Rhythm/自检` 菜单，能在不开 Play 的情况下暴露大部分 A/C 类隐患：

1. 场景里 `ChartPlayer` 数量、`bakedData` 是否存在、签名是否与当前节点/BPM/物理参数一致（H-02）；
2. 长按/Linear 邻接、重复 beat、首段 BPM（H-06 / H-15）；
3. `enabled == false` 的碰撞体清单（H-05）；
4. 未激活 `NodeMarker` 清单（H-12）；
5. 场景是否缺 `StageAnimationDriver` / `CinemachineBasicMultiChannelPerlin`（H-19 / 配置问题）。

---

*相关文档：[`runtime-systems.md`](runtime-systems.md)、[`bake-and-dataflow.md`](bake-and-dataflow.md)、[`editor-tooling.md`](editor-tooling.md)、[`README.md`](README.md)。*
