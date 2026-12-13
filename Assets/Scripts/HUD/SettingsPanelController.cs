using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Home 场景里的设置面板控制器（覆盖面板，不切场景）。
///
/// UI 由 <c>Assets/Editor/SettingsMenuBuilder.cs</c> 的菜单命令在编辑器里一次性生成，
/// 并直接把各控件引用赋给本组件的字段；本组件也保留了按名字解析的兜底（<see cref="ResolveMissingReferences"/>），
/// 便于后续手工改动。
///
/// 结构：
///   Canvas
///   └─ SettingsPanel（全屏覆盖面板，初始 inactive）
///      ├─ Back（关闭按钮）
///      ├─ TabBar / TabVisual · TabSound · TabFeature · TabLatency
///      ├─ VisualPage / SoundPage / FeaturePage / LatencyPage
///      └─ ...
///
/// 每次控件变化 → 写回 <see cref="GameSettingsSO"/> → <see cref="GameSettingsStore.Save"/> 持久化，
/// 视频 / 音频立即应用（<see cref="GameSettingsStore.ApplyVideo"/> / <see cref="GameSettingsStore.ApplyAudio"/>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsPanelController : MonoBehaviour
{
    [Header("Root / Buttons")]
    [SerializeField] private GameObject panelRoot;
    [SerializeField] private Button openButton;
    [SerializeField] private Button closeButton;

    [Header("Tabs")]
    [SerializeField] private Button[] tabButtons;
    [SerializeField] private GameObject[] tabPages;
    [SerializeField] private Color selectedTabColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color normalTabColor = Color.white;

    [Header("Visual Page")]
    [SerializeField] private TMP_Dropdown fpsDropdown;
    [SerializeField] private TMP_Dropdown resolutionDropdown;
    [SerializeField] private TMP_Dropdown displayModeDropdown;

    [Header("Sound Page")]
    [SerializeField] private Slider masterSlider;
    [SerializeField] private Slider musicSlider;
    [SerializeField] private Slider sfxSlider;
    [SerializeField] private TextMeshProUGUI masterValue;
    [SerializeField] private TextMeshProUGUI musicValue;
    [SerializeField] private TextMeshProUGUI sfxValue;

    [Header("Feature Page")]
    [SerializeField] private Toggle autoPlayToggle;
    [SerializeField] private Toggle consoleToggle;
    [SerializeField] private Toggle timeDeathToggle;
    [SerializeField] private Toggle comboToggle;
    [SerializeField] private Toggle vignetteToggle;
    [SerializeField] private Toggle comboLevelUpToggle;
    [SerializeField] private Toggle rhythmModeToggle;
    [SerializeField] private Toggle rulerToggle;

    private static readonly int[] FpsValues = { 30, 60, 120, 144, 240, 0 };
    private static readonly string[] FpsLabels =
        { "30", "60", "120", "144", "240", "Unlimited" };

    private static readonly FullScreenMode[] DisplayModes =
    {
        FullScreenMode.Windowed,
        FullScreenMode.FullScreenWindow,
        FullScreenMode.ExclusiveFullScreen
    };
    private static readonly string[] DisplayModeLabels =
        { "Windowed", "Borderless", "Fullscreen" };

    private readonly List<Vector2Int> resolutionOptions = new List<Vector2Int>();
    private GameSettingsSO settings;
    private bool applying;

    private void Awake()
    {
        settings = GameSettingsSO.LoadDefault();
        ResolveMissingReferences();

        if (panelRoot != null)
            panelRoot.SetActive(false);

        if (openButton != null)
            openButton.onClick.AddListener(Open);
        if (closeButton != null)
            closeButton.onClick.AddListener(Close);

        if (tabButtons != null)
        {
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] == null)
                    continue;

                int index = i;
                tabButtons[i].onClick.AddListener(() => SwitchToTab(index));
            }
        }

        BuildResolutionOptions();
        PopulateControls();
        WireControls();
        SwitchToTab(0);
    }

    public void Open()
    {
        if (panelRoot == null)
            return;

        SyncControlsFromSettings();
        panelRoot.SetActive(true);
    }

    public void Close()
    {
        if (panelRoot != null)
            panelRoot.SetActive(false);
    }

    public void SwitchToTab(int index)
    {
        if (tabPages == null || tabPages.Length == 0)
            return;

        index = Mathf.Clamp(index, 0, tabPages.Length - 1);
        for (int i = 0; i < tabPages.Length; i++)
        {
            if (tabPages[i] != null)
                tabPages[i].SetActive(i == index);
        }

        if (tabButtons != null)
        {
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] == null)
                    continue;

                Graphic graphic = tabButtons[i].targetGraphic;
                if (graphic != null)
                    graphic.color = i == index ? selectedTabColor : normalTabColor;
            }
        }
    }

    // ------------------------------------------------------------------ 控件初始化

    private void PopulateControls()
    {
        applying = true;

        PopulateFpsDropdown();
        PopulateResolutionDropdown();
        PopulateDisplayModeDropdown();
        SyncControlsFromSettings();

        applying = false;
    }

    private void PopulateFpsDropdown()
    {
        if (fpsDropdown == null)
            return;

        fpsDropdown.ClearOptions();
        fpsDropdown.AddOptions(new List<string>(FpsLabels));
    }

    private void PopulateResolutionDropdown()
    {
        if (resolutionDropdown == null)
            return;

        resolutionOptions.Clear();
        var seen = new HashSet<long>();
        Resolution[] resolutions = Screen.resolutions;
        var options = new List<string>();

        // 去重（同宽高不同刷新率只留一份），并按面积降序排列。
        var deduped = new List<Resolution>();
        for (int i = 0; i < resolutions.Length; i++)
        {
            long key = ((long)resolutions[i].width << 32) | (uint)resolutions[i].height;
            if (seen.Add(key))
                deduped.Add(resolutions[i]);
        }
        deduped.Sort((a, b) =>
            (b.width * b.height).CompareTo(a.width * a.height));

        foreach (Resolution resolution in deduped)
        {
            resolutionOptions.Add(new Vector2Int(resolution.width, resolution.height));
            options.Add($"{resolution.width} × {resolution.height}");
        }

        resolutionDropdown.ClearOptions();
        if (options.Count > 0)
            resolutionDropdown.AddOptions(options);
        else
            resolutionDropdown.AddOptions(new List<string> { "Native" });
    }

    private void PopulateDisplayModeDropdown()
    {
        if (displayModeDropdown == null)
            return;

        displayModeDropdown.ClearOptions();
        displayModeDropdown.AddOptions(new List<string>(DisplayModeLabels));
    }

    private void SyncControlsFromSettings()
    {
        if (settings == null)
            return;

        bool previous = applying;
        applying = true;

        if (fpsDropdown != null)
            fpsDropdown.value = IndexOf(FpsValues, settings.TargetFrameRate);
        if (displayModeDropdown != null)
            displayModeDropdown.value = IndexOf(DisplayModes, settings.DisplayMode);
        if (resolutionDropdown != null)
        {
            int index = FindResolutionIndex(
                settings.ResolutionWidth,
                settings.ResolutionHeight);
            resolutionDropdown.value = index >= 0 ? index : 0;
        }

        if (masterSlider != null)
            masterSlider.value = settings.MasterVolume;
        if (musicSlider != null)
            musicSlider.value = settings.MusicVolume;
        if (sfxSlider != null)
            sfxSlider.value = settings.SfxVolume;
        RefreshVolumeLabels();

        if (autoPlayToggle != null)
            autoPlayToggle.isOn = settings.AutoModeEnabled;
        if (consoleToggle != null)
            consoleToggle.isOn = settings.ShowConsole;
        if (timeDeathToggle != null)
            timeDeathToggle.isOn = settings.ShowTimeDeath;
        if (comboToggle != null)
            comboToggle.isOn = settings.ShowCombo;
        if (vignetteToggle != null)
            vignetteToggle.isOn = settings.ShowVignette;
        if (comboLevelUpToggle != null)
            comboLevelUpToggle.isOn = settings.ShowComboLevelUpEffect;
        if (rhythmModeToggle != null)
            rhythmModeToggle.isOn = settings.RhythmModeEnabled;
        if (rulerToggle != null)
            rulerToggle.isOn = settings.RulerMode;

        applying = previous;
    }

    // ------------------------------------------------------------------ 事件绑定

    private void WireControls()
    {
        if (fpsDropdown != null)
            fpsDropdown.onValueChanged.AddListener(OnFpsChanged);
        if (resolutionDropdown != null)
            resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
        if (displayModeDropdown != null)
            displayModeDropdown.onValueChanged.AddListener(OnDisplayModeChanged);

        if (masterSlider != null)
            masterSlider.onValueChanged.AddListener(OnVolumeChanged);
        if (musicSlider != null)
            musicSlider.onValueChanged.AddListener(OnVolumeChanged);
        if (sfxSlider != null)
            sfxSlider.onValueChanged.AddListener(OnVolumeChanged);

        if (autoPlayToggle != null)
            autoPlayToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (consoleToggle != null)
            consoleToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (timeDeathToggle != null)
            timeDeathToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (comboToggle != null)
            comboToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (vignetteToggle != null)
            vignetteToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (comboLevelUpToggle != null)
            comboLevelUpToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (rhythmModeToggle != null)
            rhythmModeToggle.onValueChanged.AddListener(OnFeatureChanged);
        if (rulerToggle != null)
            rulerToggle.onValueChanged.AddListener(OnFeatureChanged);
    }

    private void OnFpsChanged(int index)
    {
        if (applying || settings == null)
            return;

        settings.TargetFrameRate = FpsValues[Mathf.Clamp(index, 0, FpsValues.Length - 1)];
        GameSettingsStore.ApplyVideo(settings);
        GameSettingsStore.Save(settings);
    }

    private void OnResolutionChanged(int index)
    {
        if (applying || settings == null)
            return;

        if (index < 0 || index >= resolutionOptions.Count)
            return;

        Vector2Int resolution = resolutionOptions[index];
        settings.ResolutionWidth = resolution.x;
        settings.ResolutionHeight = resolution.y;
        GameSettingsStore.ApplyVideo(settings);
        GameSettingsStore.Save(settings);
    }

    private void OnDisplayModeChanged(int index)
    {
        if (applying || settings == null)
            return;

        settings.DisplayMode = DisplayModes[Mathf.Clamp(index, 0, DisplayModes.Length - 1)];
        GameSettingsStore.ApplyVideo(settings);
        GameSettingsStore.Save(settings);
    }

    private void OnVolumeChanged(float _)
    {
        if (applying || settings == null)
            return;

        settings.MasterVolume = masterSlider != null ? masterSlider.value : settings.MasterVolume;
        settings.MusicVolume = musicSlider != null ? musicSlider.value : settings.MusicVolume;
        settings.SfxVolume = sfxSlider != null ? sfxSlider.value : settings.SfxVolume;

        RefreshVolumeLabels();
        GameSettingsStore.ApplyAudio(settings);
        GameSettingsStore.Save(settings);
    }

    private void OnFeatureChanged(bool _)
    {
        if (applying || settings == null)
            return;

        settings.AutoModeEnabled = autoPlayToggle != null && autoPlayToggle.isOn;
        settings.ShowConsole = consoleToggle != null && consoleToggle.isOn;
        settings.ShowTimeDeath = timeDeathToggle != null && timeDeathToggle.isOn;
        settings.ShowCombo = comboToggle != null && comboToggle.isOn;
        settings.ShowVignette = vignetteToggle != null && vignetteToggle.isOn;
        settings.ShowComboLevelUpEffect = comboLevelUpToggle != null && comboLevelUpToggle.isOn;
        settings.RhythmModeEnabled = rhythmModeToggle != null && rhythmModeToggle.isOn;
        settings.RulerMode = rulerToggle != null && rulerToggle.isOn;

        GameSettingsStore.Save(settings);
    }

    private void RefreshVolumeLabels()
    {
        if (masterValue != null)
            masterValue.text = Percent(masterSlider != null ? masterSlider.value : 1f);
        if (musicValue != null)
            musicValue.text = Percent(musicSlider != null ? musicSlider.value : 1f);
        if (sfxValue != null)
            sfxValue.text = Percent(sfxSlider != null ? sfxSlider.value : 1f);
    }

    // ------------------------------------------------------------------ 名字解析兜底

    private void ResolveMissingReferences()
    {
        if (panelRoot == null)
            panelRoot = FindChild(transform, "SettingsPanel")?.gameObject;

        Transform panel = panelRoot != null ? panelRoot.transform : null;

        if (openButton == null)
            openButton = FindComponent<Button>(transform, "Setting");
        if (closeButton == null)
            closeButton = FindComponent<Button>(panel, "Back");

        tabButtons = FillNulls(tabButtons, panelRoot, new[]
            { "TabVisual", "TabSound", "TabFeature", "TabLatency" });
        tabPages = FillNulls(tabPages, panelRoot, new[]
            { "VisualPage", "SoundPage", "FeaturePage", "LatencyPage" });

        if (fpsDropdown == null)
            fpsDropdown = FindComponent<TMP_Dropdown>(panel, "FpsDropdown");
        if (resolutionDropdown == null)
            resolutionDropdown = FindComponent<TMP_Dropdown>(panel, "ResolutionDropdown");
        if (displayModeDropdown == null)
            displayModeDropdown = FindComponent<TMP_Dropdown>(panel, "DisplayModeDropdown");

        if (masterSlider == null)
            masterSlider = FindComponent<Slider>(panel, "MasterSlider");
        if (musicSlider == null)
            musicSlider = FindComponent<Slider>(panel, "MusicSlider");
        if (sfxSlider == null)
            sfxSlider = FindComponent<Slider>(panel, "SfxSlider");
        if (masterValue == null)
            masterValue = FindComponent<TextMeshProUGUI>(panel, "MasterValue");
        if (musicValue == null)
            musicValue = FindComponent<TextMeshProUGUI>(panel, "MusicValue");
        if (sfxValue == null)
            sfxValue = FindComponent<TextMeshProUGUI>(panel, "SfxValue");

        if (autoPlayToggle == null)
            autoPlayToggle = FindComponent<Toggle>(panel, "ToggleAutoPlay");
        if (consoleToggle == null)
            consoleToggle = FindComponent<Toggle>(panel, "ToggleConsole");
        if (timeDeathToggle == null)
            timeDeathToggle = FindComponent<Toggle>(panel, "ToggleTimeDeath");
        if (comboToggle == null)
            comboToggle = FindComponent<Toggle>(panel, "ToggleCombo");
        if (vignetteToggle == null)
            vignetteToggle = FindComponent<Toggle>(panel, "ToggleVignette");
        if (comboLevelUpToggle == null)
            comboLevelUpToggle = FindComponent<Toggle>(panel, "ToggleComboLevelUpEffect");
        if (rhythmModeToggle == null)
            rhythmModeToggle = FindComponent<Toggle>(panel, "ToggleRhythmMode");
        if (rulerToggle == null)
            rulerToggle = FindComponent<Toggle>(panel, "ToggleRuler");
    }

    private static Button[] FillNulls(Button[] array, GameObject root, string[] names)
    {
        if (array == null || array.Length != names.Length)
            array = new Button[names.Length];

        for (int i = 0; i < names.Length; i++)
        {
            if (array[i] == null && root != null)
                array[i] = FindComponent<Button>(root.transform, names[i]);
        }

        return array;
    }

    private static GameObject[] FillNulls(GameObject[] array, GameObject root, string[] names)
    {
        if (array == null || array.Length != names.Length)
            array = new GameObject[names.Length];

        for (int i = 0; i < names.Length; i++)
        {
            if (array[i] == null && root != null)
            {
                Transform found = FindChild(root.transform, names[i]);
                array[i] = found != null ? found.gameObject : null;
            }
        }

        return array;
    }

    private static T FindComponent<T>(Transform root, string name) where T : Component
    {
        Transform child = root == null ? null : FindChild(root, name);
        return child != null ? child.GetComponent<T>() : null;
    }

    private static Transform FindChild(Transform root, string name)
    {
        if (root == null)
            return null;

        if (root.name == name)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChild(root.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }

    // ------------------------------------------------------------------ 工具方法

    private int FindResolutionIndex(int width, int height)
    {
        if (width > 0 && height > 0)
        {
            for (int i = 0; i < resolutionOptions.Count; i++)
            {
                if (resolutionOptions[i].x == width &&
                    resolutionOptions[i].y == height)
                    return i;
            }
        }

        // 未保存分辨率（0 = 原生）时选中当前屏幕。
        for (int i = 0; i < resolutionOptions.Count; i++)
        {
            if (resolutionOptions[i].x == Screen.width &&
                resolutionOptions[i].y == Screen.height)
                return i;
        }

        return -1;
    }

    private static int IndexOf(int[] values, int value)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] == value)
                return i;
        }

        return 0;
    }

    private static int IndexOf(FullScreenMode[] values, FullScreenMode value)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] == value)
                return i;
        }

        return 0;
    }

    private static string Percent(float value)
    {
        return $"{Mathf.RoundToInt(Mathf.Clamp01(value) * 100f)}%";
    }
}
