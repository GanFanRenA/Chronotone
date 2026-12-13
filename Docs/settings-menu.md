# 设置界面（Settings Menu）搭建说明

> 状态：代码与资源已就绪。设置面板由编辑器工具一次性生成到 Home 场景里，
> 本文件记录「生成步骤 / 控件命名契约 / 与各系统的关系」。
> **声音（Sound）与延迟（Latency）暂未实现**，对应页签为「Coming soon」占位。

---

## 1. 一句话概括

- 点 Home 菜单的 `Setting` 按钮 → 打开一个全屏**覆盖面板**（不切场景）。
- 面板四页签：`Visual`（画面：FPS / 分辨率 / 显示模式）、`Sound`（声音，占位）、
  `Feature`（功能开关 8 项）、`Latency`（延迟，占位）。
- 改动即时写入 `GameSettingsSO` → 经 `GameSettingsStore` 持久化到 `PlayerPrefs`，视频即时应用。

---

## 2. 生成步骤（只需做一次）

1. 打开 `Home` 场景（`Assets/Scenes/Home.unity`）。
2. 顶部菜单执行 **Tools → Chronotone → Build Settings Panel**。
3. 场景 `Canvas` 下会生成一个 `SettingsPanel`（初始隐藏），并把 `SettingsPanelController` 挂到 `Canvas`。
4. （可选）在编辑器里拖动、配色、换字体做视觉微调——生成的是真实场景物体，随便改。

> 若重复执行会提示「已存在 SettingsPanel」，先删掉旧面板再重新生成。
> 生成后如果 `Setting` 按钮改了名字 / 不存在，手动把 `SettingsPanelController.openButton` 指到它即可。

---

## 3. UI 命名契约

`SettingsPanelController` 运行时按名字解析，名字必须一致（大小写敏感）：

| 层级 | 名字 | 类型 |
| --- | --- | --- |
| 面板根 | `SettingsPanel` | GameObject（全屏覆盖，初始 inactive） |
| 关闭按钮 | `Back` | Button |
| 页签 | `TabVisual` / `TabSound` / `TabFeature` / `TabLatency` | Button |
| 页面 | `VisualPage` / `SoundPage` / `FeaturePage` / `LatencyPage` | GameObject |
| Visual | `FpsDropdown` / `ResolutionDropdown` / `DisplayModeDropdown` | TMP_Dropdown |
| Feature | `ToggleAutoPlay` / `ToggleConsole` / `ToggleTimeDeath` / `ToggleCombo` / `ToggleVignette` / `ToggleComboLevelUpEffect` / `ToggleRhythmMode` / `ToggleRuler` | Toggle |

---

## 4. 功能开关 → HUD 映射

| 开关（英文标签） | 设置字段 | 门控对象 |
| --- | --- | --- |
| AutoPlay | `AutoModeEnabled` | `BasicJudgement` / `Player`（已有） |
| Console | `ShowConsole` | `GameplayConsole` |
| Time & Death | `ShowTimeDeath` | `GameplayStatPanel` |
| Combo | `ShowCombo` | `GameplayComboDisplay` |
| Vignette | `ShowVignette` | `JudgementVignette` |
| Combo Level Up Effect | `ShowComboLevelUpEffect` | `ComboEdgeParticles` |
| Rhythm Mode | `RhythmModeEnabled` | `RhythmModeOverlay`（已有） |
| Ruler | `RulerMode` | `NodeRulerVisuals`（已有） |

> 各 HUD 组件在自身 `Start` 里读设置，未开启时 `enabled = false` 直接返回（与 `RhythmModeOverlay` 现有做法一致）。
> 因此开关在「进入谱面场景时」生效，运行中不会热切换。

---

## 5. 待实现

- **Sound（声音）**：Master / Music / SFX 三个音量（后续做时接入 AudioMixer 或直接 `AudioSource.volume`）。
- **Latency（延迟）**：复用 `GameSettingsSO.DeviceOffsetMilliseconds`
  （已在 `GameSettingsStore` 框架内，补一个滑块 / 步进控件 + 持久化键即可）。
