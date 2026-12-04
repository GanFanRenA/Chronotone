# Chronotone 制谱存档与工作流设计

> 目标：在不推翻现有代码骨架的前提下，确定「谱面如何保存」的长期方案，简化 BPM 时间轴的使用，并改善 **Tilemap 创作 / NodeMarker 放置 / 听卡点** 三条工作流。
>
> 本文档只做设计，不含已实现代码。字段名尽量与现有类型（`NodeData` / `BpmSegment` / `StageVfxEvent`）保持一致，方便后续直接落地。
>
> **状态（2026-12-04 校订）**：§5–§8 中的 M1–M5 大部分已落地——BPM lane、波形 lane、CSV 预览节拍、JSON 导入导出、
> 单音试听、舞台动画时间轴均已实现；`StageSceneController`（图层式）路线**已废弃并删除**，改为物体式动画组件。
> 本文保留为「设计意图与数据契约」参考；**实际行为以 [`bake-and-dataflow.md`](bake-and-dataflow.md) 与
> [`editor-tooling.md`](editor-tooling.md) 为准**。JSON 目前只是「辅助导出」，并非唯一真源（见 §3 的说明）。

---

## 1. 目标与原则

1. **单一可移植真源**：谱面有一个纯文本（JSON）表示，可 git diff、可外部工具/AI 生成、可分享、可换机重建。
2. **场景是表现层 + 制作视图**：Tilemap、碰撞、精灵、舞台动画这些「表现」留在 Unity 场景里；节点摆放、预览、试听这套「制作体验」也留在场景/编辑器里。
3. **烘焙产物可再生**：`BakedStageData` 是纯派生数据，不进版本库、不写进 JSON。
4. **不推翻现有数据形状**：复用 `BpmSegment` / `NodeData` / `StageVfxEvent` / `SegmentTemplate`，JSON 与它们一一对应，导入导出是「映射」而非「重构」。

---

## 2. 现状与问题（简）

| 问题 | 现状（2026-12-01 记录） | 现状（2026-12-04） |
|---|---|---|
| 无文本真源 | 节点是 `scanRoot` 下的 `NodeMarker` GameObject，BPM/视效序列化在 `ChartPlayer` 上 | ⚠️ 部分解决：`ChartSerializer` 已能导入导出，但只有 1 份旧格式 JSON；场景仍是主数据 |
| BPM 编辑弱 | `BpmTimeline` 是 plain `[Serializable]` class，只能在 Inspector 填数字 | ✅ 已解决：`ChartTimelineWindow.Bpm.cs`（箭头拖动/插入/删除/详情面板） |
| 听卡点低效 | 靠「循环播放 + K 打拍标记 + 事后 J 落节点」 | ✅ 改善：波形 lane、CSV 预览节拍、单音模式（K）、判定音 |
| Tilemap 登记繁琐 | `StageSceneController` 的 layer def / binding / 显隐事件手工填 | ✅ 路线变更：图层式已删除，改为物体式 `StageFlyAnimation`/`StageDisplayAnimation` + `StageAnimationDriver` |

---

## 3. 三层存档模型（核心）

把「一个关卡」拆成三层，职责与生命周期分开：

| 层 | 载体 | 内容 | 进 git？ | 可再生？ |
|---|---|---|---|---|
| **A. ChartDocument** | `*.json`（纯文本） | 纯游戏数据：BPM、节点、视效、节奏段、偏移 | ✅ 是（唯一真源） | 手工/工具生成 |
| **B. Scene（表现+制作）** | Unity 场景 + `ChartPlayer` | Tilemap/碰撞/精灵/舞台动画 + 节点摆位/预览 | ⚠️ 仅工程内部 | 可被 A 重建 |
| **C. BakedStageData** | `<场景名> Baked.asset` | 节点缓存 + 完美轨道采样 | ❌ 否 | ✅ 可重烘焙 |

**关键结论**：JSON（A 层）是唯一真源；场景（B 层）从 JSON 导入重建，编辑后再导出回 JSON；烘焙（C 层）随时重算。

> **2026-12-04 现状**：这是**目标**，不是现状。当前实际是「场景为主、JSON 为辅助」：
> 4 个关卡场景都有 `Baked.asset`，但只有 `Assets/ChartJson/HotAbnormal(Remix).json` 一份 JSON（且是旧格式）。
> 在把 JSON 补齐为真源之前，别按「JSON 是真源」的假设去删场景或批量重导（见 [`hazards-and-bugs.md`](hazards-and-bugs.md) H-11）。

### 建议的日常流程

1. 编辑：在场景 + Chart Timeline 里摆节点、画 Tilemap、听卡点（体验不变）。
2. 归档：完成一段 → **导出 `chart.json`** → 提交 git（只提交 json，场景作为工程工作区）。
3. 复用/换机/AI 生成：从 `chart.json` **导入重建** 场景节点与 ChartPlayer 数据。

> 折中说明：osu!/ADOFAI 等社区是「纯文本即编辑器」，但那是长期生态产物。本项目**第一阶段保留场景编辑器为制作面**，JSON 做归档/交换，可先用「覆盖式导入导出」起步，避免一开始就做双向实时同步（复杂度高、收益后置）。

---

## 4. ChartDocument 数据契约（JSON Schema）

### 4.1 顶层结构

```jsonc
{
  "schemaVersion": 1,
  "song": {
    "id": "DemoSong",
    "clip": "Assets/Audio/demo.ogg",        // 引用路径，不内嵌音频
    "chartOffsetMilliseconds": 0             // 单谱面偏移（对应 ChartPlayer.ChartOffsetMilliseconds）
  },
  "bpm": [ /* BpmSegment[]，见 4.2 */ ],
  "nodes": [ /* 扁平化节点列表，见 4.3 */ ],
  "vfx": [ /* StageVfxEvent[]，见 4.4 */ ]
  // rhythmSegments 已于 2026-12-02 随节奏段功能一起删除（见 4.5）
}
```

### 4.2 BPM 时间轴 `bpm[]`

与 `BpmSegment` 完全一致，**首段 `beat` 必须为 0**：

```jsonc
{ "beat": 0,  "bpm": 120, "speed": 5 },
{ "beat": 16, "bpm": 150, "speed": 6 }
```

| 字段 | 含义 |
|---|---|
| `beat` | 该段起点（逻辑拍） |
| `bpm` | 每分钟拍数 → 决定 **时间轴**（beat→秒） |
| `speed` | 每拍沿 X 的格数 → 决定 **空间轴**（beat→世界 X） |

> 职责分离是现状已有的正确设计：**bpm 管「快慢」，speed 管「疏密」**。文档化后避免混淆，无需改动数据结构。

### 4.3 节点 `nodes[]`（扁平化）

采用**展开后的扁平列表**，与运行时 `NodeData` 一一对应；节点 X **不存储**，由 `beat + bpm.speed` 派生（即 `ChartPlayer.XAtBeat`），只显式存 `positionY`：

```jsonc
{
  "beat": 4, "order": 0,
  "action": "Jump", "gravity": "None",
  "auto": false, "visible": true, "tapMode": "Tap",
  "strength": 0,   // strength=0 → 用 GameSettings 默认
  "positionY": 0.8
}
```

| 字段 | 类型 | 必填 | 对应 |
|---|---|---|---|
| `beat` | number | 是 | `NodeData.beat` |
| `order` | int | 是 | `NodeData.order`（未来同拍多押） |
| `action` | string 枚举 | 是 | `NodeAction`：`None`/`Jump`/`FastFall`/`Respawn`/`Linear` |
| `gravity` | string 枚举 | 是 | `NodeGravity`：`None`/`Normal`/`Reset` |
| `auto` | bool | 是 | `NodeData.auto` |
| `visible` | bool | 是 | `NodeData.visible` |
| `tapMode` | string 枚举 | 是 | `NodeTapMode`：`Tap`/`Hold`（长按必须后接手动或 Auto 节点） |
| `strength` | number | 是 | `NodeData.strength`（`0`=默认力度；`Linear` 时为目标 Y，0/负数有效） |
| `positionY` | number | 是 | `transform.position.y` |

> 原 `segmentTemplateId` / `segmentInstanceId` / `segmentTemplateNodeIndex`（节奏段标记）已随节奏段功能于 2026-12-02 删除；
> `tapMode` 于长按功能落地时新增（现有 `Assets/ChartJson/HotAbnormal(Remix).json` 早于该字段，见隐患 H-11）。

**关键决策**：
- **不存 X**：X = `XAtBeat(beat)`，存了会与 BpmTimeline 漂移，是双源。
- **字符串枚举**：JSON 可读、可扩展；导入时映射回 enum。
- **`schemaVersion`**：预留未来字段迁移（延续已有 `NodeDataVersion` 的思路）。

### 4.4 视效 `vfx[]`

与 `StageVfxEvent` 一一对应：

```jsonc
{ "beat": 4, "kind": "ScreenShake", "durationBeats": 1, "strength": 0.25, "frequency": 1 }
```

（`kind` 现有 `ScreenShake` / `CameraLock` / `CameraRotate` / `CameraZoom`；按类型只读对应字段：
锁定用 `positionX`、`positionY`、`enterSeconds`、`leaveSeconds`，旋转用 `rotationAngle`、`counterClockwise`、`rotationDuration`，
缩放用 `orthographicSize` 与 `durationBeats`（过渡拍数，结束后保持目标尺寸）。）

### 4.5 节奏段 `rhythmSegments`（已废弃，2026-12-02 删除）

> 该功能已从代码中移除：`RhythmSegment` / `SegmentTemplate` 数据模型、Chart Timeline 的节奏段轨道、`G` 键、`ChartPlayer` 上的 `rhythmSegments` / `segmentTemplates` 字段，以及 JSON 导入导出里的 `rhythmSegments` 段都已删除。
> 下面保留原设计说明，仅作历史参考。

与 `RhythmSegment` / `SegmentTemplate` 一致，节点/视效在 `nodes[]`/`vfx[]` 里**已展开**，此处只存「模板定义 + 实例放置」作为可复用元数据：

```jsonc
{
  "templates": [
    {
      "id": "tpl_abc", "name": "副歌起跳", "durationBeats": 4,
      "nodes": [ { "relativeBeat": 0, "action": "Jump", /* ...同节点字段 */ } ],
      "vfx":  [ /* 相对拍视效 */ ]
    }
  ],
  "instances": [
    { "templateId": "tpl_abc", "instanceId": "inst_1", "startBeat": 8 }
  ]
}
```

> 选择「扁平化 + 段标记」而非「只存模板」：导入无需展开逻辑、导出无需反推模板，直接对 `NodeMarker` 上已有的 `segmentTemplateId/segmentInstanceId/segmentTemplateNodeIndex` 字段做映射，最省事。

### 4.6 明确**不**放进 JSON 的东西

| 内容 | 原因 |
|---|---|
| 烘焙轨道采样（`BakedStageData`） | 可重烘焙，写进去会膨胀到上万条 |
| 舞台动画事件（`StageFlyAnimation` 飞入飞出 / `StageDisplayAnimation` 淡入淡出） | 散在各平台物体上，纳入会让复杂度翻倍；后续单独设计「舞台演出 JSON」 |
| 音频二进制 | 只存引用路径 |
| Tilemap 几何/精灵 | 属表现层，留在场景 |

---

## 5. BpmTimeline 的处理（保持简单）

**不重写数据结构**，`BpmSegment {beat, bpm, speed}` 形状不动，只补三个「输入入口」：

> 状态：三个入口均已实现（BPM lane 箭头/拖动/右键插删、`B` 键在播放头插入、波形 lane 辅助定位；tap-tempo 未实现）。

1. **BPM lane（可视化）**：在 Chart Timeline 加一条 lane，每段一条色带，拖边界改 `beat`、双击/详情面板改 `bpm`/`speed`（仿现有 Vfx lane 的交互）。改完 `targetPlayer.UpdatePos(受影响起始拍)` 重算后续节点 X，并 `MarkDirty` + 失效预览。
2. **播放头插 BPM 变化**：快捷键（如 `B`）在当前 `playheadBeat` 处插入/分割一段，默认继承上一段的 bpm/speed，再微调数值。
3. **tap-tempo 测 BPM**：播放时连续按一个键，按两次间隔估 BPM 并写回当前段（近似值，最后手动微调）。

> 由于 `BpmTimeline` 是 plain class，编辑器里没有 `SerializedObject` 便利，统一用 `Undo.RecordObject(targetPlayer)` 记录 + 手动失效重算；这是唯一需要额外注意的样板，但一次性封装即可。

---

## 6. 三条工作流的改造

### 6.1 Tilemap 创作

**原则：几何在 Tilemap 画，时机在时间轴标，两者解耦。**

- **画图**：继续用 Unity Tile Palette（已是最优，不另造轮子）。
- **图层登记**：⚠️ 原「`StageSceneController` 的 layer def + binding」路线**已废弃**——该组件已删除。
  现在每个平台就是一个物体，挂 `StageFlyAnimation`（飞入/飞出）或 `StageDisplayAnimation`（淡入/淡出）即可，
  不需要登记图层；`Ctrl+Shift+E`（`StagePlatformFactory`）可在鼠标处直接生成带碰撞体的 `Platform (N)` Tilemap。
- **时机绑定**：动画拍点直接在组件上填（或右键「按自身 X 坐标对齐拍点」），Chart Timeline 的动画 lane 会读取并可拖动改拍。

### 6.2 NodeMarker 放置

- **tap-to-place（实时打拍落节点）**：目前是「`J` 键在播放头落节点」（含吸附与重复拍拒绝），
  播放中按键**不会**自动落点；真正实时打拍落点仍待做。
- **波形对齐**：波形 lane 让节点直接对齐瞬态，减少盲听。
- **JSON 导入导出**：支持批量/AI/外部工具生成后再导入重建。
- ~~**节奏段模板库**：在现有 Rhythm Segment 上加预设 pattern 面板（拖拽常见跳跃/重力套路）。~~（节奏段功能已于 2026-12-02 删除）

### 6.3 听卡点

- **波形 lane**（峰值包络）作为最高优先级，直接看到鼓点/瞬态位置。
- **tap-tempo** 快速定 BPM，减少「猜数值→试→再调」。
- **onset 标记 / BPM 自动检测**：第二阶段，作为独立子项。
- **offset 校准向导**：播一段已知节奏让玩家跟按，自动算全局偏移。

---

## 7. 编辑器实现落点（对应现有文件）

| 能力 | 实际落点（`Assets/Editor`） | 状态 |
| --- | --- | --- |
| JSON 导入导出 | `ChartSerializer.cs`（`ChartDocument` ↔ 场景；菜单在 `Window/Rhythm` 与组件右键） | ✅ 已实现 |
| BPM lane | `ChartTimelineWindow.Bpm.cs`（lane 高度在 `ChartTimelineWindow.cs` 的 `ResolveLaneHeights`） | ✅ 已实现 |
| BPM tap-tempo | —（当前用 `B` 键插入 + 手改 bpm） | ❌ 未实现 |
| 波形 lane | `ChartTimelineWindow.Waveform.cs` | ✅ 已实现（需音频 Decompress On Load） |
| tap-to-place | `ChartTimelineWindow.Nodes.cs` 的 `CreateNodeAtPlayhead`（`J` 键，按播放头而非实时按键） | ⚠️ 部分实现 |
| Tilemap 登记工具 | —（`StageSceneController` 已删除；改为 `StagePlatformFactory.cs` 生成平台 + 物体式动画组件） | ✅ 路线变更 |
| 预设 pattern 面板 | —（节奏段功能已删除） | ❌ 作废 |

> 所有 lane 都遵循现有模式：在 `OnGUI` 里算 rect → `DrawXxxLane` → `HandleXxxInput` → `HandleTimelineWheel` 复用；新增 lane 不破坏既有代码。

---

## 8. 分阶段实施（按风险从低到高）

| 阶段 | 内容 | 难度 | 收益 | 状态（2026-12-04） |
|---|---|---|---|---|
| **M1** | tap-to-place（实时落节点） | ★ | 立刻改善「听卡点→落节点」 | ⚠️ 仅 `J` 键按播放头落点 |
| **M2** | BPM lane + tap-tempo + 播放头插 BPM | ★★★ | 解决变速关卡的可视编辑 | ✅ lane 与插段完成；tap-tempo 未做 |
| **M3** | 波形 lane（先只做峰值包络，不做检测） | ★★★ | 改善对拍精确度 | ✅ 完成 |
| **M4** | `ChartSerializer`（JSON 覆盖式导入导出，范围=节点+BPM+视效） | ★★★★ | 落地「可拓展存档」这个核心目标 | ✅ 完成（存量 JSON 待重导） |
| **M5** | Tilemap 登记工具 + 舞台动画快捷入口 | ★★ | 改善 Tilemap 创作 | ✅ 改走物体式 + `Ctrl+Shift+E` 生成平台 |
| **M6（可选）** | onset/BPM 检测、offset 校准、预设 pattern 面板 | ★★★★ | 打磨 | ❌ 未做（pattern 面板随节奏段作废） |

> 建议顺序 M1 → M2 → M4 → M3/M5 → M6：先把「存档真源（M4）」的**数据契约**定下来（本文件第 4 节），再依次补工作流，避免波形/打拍等工具与存档格式返工。

---

## 9. 兼容与迁移

- **存量场景**：首次「导出 JSON」即生成第一份真源，无需手工迁移；`NodeMarker` 上已有的 `action/gravity/auto/visible/strength` 已经是迁移后的新字段（`EnsureNodeDataMigrated`）。
- **版本演进**：`schemaVersion` 对应新的 `ChartDocumentVersion`，导入时按版本做一次性迁移，沿用 `NodeDataVersion` 的既有模式。
- **旧 CSV 导入**：保留为「只进 beat 的快捷入口」，未来逐步被 JSON 导入取代。

---

## 10. 风险与边界

- **真源单向（覆盖式）**：第一阶段 JSON↔场景只做「导入重建 / 导出快照」，不做实时双向同步；多端同时改需人工对齐。
- **舞台动画不入 JSON（第一阶段）**：飞入飞出/淡入淡出仍只存在于场景，需单独设计「舞台演出文档」后再纳入。
- **beat 唯一约束**：现阶段同拍禁多节点，`order` 字段已预留；放开多押（chord）是独立的玩法决策，不影响本存档方案。
- **音频可读性**：波形功能要求 clip 在编辑器内可读（Decompress On Load），需在工具里显式检查 `loadState`。

---

*本文档对应的现有核心文件：`Assets/Scripts/Charts/ChartPlayer.cs`、`Assets/Scripts/Charts/NodeData.cs`、`Assets/Scripts/Timing/BpmTimeline.cs`、`Assets/Scripts/Charts/StageVfxEvent.cs`、`Assets/Editor/ChartTimelineWindow.cs`（及全部 partial）。*
