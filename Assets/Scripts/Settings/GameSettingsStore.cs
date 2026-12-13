using UnityEngine;

/// <summary>
/// 运行时设置的持久化与应用层。
///
/// <see cref="GameSettingsSO"/> 是唯一的数据来源（.asset 存设计期默认值）；本类负责把
/// 「玩家可调的偏好」在 PlayerPrefs 与 <see cref="GameSettingsSO"/> 之间同步，并把视频 /
/// 音频设置真正作用到引擎（<see cref="ApplyVideo"/> / <see cref="ApplyAudio"/>）。
///
/// 进入 Play Mode（或发布版启动）时，<see cref="OnRuntimeInitialize"/> 会把已保存的偏好
/// 覆盖到 <see cref="GameSettingsSO.LoadDefault"/> 上，再应用到引擎，保证跨会话生效。
/// </summary>
public static class GameSettingsStore
{
    private const string Prefix = "Chronotone.Settings.";

    private const string TargetFpsKey = Prefix + "TargetFps";
    private const string ResolutionWidthKey = Prefix + "ResolutionWidth";
    private const string ResolutionHeightKey = Prefix + "ResolutionHeight";
    private const string DisplayModeKey = Prefix + "DisplayMode";
    private const string MasterVolumeKey = Prefix + "MasterVolume";
    private const string MusicVolumeKey = Prefix + "MusicVolume";
    private const string SfxVolumeKey = Prefix + "SfxVolume";
    private const string AutoPlayKey = Prefix + "AutoPlay";
    private const string ConsoleKey = Prefix + "Console";
    private const string TimeDeathKey = Prefix + "TimeDeath";
    private const string ComboKey = Prefix + "Combo";
    private const string VignetteKey = Prefix + "Vignette";
    private const string ComboLevelUpEffectKey = Prefix + "ComboLevelUpEffect";
    private const string RhythmModeKey = Prefix + "RhythmMode";
    private const string RulerKey = Prefix + "Ruler";

    /// <summary>
    /// 把 PlayerPrefs 里已保存的偏好覆盖到 settings 上（覆盖 .asset 默认值）。
    /// 没有保存过的键保持 settings 现有值不变。
    /// </summary>
    public static void ApplyPreferences(GameSettingsSO settings)
    {
        if (settings == null)
            return;

        if (PlayerPrefs.HasKey(TargetFpsKey))
            settings.TargetFrameRate = PlayerPrefs.GetInt(TargetFpsKey);
        if (PlayerPrefs.HasKey(ResolutionWidthKey))
            settings.ResolutionWidth = PlayerPrefs.GetInt(ResolutionWidthKey);
        if (PlayerPrefs.HasKey(ResolutionHeightKey))
            settings.ResolutionHeight = PlayerPrefs.GetInt(ResolutionHeightKey);
        if (PlayerPrefs.HasKey(DisplayModeKey))
            settings.DisplayMode = (FullScreenMode)PlayerPrefs.GetInt(DisplayModeKey);
        if (PlayerPrefs.HasKey(MasterVolumeKey))
            settings.MasterVolume = PlayerPrefs.GetFloat(MasterVolumeKey);
        if (PlayerPrefs.HasKey(MusicVolumeKey))
            settings.MusicVolume = PlayerPrefs.GetFloat(MusicVolumeKey);
        if (PlayerPrefs.HasKey(SfxVolumeKey))
            settings.SfxVolume = PlayerPrefs.GetFloat(SfxVolumeKey);

        if (PlayerPrefs.HasKey(AutoPlayKey))
            settings.AutoModeEnabled = PlayerPrefs.GetInt(AutoPlayKey) != 0;
        if (PlayerPrefs.HasKey(ConsoleKey))
            settings.ShowConsole = PlayerPrefs.GetInt(ConsoleKey) != 0;
        if (PlayerPrefs.HasKey(TimeDeathKey))
            settings.ShowTimeDeath = PlayerPrefs.GetInt(TimeDeathKey) != 0;
        if (PlayerPrefs.HasKey(ComboKey))
            settings.ShowCombo = PlayerPrefs.GetInt(ComboKey) != 0;
        if (PlayerPrefs.HasKey(VignetteKey))
            settings.ShowVignette = PlayerPrefs.GetInt(VignetteKey) != 0;
        if (PlayerPrefs.HasKey(ComboLevelUpEffectKey))
            settings.ShowComboLevelUpEffect = PlayerPrefs.GetInt(ComboLevelUpEffectKey) != 0;
        if (PlayerPrefs.HasKey(RhythmModeKey))
            settings.RhythmModeEnabled = PlayerPrefs.GetInt(RhythmModeKey) != 0;
        if (PlayerPrefs.HasKey(RulerKey))
            settings.RulerMode = PlayerPrefs.GetInt(RulerKey) != 0;
    }

    /// <summary>把 settings 的当前值写入 PlayerPrefs（供下次启动恢复）。</summary>
    public static void Save(GameSettingsSO settings)
    {
        if (settings == null)
            return;

        PlayerPrefs.SetInt(TargetFpsKey, settings.TargetFrameRate);
        PlayerPrefs.SetInt(ResolutionWidthKey, settings.ResolutionWidth);
        PlayerPrefs.SetInt(ResolutionHeightKey, settings.ResolutionHeight);
        PlayerPrefs.SetInt(DisplayModeKey, (int)settings.DisplayMode);
        PlayerPrefs.SetFloat(MasterVolumeKey, settings.MasterVolume);
        PlayerPrefs.SetFloat(MusicVolumeKey, settings.MusicVolume);
        PlayerPrefs.SetFloat(SfxVolumeKey, settings.SfxVolume);

        PlayerPrefs.SetInt(AutoPlayKey, settings.AutoModeEnabled ? 1 : 0);
        PlayerPrefs.SetInt(ConsoleKey, settings.ShowConsole ? 1 : 0);
        PlayerPrefs.SetInt(TimeDeathKey, settings.ShowTimeDeath ? 1 : 0);
        PlayerPrefs.SetInt(ComboKey, settings.ShowCombo ? 1 : 0);
        PlayerPrefs.SetInt(VignetteKey, settings.ShowVignette ? 1 : 0);
        PlayerPrefs.SetInt(ComboLevelUpEffectKey, settings.ShowComboLevelUpEffect ? 1 : 0);
        PlayerPrefs.SetInt(RhythmModeKey, settings.RhythmModeEnabled ? 1 : 0);
        PlayerPrefs.SetInt(RulerKey, settings.RulerMode ? 1 : 0);

        PlayerPrefs.Save();
    }

    /// <summary>
    /// 把视频设置作用到引擎：目标帧率、窗口分辨率、显示模式。
    /// 分辨率与全屏切换只对发布版生效（编辑器里改分辨率/全屏可能干扰 Game 视图）。
    /// </summary>
    public static void ApplyVideo(GameSettingsSO settings)
    {
        if (settings == null)
            return;

        int fps = settings.TargetFrameRate;
        if (fps > 0)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = fps;
        }
        else
        {
            // 0 = 不限帧：关闭垂直同步并交给引擎尽可能快地渲染。
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 0;
        }

#if !UNITY_EDITOR
        int width = settings.ResolutionWidth;
        int height = settings.ResolutionHeight;
        if (width > 0 && height > 0)
        {
            Screen.SetResolution(width, height, settings.DisplayMode);
        }
        else
        {
            Screen.fullScreenMode = settings.DisplayMode;
        }
#endif
    }

    /// <summary>把音频设置作用到 AudioMixer（mixer 未配置时静默跳过）。</summary>
    public static void ApplyAudio(GameSettingsSO settings)
    {
        if (settings == null)
            return;

        GameAudio.TryLoadFromResources();
        GameAudio.ApplyVolumes(
            settings.MasterVolume,
            settings.MusicVolume,
            settings.SfxVolume);
    }

    /// <summary>启动时恢复偏好并应用视频 / 音频（在任何场景加载前执行）。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void OnRuntimeInitialize()
    {
        GameSettingsSO settings = GameSettingsSO.LoadDefault();
        ApplyPreferences(settings);
        ApplyAudio(settings);
        ApplyVideo(settings);
    }
}
