# Chronotone 文档索引

> 本目录存放「人读的说明」：设计、运行时行为、制作流程、隐患台账。
> **不覆盖**场景文件内容、音频资源、美术资源（按项目规范，场景问题需由你在编辑器确认）。
>
> 基准：`b220acd`（2026-12-03），文档审计与补写日期 **2026-12-04**。

---

## 1. 文档地图

| 文档 | 定位 | 什么时候读 | 时效 |
| --- | --- | --- | --- |
| [`GAME_DESIGN.md`](../GAME_DESIGN.md) | 设计基线：玩法、`NodeData` 字段、场景架构、烘焙哲学 | 想理解「为什么这样设计」 | ⚠️ 部分章节曾落后于实现，已在本轮校订（见 `hazards-and-bugs.md` §E） |
| [`chart-authoring-design.md`](chart-authoring-design.md) | 制谱/存档设计：JSON 契约、BPM lane、工作流改造 | 改制谱工具、定存档格式 | ⚠️ 已实现项在本轮标注，契约字段已补 `tapMode` |
| [`implementation-summary.md`](implementation-summary.md) | 已实现功能汇总 + 横向对比优化建议（快照） | 想知道「现在有什么」 | 已按当前代码刷新 |
| [`runtime-systems.md`](runtime-systems.md) | **运行时系统手册**：每个脚本的职责、公开 API、调用顺序、不变量 | 改玩法/判定/轨道/表现 | 与代码同步（b220acd） |
| [`bake-and-dataflow.md`](bake-and-dataflow.md) | **烘焙与数据流**：三层数据、偏移模型、红线起点、检查点、JSON 往返、故障排查 | 烘焙报错、时间错位、导入导出 | 与代码同步（b220acd） |
| [`editor-tooling.md`](editor-tooling.md) | **Chart Timeline 与编辑器工具**：工具栏、lane、快捷键、菜单、Scene 视图叠加 | 制谱、迁移、调演出 | 与代码同步（b220acd） |
| [`settings-menu.md`](settings-menu.md) | **设置界面搭建说明**：生成步骤、控件命名契约、开关→HUD 映射、待实现项 | 做/改设置界面时 | 与代码同步 |
| [`hazards-and-bugs.md`](hazards-and-bugs.md) | **隐患与 Bug 台账**（H-xx 运行时/数据，D-xx 文档偏差） | 上线前排查、改动前避坑 | 持续维护 |

### 推荐阅读路线

- **第一次接手项目**：`GAME_DESIGN.md` §1–§5 → `runtime-systems.md` §1–§3 → `bake-and-dataflow.md` §2。
- **改判定 / 死亡回溯**：`runtime-systems.md` §4.4–§4.6 → `hazards-and-bugs.md` B 类。
- **改制谱工具 / 存档**：`editor-tooling.md` → `chart-authoring-design.md` §4 → `bake-and-dataflow.md` §6。
- **排查「烘焙报错 / 时间对不上」**：`bake-and-dataflow.md` §7 故障排查表 → `hazards-and-bugs.md` A 类。

---

## 2. 一页速览

- **玩法**：2D 横版节奏跳跃。角色沿一条预先烘焙的「完美轨道」前进，在拍点按任意键（键盘任意键 / 触摸）判定。
- **成功**（Perfect/Great）：继续跟轨；**Bad**：回轨但不算成功（连续 3 次 Bad 死亡）；**Miss**：立即死亡回溯。
- **一场景一关卡**：场景即关卡；`ChartPlayer` 是关卡元数据 + 烘焙引用；节点是场景里的 `NodeMarker`。
- **烘焙一次、运行只读**：`Bake Stage` 把节点与物理模拟结果写进 `<场景名> Baked.asset`；运行时只反序列化，未烘焙直接报错。
- **两层偏移**：`GameSettings.DeviceOffsetMilliseconds`（全局）+ `ChartPlayer.ChartOffsetMilliseconds`（单谱面），正值让谱面整体晚于音乐。
- **死亡回溯**：等待 → 沿运动历史倒放 → 回到最近 `Respawn` 检查点并 `Seek` 音频。

---

## 3. 代码目录 ↔ 文档对照

| 目录 | 内容 | 主要文档 |
| --- | --- | --- |
| `Assets/Scripts/Node` | 节点数据与场景节点 | `runtime-systems.md` §4.1 |
| `Assets/Scripts/Timing` | BPM / 时钟 / 位置时间线 | `runtime-systems.md` §4.2、`bake-and-dataflow.md` §3–§4 |
| `Assets/Scripts/Player` | 轨道模拟、玩家、行动模式、表现 | `runtime-systems.md` §4.3–§4.7 |
| `Assets/Scripts/Judgement` | 判定与判定反馈 | `runtime-systems.md` §4.5 |
| `Assets/Scripts/Charts` | 关卡元数据、烘焙资产、舞台动画、视效 | `runtime-systems.md` §4.8、`bake-and-dataflow.md` |
| `Assets/Scripts/HUD` | 游玩日志 HUD | `runtime-systems.md` §4.9 |
| `Assets/Scripts/Settings` | 全局设置 | `runtime-systems.md` §4.9 |
| `Assets/Scripts/Camera` | 遗留跟随相机 | `runtime-systems.md` §4.11 |
| `Assets/Scripts/Background` | 平铺背景（自动延申 + Offset 跟随移动） | `runtime-systems.md` §4.12 |
| `Assets/Editor` | Chart Timeline 与编辑器工具 | `editor-tooling.md` |

---

## 4. 本轮文档校订记录（2026-12-04）

本轮共修掉 **10 处文档与实现的偏差**（D-01–D-10）：`GAME_DESIGN.md` 的舞台动画/烘焙产物/设置字段/长按枚举、
`chart-authoring-design.md` 的偏移字段与 JSON 契约、`implementation-summary.md` 的缺失模块与过期结论，
以及全仓缺少的运行时/烘焙/编辑器/隐患四份文档。

逐条证据与处理方式见 [`hazards-and-bugs.md`](hazards-and-bugs.md) §E；**该表是唯一来源**，本文不重复维护。

---

## 5. 维护约定

1. **改代码就改文档**：新增/修改 `NodeAction`、`StageVfxEventKind`、判定规则、烘焙流程、JSON 字段时，必须同步
   `runtime-systems.md` 与 `bake-and-dataflow.md` 的对应表。
2. **隐患编号不复用**：`H-xx` 一旦分配就固定；修复后移到台账末尾「已修复」区并保留编号与修复提交号。
   `D-xx` 只记文档偏差，修完标「已修正」。
3. **严重度**：
   - **高**：会导致运行时报错、轨道错位、存档损坏或数据丢失。
   - **中**：特定操作下玩法/工具行为出错，可用操作绕开。
   - **低**：体验、性能或提示缺失，不影响正确性。
4. **不写场景事实**：本目录不承诺「某场景有几个平台/节点」这类会随编辑器操作变化的事实；
   这类数字只在 `implementation-summary.md` 的「检测快照」中出现，并带日期。
5. **文档语言**：中文；类名、字段名、菜单项保持代码原文，便于搜索。

---

## 6. 未纳入文档的内容

- `Assets/Scenes/**`：场景内容（组件挂载、坐标、层级）——按项目规范由你在编辑器核对。
- `Assets/Audio/**`：音频资源。
- `Assets/Artwork` / `Assets/Material` / `Assets/TileMap`：美术与渲染资源。
- `Packages/`、`ProjectSettings/`：Unity 工程配置（除 `GameSettings.asset` 这类玩法参数外）。

*返回索引：[README.md](README.md)*
