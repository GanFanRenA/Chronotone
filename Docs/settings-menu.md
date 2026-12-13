# 设置界面（Settings Menu）搭建说明

> 状态：代码与资源已就绪。设置面板由编辑器工具一次性生成到 Home 场景里，
> 本文件记录「生成步骤 / 控件命名契约 / AudioMixer 约定 / 与各系统的关系」。

---

## 1. 一句话概括

- 点 Home 菜单的 `Setting` 按钮 → 打开一个全屏**覆盖面板**（不切场景）。
- 面板四页签：`Visual`（画面：FPS / 分辨率 / 显示模式）、`Sound`（声音：Master / Music / SFX）、
  `Feature`（功能开关 8 项）、`Latency`（延迟，暂未做，占位「Coming soon」）。
- 改动即时写入 `GameSettingsSO` → 经 `GameSettingsStore` 持久化到 `PlayerPrefs` 并应用。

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
| Sound | `MasterSlider`+`MasterValue` / `MusicSlider`+`MusicValue` / `SfxSlider`+`SfxValue` | Slider + TextMeshProUGUI |
| Feature | `ToggleAutoPlay` / `ToggleConsole` / `ToggleTimeDeath` / `ToggleCombo` / `ToggleVignette` / `ToggleComboLevelUpEffect` / `ToggleRhythmMode` / `ToggleRuler` | Toggle |

---

## 4. AudioMixer 约定

- mixer 资产：`Assets/Resources/MainMixer.mixer`（已随仓库提交，含三组 + 三个暴露参数）。
- 分组：`Master`（父）→ `Music`、`SFX`（两个子）。
- 暴露参数：`MasterVolume`、`MusicVolume`、`SfxVolume`（单位 dB）。
- 运行时：`GameAudio.TryLoadFromResources()` 自动加载；`Player` 把音乐源路由到 `Music`、判定音效专用源路由到 `SFX`，
  `ClockTickOnHover`（Home 悬停音效）路由到 `SFX`；三路音量由 mixer 参数控制。

**万一 mixer 没导入成功，手动重建（约 1 分钟）：**

1. `Assets/Resources` 右键 → Create → Audio Mixer，命名 `MainMixer`。
2. 打开 mixer 窗口，给 `Master` 加两个子组 `Music`、`SFX`。
3. 右键每组音量 → Expose，命名为 `MasterVolume` / `MusicVolume` / `SfxVolume`（顺序无所谓，名字必须一致）。
4. 删除旧 `.mixer` 与 `.meta`，保留新的（.meta 会自动生成）。

---

## 5. 功能开关 → HUD 映射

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

## 6. 延迟设置（Latency）

占位页签，尚未实现。后续做「延迟设置」时，复用 `GameSettingsSO.DeviceOffsetMilliseconds`
（已在 `GameSettingsStore` 的框架内，补一个滑块 / 步进控件 + 持久化键即可）。
