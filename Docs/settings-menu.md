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

---

## 6. 退出游戏与设置持久化（导出检查）

### 6.1 退出按钮

- Home 场景已有 `Exit` 按钮；点击逻辑由 `Assets/Scripts/HUD/HomeQuitController.cs` 处理。
- **接入（只需一次）**：打开 `Home` 场景 → 顶部菜单 **Tools → Chronotone → Setup Home Quit**。
  工具会把 `HomeQuitController` 挂到含 `Exit` 按钮的 Canvas 根节点，并把 `Exit` 的 `Button` 赋给 `quitButton`；之后保存场景即可。
- 点击行为：`Quit()` 先调用 `GameSettingsStore.Save(GameSettingsSO.LoadDefault())` 全量写一次 `PlayerPrefs`（内部会 `PlayerPrefs.Save()`），
  再在构建中调用 `Application.Quit()`；Editor 的 Play Mode 下默认改为停止播放（`EditorApplication.isPlaying = false`，
  由 `stopPlayModeInEditor` 控制，仅编辑器编译）。
- `quitButton` 留空时会在本组件所在物体及子物体中按名字 `Exit` 兜底查找；找不到只打印警告。
- 重复调用由内部 `quitting` 标记忽略。

### 6.2 GameSettings 保存机制（导出后仍生效）

- **默认值**：`Assets/Resources/GameSettings.asset` 位于 `Resources` 下，导出时会被打进构建；
  `GameSettingsSO.LoadDefault()` 通过 `Resources.Load` 读取并静态缓存（找不到时才退回内存默认值并警告）。
- **玩家偏好**：`GameSettingsStore` 用 `PlayerPrefs`（前缀 `Chronotone.Settings.`）持久化 12 个键：
  `TargetFps` / `ResolutionWidth` / `ResolutionHeight` / `DisplayMode` /
  `AutoPlay` / `Console` / `TimeDeath` / `Combo` / `Vignette` / `ComboLevelUpEffect` / `RhythmMode` / `Ruler`。
- **保存时机**：设置面板每次控件变化后立即调用 `GameSettingsStore.Save`（全量写 12 个键，最后 `PlayerPrefs.Save()`）；
  点击 Home 的 `Exit` 时 `HomeQuitController.Quit()` 会再全量保存一次。
- **启动恢复**：`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` 在场景加载前执行
  `LoadDefault` → `ApplyPreferences`（只覆盖 PlayerPrefs 中存在的键）→ `ApplyVideo`，构建启动与编辑器进 Play Mode 都走这条路径。
- **视频**：FPS 在编辑器与构建中都应用；分辨率 / 全屏切换只在 `!UNITY_EDITOR` 的构建中经
  `Screen.SetResolution` / `Screen.fullScreenMode` 应用。
- **不会持久化**：`GameSettings` 中不属于上述 12 键的字段（判定窗、物理、偏移、Sisyphus、标尺颜色、节奏前瞻拍数等）
  始终取 `.asset` 的设计期默认值；Sound / Latency 仍是占位项，不写 PlayerPrefs。
- 因此导出后：玩家偏好与 `.asset` 无关地存在 PlayerPrefs 中；改 `.asset` 只影响「从未保存过该键」的玩家，
  想重置某偏好需要清掉对应键或重置 PlayerPrefs。
- 平台注：WebGL 等平台的 `Application.Quit()` 不会关闭浏览器标签页（平台限制）；Windows Standalone 等构建按 Unity 语义退出。
