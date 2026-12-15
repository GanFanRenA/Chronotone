# 编辑器工具手册（Chart Timeline 与场景辅助）

> 覆盖 `Assets/Editor` 全部脚本（基准 `b220acd`）。
> 运行时行为见 [`runtime-systems.md`](runtime-systems.md)；烘焙/偏移见 [`bake-and-dataflow.md`](bake-and-dataflow.md)。

---

## 目录

- [1. 打开与基本结构](#1-打开与基本结构)
- [2. 工具栏](#2-工具栏)
- [3. 各 lane 与交互](#3-各-lane-与交互)
- [4. 快捷键](#4-快捷键)
- [5. 菜单](#5-菜单)
- [6. Scene 视图辅助](#6-scene-视图辅助)
- [7. 编辑器脚本清单](#7-编辑器脚本清单)
- [8. 注意事项](#8-注意事项)

---

## 1. 打开与基本结构

`Window/Rhythm/Chart Timeline`（`ChartTimelineWindow.Open()`）。

```text
┌ 工具栏（2 行，54px；有烘焙提示时多一行 22px）
│   └ 烘焙提示条：当前铺面烘焙过期 / 尚未烘焙 / 旧版产物
├ 标尺 Ruler（32px，蓝轴/红轴/BPM 箭头）
├ 波形 lane（可关；高度可拖）
├ 预览节点 lane（CSV 参考节拍）
├ 节点轨道 lane（NodeMarker）
├ 视效 lane（ScreenShake / CameraLock / CameraRotate / CameraZoom）
├ 动画 lane（Fade / Fly）
├ 横向滚动条
└ 详情面板（BPM 段 / 视效事件）
```

- 顶部 `ChartPlayer` 字段决定编辑目标；切换目标会停播、清空选择、失效缓存。
- lane 之间的分隔线可拖动改高度（`ChartTimelineWindow.Resize.cs`）。
- 窗口状态（吸附、px/beat、滚动、倍速、各开关）是 `[SerializeField]`，随窗口布局保存。

---

## 2. 工具栏

### 第一行

| 控件 | 说明 |
| --- | --- |
| `ChartPlayer` 对象字段 | 编辑目标；为空时只显示提示 |
| `吸附 N` + `+1/-1` | 吸附分母 N（1–32），步长 `1/N`；旧版保存的 0 会被迁移成 1（整拍），**不提供「关闭吸附」** |
| `▶ 播 / ■ 停` | 试听（空格同） |
| `↺ 重放` | 从红轴起点重播（R） |
| `导入CSV` | 读 CSV 作为**预览参考节拍**（不写谱面）；每行 `beat,0/1`（1=黄，0=蓝） |
| `红:x 黄:y [蓝:z]` | 当前红轴/播放头/蓝轴位置 |
| `NN px/beat` | 当前缩放 |

### 第二行

| 控件 | 说明 |
| --- | --- |
| `铺面偏移` | 直接改 `ChartPlayer.ChartOffsetMilliseconds`（毫秒，进 JSON） |
| `倍速` | 只影响试听（1 / 0.75 / 0.5 / 0.25 / 0.125），不改游戏速度；已在播放时会从当前拍重排 |
| `启用预览` | 单选节点时显示物理预测线：绿=最早、洋红=最晚、青/橙=节点拍点；多选暂停计算 |
| `轨道线` | Scene 视图常显完美轨道曲线（仅编辑模式） |
| `镜头取景` | 在 Scene 视图画当前播放头时刻的镜头取景框（含锁定位置/旋转角度，跟随位置按完美轨道推算，不含阻尼）；两个锁定之间空档不超过 `StageVfxDriver` 的接近阈值时，按同一算法显示直接平滑过渡（与运行时一致） |
| `波形` | 显示/隐藏波形 lane |
| `单音` | 单音模式（K）：点标尺或节点以「±半格」试听，红轴=前 1/2 格、蓝轴=后 1/2 格并自动播放 |
| `节点判定音` | 播放经过节点时响提示音（与预览栏的「判定声」独立） |

### 烘焙提示条（第三行，按需出现）

打开窗口后每 0.5 秒比对一次 `BakedStageData` 的签名（节点 / BPM / 物理参数），只在需要时显示：

| 文案 | 含义 | 处理 |
| --- | --- | --- |
| `▲ 当前铺面烘焙过期：节点已修改、BPM 已修改…` | 产物与当前谱面不一致，运行时仍用旧产物 | 点 Inspector 的 `Bake Stage` 重新烘焙 |
| `▲ 当前铺面尚未烘焙` | `bakedData` 为空或产物不可用 | 烘焙；或勾选免烘焙试玩 |
| `▲ 烘焙产物为旧版（无签名）` | 旧版 `Baked.asset`，无法校验 | 重新烘焙一次即可启用校验 |

> 这是**唯一**的过期提示入口（不进 Console、不在 `Awake` 报错）；Play 模式下不显示。
> `Bake` 完成会立即刷新；平时 0.5 秒节流一次，编辑节点/BPM 时最多半秒内反映。

---

## 3. 各 lane 与交互

### 3.1 标尺（Ruler）

- **左键**：设置**红轴**（播放起点），并移动播放头；正在播放时会从新位置重播。
- **右键**：设置**蓝轴**（循环终点）并开启循环。
- **BPM 箭头**：标尺顶部每段 BPM 一个箭头；左键拖动改该段 `beat`，右键出菜单（插入/删除）。

### 3.2 节点轨道

- 左键点节点：单选并进入可拖动（拖动改 `beat`，受吸附约束；`Ctrl` 临时关闭吸附）。
- `Ctrl+左键`：加选/减选；`Shift+左键`：从锚点范围选择。
- 空白处左键拖动：框选（`Shift` 追加到原选择）。
- 拖动时若目标 beat 已被占用 → 拒绝并提示；整组拖动时任一节点冲突则整体不动。
- `Delete` 删除；`Ctrl+C/V` 复制粘贴；`[` `]` 调整 `order`；`A` 把选中节点 Y 对齐到完美路径。
- `J` 在播放头创建节点（继承前一个节点的动作/重力/自动/显隐/点击方式/力度）。
- 节点切到 `Linear`（直线运动）动作时，`strength`（目标 Y）默认设为节点自身的 `transform.position.y`，而不是 0。
- 选择与 Hierarchy 双向同步。

### 3.3 视效 lane

- 每个事件一条（按时间分列，`Shift+滚轮` 上下滚动内容）。
- 左键点条身/起点：选中并拖动改 `beat`（多选时整组移动）；抓末端圆点：改 `durationBeats`。
- `Ctrl+左键`：多选；空白拖动：框选；`Shift` 追加。
- 右键：上下文菜单（删除选中 / 删除该事件 / 在该拍添加屏幕震动、镜头锁定、镜头旋转、镜头缩放）。
- 详情面板编辑当前类型的字段（强度/频率、锁定坐标与进出拍数、旋转角度/方向/时长拍数、缩放尺寸）；镜头事件的时长字段统一用 **拍** 为单位。
- 新增镜头锁定事件时，默认坐标 = 该拍上相机的跟随取景中心（标准路径）；也可以在 Scene 视图里把锁定框中心手柄拖到某个节点上吸附（见 §6）。
- 镜头锁定的时长条只表示「实际锁定（保持）」时长；缓入（进入）画成条身左侧的浅色延伸段、缓出（离开）画成右侧浅色延伸段，均不占 `durationBeats`。详情面板里字段名为「保持拍」。
- `S` 在播放头添加视效事件；`Ctrl+C/V` 复制粘贴（`clipboardHoldsVfx` 决定粘贴到视效还是节点）。

### 3.4 动画 lane

- 显示场景里 `StageFlyAnimation` / `StageDisplayAnimation` 暴露的事件（`IStageAnimationEventSource`）。
- 单击命中：选中（已选中则保留多选）并进入拖动（改拍点）；**双击**：在 Hierarchy 选中该物体的 owner。
- `Ctrl+左键` 多选；空白拖动框选。
- 事件区间（淡入→淡出 / 飞入→飞出）显示为色带，带 tooltip。

### 3.5 预览节点 lane

页头：`导入CSV` / `覆盖铺面` / `清空` / `延迟拍子`（按拍偏移，加到每个预览拍点上）/ `判定声`。

- `覆盖铺面`：把预览节拍写成最基础的 `NodeMarker`（`action=None`、无重力、非 auto）。
  **仅当原谱面没有任何节点时可用**，否则弹窗拒绝。

### 3.6 波形 lane

- 峰值包络，按 `clip` 缓存纹理；`clip.loadType != DecompressOnLoad` 或 `GetData` 失败时不显示（仅内部标记，不在 UI 提示）。
- 波形会叠加 `铺面偏移`（改偏移会失效重算）。

### 3.7 详情面板

- 选中 BPM 段 → BPM 详情（`bpm` / `speed`）；否则显示视效详情。
- 详情面板里的数值字段是 **Delayed**：按 Enter 或点击面板以外的区域才提交；提交后自动关闭面板（取消选中该段/事件），不再常驻占位。
- BPM 改动会 `RebuildDistanceCache()` + `MarkDirty()` + 重排后续节点 X。

### 3.8 滚轮 / 平移

| 操作 | 行为 |
| --- | --- |
| 滚轮 | 横向滚动时间轴 |
| `Ctrl+滚轮` | 以鼠标为锚点缩放（4–400 px/beat） |
| `Shift+滚轮` | 视效/动画 lane 内上下滚动内容 |
| 中键拖动 | 平移时间轴 |
| 拖到左右边缘 | 边缘自动滚动（`EdgeScrollSpeed = 600`） |

---

## 4. 快捷键

> 仅在窗口聚焦、且没有在编辑文本字段时生效。

| 键 | 行为 |
| --- | --- |
| `Space` | 播放/停止 |
| `R` | 从红轴重放 |
| `F` | 回到红轴起点（`ReturnToPlayStart`） |
| `J` | 在播放头新建节点 |
| `K` | 切换单音模式 |
| `B` | 在播放头插入 BPM 段 |
| `S` | 在播放头添加视效事件 |
| `A` | 把选中节点 Y 对齐到完美路径 |
| `[` / `]` | 选中节点 `order` -1 / +1 |
| `Delete` | 删除（优先 BPM 段 → 视效 → 节点） |
| `Backspace` | 关闭循环 |
| `Esc` | 清空所有选择 |
| `Ctrl+A` | 全选节点 |
| `Ctrl+C` / `Ctrl+V` | 复制/粘贴（视效优先，见 `clipboardHoldsVfx`） |
| `Ctrl+Z` | Unity 全局撤销（节点/视效/动画/BPM 都进 Undo） |

---

## 5. 菜单

| 菜单路径 | 说明 |
| --- | --- |
| `Window/Rhythm/Chart Timeline` | 打开窗口 |
| `Window/Rhythm/导出选中 ChartPlayer JSON…` | 导出到任意路径 |
| `Window/Rhythm/导入 Chart JSON 到选中 ChartPlayer…` | 覆盖式导入 |
| `Window/Rhythm/迁移：Chart 解包为场景对象` | 一次性迁移：把 `Chart.prefab` 实例解包、迁移内联烘焙数据、最后删除预制体 |
| `CONTEXT/ChartPlayer/导出 Chart JSON…` | 组件右键 |
| `CONTEXT/ChartPlayer/导入 Chart JSON…` | 组件右键 |
| `CONTEXT/ChartPlayer/导出到 Assets/Charts/ 目录` | 固定目录导出（该目录当前不存在，见 H-11） |

---

## 6. Scene 视图辅助

| 工具 | 触发 | 作用 |
| --- | --- | --- |
| 轨道线 | 工具栏 `轨道线` | 常显完美轨道（编辑器端模拟，基于当前场景状态，不是 `bakedData`） |
| 物理预测 | 工具栏 `启用预览` + 单选节点 | 绿色最早/洋红最晚的落点预测 |
| 镜头取景 | 工具栏 `镜头取景` | 当前播放头的镜头框（锁定/旋转/跟随推算，含两个锁定之间的直接过渡） |
| 锁定手柄 | `镜头取景` + 播放头处于镜头锁定期间 | 拖动锁定框中心直接改 `positionX/Y`；拖到某节点附近自动吸附到该节点位置（等价于把 Node 拖到锁定框中心） |
| 舞台动画叠加 | 选中带 `StageFlyAnimation` / `StageDisplayAnimation` 的物体 | 飞入/飞出轨迹虚线 + 拍点标签；淡入淡出标签 |
| 飞行手柄 | 同上 | Scene 视图里拖动圆点改飞入/飞出距离与角度（进 Undo） |
| 平台中心 | 选中平台 | 画平台中心十字 |
| 新建平台 | `Ctrl+Shift+E`（Scene 视图内） | 在鼠标处生成 `Platform (N)` Tilemap（Layer 6、吸附格点、自动选中并打开 Tile Palette、切画笔） |

---

## 7. 编辑器脚本清单

| 文件 | 职责 |
| --- | --- |
| `ChartTimelineWindow.cs` | 窗口骨架：序列化状态、工具栏/lane 布局、事件订阅、`OnGUI` 总调度 |
| `ChartTimelineWindow.Drawing.cs` | 通用绘制：工具栏、标尺、分隔线、播放头、滚动条、框选框 |
| `ChartTimelineWindow.Nodes.cs` | 节点选择/框选/拖动/创建/删除/复制粘贴/order/对齐完美路径 |
| `ChartTimelineWindow.Input.cs` | 键盘快捷键、轨道鼠标输入、滚轮、边缘滚动、拖动 |
| `ChartTimelineWindow.Bpm.cs` | BPM lane：箭头命中、拖动改 beat、右键菜单、详情面板、插入/删除段 |
| `ChartTimelineWindow.Waveform.cs` | 波形 lane：峰值包络、纹理缓存、不可读处理 |
| `ChartTimelineWindow.Preview.cs` | 物理预测（`BuildEditorPerfectRoute` + 缓存）、Y 对齐 |
| `ChartTimelineWindow.PreviewBeats.cs` | 预览节拍 lane（CSV 参考拍） |
| `ChartTimelineWindow.PreviewOverwrite.cs` | 预览 → 铺面覆盖（仅空谱面） |
| `ChartTimelineWindow.Vfx.cs` | 视效 lane：绘制、命中、多选、拖动、复制粘贴、上下文菜单、详情 |
| `ChartTimelineWindow.AnimationEvents.cs` | 动画 lane：收集/着色/拖动/多选/双击定位 |
| `ChartTimelineWindow.CameraFraming.cs` | 镜头取景叠加（Scene 视图） |
| `ChartTimelineWindow.Playback.cs` | 试听：音频 `PlayScheduled`、倍速、循环、判定音对象池 |
| `ChartTimelineWindow.Resize.cs` | lane 高度拖拽 |
| `ChartTimelineWindow.Import.cs` | CSV 导入入口 |
| `ChartSerializer.cs` | `ChartDocument` ↔ 场景（导出/导入，见 `bake-and-dataflow.md` §6） |
| `ChartPlayerEditor.cs`（位于 `Assets/Scripts/Charts`） | `ChartPlayer` Inspector：烘焙状态、Bake 按钮、迁移旧数据、免烘焙试玩 |
| `PlayerEditor.cs` | `Player` Inspector：显示共享 `GameSettings` + 「Edit Game Settings」 |
| `ChartUnpackMigration.cs` | 一次性：解包 Chart 预制体 + 迁移内联烘焙数据 + 删预制体（硬编码两个场景） |
| `StagePlatformFactory.cs` | `Ctrl+Shift+E` 生成平台 Tilemap |
| `StageAnimationSceneOverlay.cs` | 舞台动画 Scene 叠加（轨迹/标签） |
| `StageFlyGizmo.cs` | 飞入/飞出偏移手柄 |
| `StagePlatformCenterGizmo.cs` | 平台中心十字 |
| `CinemachineSaveDuringPlayConfig.cs` | 关闭 Cinemachine 的 Save During Play（避免退出 Play 弹保存框） |

---

## 8. 注意事项

1. **预览不等于烘焙**：`启用预览` / `轨道线` 用的是编辑器端临时模拟（当前场景状态），
   与 `bakedData` 是两套数据；预览好看不代表运行时一致，仍须 `Bake Stage`。
2. **改偏移不用重烘焙**：工具栏里改 `铺面偏移` 会让判定与轨道一起随 `SongTime` 平移，
   只影响「谱面相对音乐」的延迟（H-01 已修复，不再报锚点错误）。
3. **节点拖动的重复拍保护**：整组拖动时只要有一个目标拍被占，整组都不动——这是有意设计，避免同拍多押。
4. **BPM 段首段不可删**：右键首段只显示禁用的「首段（beat 0）不能删除」。
5. **波形不可读不提示**：需要音频导入设置 `Decompress On Load`，否则静默无波形（H-18）。
6. **`ChartUnpackMigration` 是一次性工具**：跑完会删除 `Assets/Prefabs/Scene/Chart.prefab`，
   且只处理硬编码的两个场景；不要在新关卡上随手执行（H-17）。
7. **Scene 视图工具都在编辑模式生效**：`Ctrl+Shift+E`、Gizmo、叠加层在 Play 模式下不响应。

---

*相关文档：[`bake-and-dataflow.md`](bake-and-dataflow.md)、[`chart-authoring-design.md`](chart-authoring-design.md)、[`hazards-and-bugs.md`](hazards-and-bugs.md)。*
