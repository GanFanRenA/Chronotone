#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 编辑器工具：在打开的 Home 场景里一次性生成设置面板 UI（真实场景物体，生成后可持续在编辑器里微调）。
///
/// 菜单：Tools/Chronotone/Build Settings Panel
///
/// 生成结构（命名与 <see cref="SettingsPanelController"/> 的按名字解析一一对应）：
///   Canvas
///   └─ SettingsPanel（全屏覆盖，初始 inactive）
///      ├─ Panel（居中面板）
///      │  ├─ Title
///      │  ├─ TabVisual / TabSound / TabFeature / TabLatency
///      │  ├─ VisualPage / SoundPage / FeaturePage / LatencyPage
///      │  └─ Back
///      └─ ...
/// 并把 <see cref="SettingsPanelController"/> 挂到 Canvas 上。
/// </summary>
public static class SettingsMenuBuilder
{
    private const string PanelRootName = "SettingsPanel";
    private const string SettingButtonName = "Setting";

    private static readonly Color OverlayColor = new Color(0f, 0f, 0f, 0.62f);
    private static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.09f, 0.97f);
    private static readonly Color ButtonColor = new Color(0.14f, 0.16f, 0.22f, 1f);
    private static readonly Color SelectedColor = new Color(1f, 0.843f, 0f, 1f);
    private static readonly Color LightText = new Color(0.92f, 0.93f, 0.95f, 1f);
    private static readonly Color DarkText = new Color(0.12f, 0.13f, 0.16f, 1f);
    private static readonly Color White = Color.white;

    private static TMP_FontAsset font;
    private static Sprite backgroundSprite;
    private static Sprite uiSprite;
    private static Sprite knobSprite;
    private static Sprite checkmarkSprite;
    private static Sprite arrowSprite;

    [MenuItem("Tools/Chronotone/Build Settings Panel", priority = 100)]
    public static void BuildSettingsPanel()
    {
        Canvas canvas = Object.FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("SettingsMenuBuilder: 当前场景没有 Canvas，请先打开 Home 场景。");
            return;
        }

        if (FindChild(canvas.transform, PanelRootName) != null)
        {
            Debug.LogWarning("SettingsMenuBuilder: 已存在 SettingsPanel，请先删除后再生成。");
            return;
        }

        ResolveAssets();

        GameObject panelRoot = BuildPanel(canvas.transform);
        panelRoot.SetActive(false);

        if (FindChild(canvas.transform, SettingButtonName) == null)
        {
            Debug.LogWarning(
                "SettingsMenuBuilder: 未找到名为 Setting 的按钮，运行时将无法打开设置面板，" +
                "请确认 Home 菜单里有 Setting 按钮（或手动给 SettingsPanelController.openButton 赋值）。");
        }

        if (canvas.GetComponent<SettingsPanelController>() == null)
            canvas.gameObject.AddComponent<SettingsPanelController>();

        EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);
        Debug.Log("SettingsMenuBuilder: 设置面板已生成到 Canvas 下，可在编辑器里继续调整。");
    }

    // ------------------------------------------------------------------ 构建

    private static GameObject BuildPanel(Transform canvasTransform)
    {
        GameObject root = CreateUI(PanelRootName, canvasTransform);
        RectTransform rootRect = (RectTransform)root.transform;
        Stretch(rootRect);
        Image rootImg = AddImage(root, backgroundSprite, OverlayColor);
        rootImg.type = Image.Type.Sliced;
        rootImg.raycastTarget = true;

        // 居中面板
        GameObject panel = CreateUI("Panel", root.transform);
        RectTransform panelRect = (RectTransform)panel.transform;
        SetRect(panelRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860f, 680f));
        AddImage(panel, backgroundSprite, PanelColor).type = Image.Type.Sliced;

        // 标题
        GameObject title = CreateUI("Title", panel.transform);
        RectTransform titleRect = (RectTransform)title.transform;
        SetRect(titleRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(700f, 60f));
        AddText(title, "Settings", 42f, LightText, TextAlignmentOptions.Center);

        // 页签
        BuildTabBar(panel.transform);

        // 内容区
        GameObject content = CreateUI("Content", panel.transform);
        RectTransform contentRect = (RectTransform)content.transform;
        contentRect.anchorMin = new Vector2(0f, 0f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.offsetMin = new Vector2(30f, 30f);
        contentRect.offsetMax = new Vector2(-30f, -150f);

        GameObject visualPage = CreatePage("VisualPage", content.transform);
        GameObject soundPage = CreatePage("SoundPage", content.transform);
        GameObject featurePage = CreatePage("FeaturePage", content.transform);
        GameObject latencyPage = CreatePage("LatencyPage", content.transform);

        BuildVisualPage(visualPage.transform);
        BuildSoundPage(soundPage.transform);
        BuildFeaturePage(featurePage.transform);
        BuildLatencyPage(latencyPage.transform);

        BuildBackButton(panel.transform);

        return root;
    }

    private static void BuildTabBar(Transform panel)
    {
        string[] names = { "TabVisual", "TabSound", "TabFeature", "TabLatency" };
        string[] labels = { "Visual", "Sound", "Feature", "Latency" };
        float[] xs = { -300f, -100f, 100f, 300f };

        for (int i = 0; i < names.Length; i++)
        {
            Button button = CreateButton(
                names[i],
                panel,
                labels[i],
                new Vector2(xs[i], -118f),
                new Vector2(184f, 46f),
                ButtonColor,
                LightText,
                22f,
                new Vector2(0.5f, 1f));
        }
    }

    private static void BuildVisualPage(Transform page)
    {
        float y = -24f;
        CreateLabeledDropdownRow(page, "FPS", "FpsDropdown", ref y);
        CreateLabeledDropdownRow(page, "Resolution", "ResolutionDropdown", ref y);
        CreateLabeledDropdownRow(page, "Display Mode", "DisplayModeDropdown", ref y);
    }

    private static void BuildSoundPage(Transform page)
    {
        float y = -40f;
        CreateLabeledSliderRow(page, "Master", "MasterSlider", "MasterValue", ref y);
        CreateLabeledSliderRow(page, "Music", "MusicSlider", "MusicValue", ref y);
        CreateLabeledSliderRow(page, "SFX", "SfxSlider", "SfxValue", ref y);
    }

    private static void BuildFeaturePage(Transform page)
    {
        string[] names =
        {
            "ToggleAutoPlay", "ToggleConsole", "ToggleTimeDeath", "ToggleCombo",
            "ToggleVignette", "ToggleComboLevelUpEffect", "ToggleRhythmMode", "ToggleRuler"
        };
        string[] labels =
        {
            "AutoPlay", "Console", "Time & Death", "Combo",
            "Vignette", "Combo Level Up Effect", "Rhythm Mode", "Ruler"
        };

        for (int i = 0; i < names.Length; i++)
        {
            int column = i / 4;
            int row = i % 4;
            Vector2 pos = new Vector2(column * 400f + 30f, -30f - row * 66f);
            CreateToggle(names[i], page, labels[i], pos, new Vector2(360f, 44f));
        }
    }

    private static void BuildLatencyPage(Transform page)
    {
        GameObject text = CreateUI("LatencyHint", page);
        RectTransform rect = (RectTransform)text.transform;
        Stretch(rect);
        AddText(text, "Coming soon", 30f, LightText, TextAlignmentOptions.Center);
    }

    private static void BuildBackButton(Transform panel)
    {
        CreateButton(
            "Back",
            panel,
            "Back",
            new Vector2(0f, 26f),
            new Vector2(180f, 46f),
            ButtonColor,
            LightText,
            22f,
            new Vector2(0.5f, 0f));
    }

    // ------------------------------------------------------------------ 行构建

    private static void CreateLabeledDropdownRow(Transform page, string label, string dropdownName, ref float y)
    {
        CreateLabel(page, label, new Vector2(20f, y), new Vector2(240f, 40f), TextAlignmentOptions.Left);
        TMP_Dropdown dropdown = CreateDropdown(
            dropdownName,
            page,
            new Vector2(280f, y),
            new Vector2(480f, 46f));
        y -= 92f;
    }

    private static void CreateLabeledSliderRow(Transform page, string label, string sliderName, string valueName, ref float y)
    {
        CreateLabel(page, label, new Vector2(20f, y), new Vector2(160f, 40f), TextAlignmentOptions.Left);
        CreateSlider(sliderName, page, new Vector2(200f, y), new Vector2(400f, 24f));

        GameObject value = CreateUI(valueName, page);
        RectTransform valueRect = (RectTransform)value.transform;
        SetRect(valueRect, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(620f, y), new Vector2(160f, 40f));
        AddText(value, "100%", 24f, LightText, TextAlignmentOptions.Right);

        y -= 76f;
    }

    // ------------------------------------------------------------------ 基础控件

    private static Button CreateButton(
        string name,
        Transform parent,
        string label,
        Vector2 pos,
        Vector2 size,
        Color bg,
        Color textColor,
        int fontSize,
        Vector2 anchor)
    {
        GameObject go = CreateUI(name, parent);
        RectTransform rect = (RectTransform)go.transform;
        SetRect(rect, anchor, anchor, new Vector2(0.5f, 0.5f), pos, size);

        Image image = AddImage(go, backgroundSprite, bg);
        image.type = Image.Type.Sliced;
        image.raycastTarget = true;

        Button button = go.AddComponent<Button>();
        button.targetGraphic = image;

        GameObject labelGo = CreateUI("Label", go.transform);
        Stretch((RectTransform)labelGo.transform);
        AddText(labelGo, label, fontSize, textColor, TextAlignmentOptions.Center);
        return button;
    }

    private static TMP_Dropdown CreateDropdown(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        GameObject go = CreateUI(name, parent);
        RectTransform rect = (RectTransform)go.transform;
        SetRect(rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size);

        Image image = AddImage(go, backgroundSprite, White);
        image.type = Image.Type.Sliced;
        image.raycastTarget = true;

        TMP_Dropdown dropdown = go.AddComponent<TMP_Dropdown>();
        dropdown.targetGraphic = image;

        // 标题文本
        GameObject labelGo = CreateUI("Label", go.transform);
        RectTransform labelRect = (RectTransform)labelGo.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(12f, 4f);
        labelRect.offsetMax = new Vector2(-32f, -4f);
        TextMeshProUGUI caption = AddText(labelGo, "", 20f, DarkText, TextAlignmentOptions.Left);

        // 箭头
        GameObject arrowGo = CreateUI("Arrow", go.transform);
        RectTransform arrowRect = (RectTransform)arrowGo.transform;
        SetRect(arrowRect, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(20f, 20f));
        Image arrowImg = AddImage(arrowGo, arrowSprite, DarkText);
        arrowImg.type = Image.Type.Simple;
        arrowImg.raycastTarget = false;

        // 模板
        GameObject templateGo = CreateUI("Template", go.transform);
        RectTransform templateRect = (RectTransform)templateGo.transform;
        templateRect.anchorMin = new Vector2(0f, 0f);
        templateRect.anchorMax = new Vector2(1f, 0f);
        templateRect.pivot = new Vector2(0.5f, 1f);
        templateRect.anchoredPosition = new Vector2(0f, -2f);
        templateRect.sizeDelta = new Vector2(0f, 170f);
        Image templateImg = AddImage(templateGo, backgroundSprite, White);
        templateImg.type = Image.Type.Sliced;
        templateImg.raycastTarget = true;
        ScrollRect scrollRect = templateGo.AddComponent<ScrollRect>();

        // 视口
        GameObject viewportGo = CreateUI("Viewport", templateGo.transform);
        RectTransform viewportRect = (RectTransform)viewportGo.transform;
        Stretch(viewportRect);
        Image viewportImg = AddImage(viewportGo, uiSprite, White);
        viewportImg.type = Image.Type.Sliced;
        viewportImg.raycastTarget = false;
        Mask mask = viewportGo.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        // 内容
        GameObject contentGo = CreateUI("Content", viewportGo.transform);
        RectTransform contentRect = (RectTransform)contentGo.transform;
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = new Vector2(0f, 30f);

        // 项模板
        GameObject itemGo = CreateUI("Item", contentGo.transform);
        RectTransform itemRect = (RectTransform)itemGo.transform;
        itemRect.anchorMin = new Vector2(0f, 0.5f);
        itemRect.anchorMax = new Vector2(1f, 0.5f);
        itemRect.pivot = new Vector2(0.5f, 0.5f);
        itemRect.anchoredPosition = Vector2.zero;
        itemRect.sizeDelta = new Vector2(0f, 30f);
        Toggle itemToggle = itemGo.AddComponent<Toggle>();

        GameObject itemBgGo = CreateUI("Item Background", itemGo.transform);
        Stretch((RectTransform)itemBgGo.transform);
        Image itemBg = AddImage(itemBgGo, backgroundSprite, White);
        itemBg.type = Image.Type.Sliced;
        itemBg.raycastTarget = true;
        itemToggle.targetGraphic = itemBg;

        GameObject itemCheckGo = CreateUI("Item Checkmark", itemGo.transform);
        RectTransform itemCheckRect = (RectTransform)itemCheckGo.transform;
        SetRect(itemCheckRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(20f, 20f));
        Image itemCheck = AddImage(itemCheckGo, checkmarkSprite, DarkText);
        itemCheck.type = Image.Type.Simple;
        itemCheck.raycastTarget = false;
        itemToggle.graphic = itemCheck;

        GameObject itemLabelGo = CreateUI("Item Label", itemGo.transform);
        RectTransform itemLabelRect = (RectTransform)itemLabelGo.transform;
        itemLabelRect.anchorMin = Vector2.zero;
        itemLabelRect.anchorMax = Vector2.one;
        itemLabelRect.offsetMin = new Vector2(34f, 0f);
        itemLabelRect.offsetMax = new Vector2(-6f, 0f);
        TextMeshProUGUI itemLabel = AddText(itemLabelGo, "", 20f, DarkText, TextAlignmentOptions.Left);

        // 赋值
        dropdown.template = templateRect;
        dropdown.captionText = caption;
        dropdown.itemText = itemLabel;
        scrollRect.content = contentRect;
        scrollRect.viewport = viewportRect;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;

        return dropdown;
    }

    private static Slider CreateSlider(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        GameObject go = CreateUI(name, parent);
        RectTransform rect = (RectTransform)go.transform;
        SetRect(rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size);

        Slider slider = go.AddComponent<Slider>();
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.value = 1f;
        slider.wholeNumbers = false;

        // 背景
        GameObject bgGo = CreateUI("Background", go.transform);
        RectTransform bgRect = (RectTransform)bgGo.transform;
        bgRect.anchorMin = new Vector2(0f, 0.25f);
        bgRect.anchorMax = new Vector2(1f, 0.75f);
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;
        Image bgImg = AddImage(bgGo, backgroundSprite, new Color(0.4f, 0.42f, 0.48f, 1f));
        bgImg.type = Image.Type.Sliced;
        bgImg.raycastTarget = true;

        // 填充区
        GameObject fillAreaGo = CreateUI("Fill Area", go.transform);
        RectTransform fillAreaRect = (RectTransform)fillAreaGo.transform;
        fillAreaRect.anchorMin = new Vector2(0f, 0.25f);
        fillAreaRect.anchorMax = new Vector2(1f, 0.75f);
        fillAreaRect.offsetMin = new Vector2(5f, 0f);
        fillAreaRect.offsetMax = new Vector2(-15f, 0f);

        // 填充
        GameObject fillGo = CreateUI("Fill", fillAreaGo.transform);
        Stretch((RectTransform)fillGo.transform);
        Image fillImg = AddImage(fillGo, uiSprite, SelectedColor);
        fillImg.type = Image.Type.Sliced;
        fillImg.raycastTarget = false;

        // 滑柄区
        GameObject handleAreaGo = CreateUI("Handle Slide Area", go.transform);
        RectTransform handleAreaRect = (RectTransform)handleAreaGo.transform;
        handleAreaRect.anchorMin = Vector2.zero;
        handleAreaRect.anchorMax = Vector2.one;
        handleAreaRect.offsetMin = new Vector2(10f, 0f);
        handleAreaRect.offsetMax = new Vector2(-10f, 0f);

        // 滑柄
        GameObject handleGo = CreateUI("Handle", handleAreaGo.transform);
        RectTransform handleRect = (RectTransform)handleGo.transform;
        SetRect(handleRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22f, 22f));
        Image handleImg = AddImage(handleGo, knobSprite, White);
        handleImg.type = Image.Type.Simple;
        handleImg.raycastTarget = true;

        slider.fillRect = fillAreaRect;
        slider.handleRect = handleAreaRect;
        slider.targetGraphic = handleImg;
        return slider;
    }

    private static Toggle CreateToggle(string name, Transform parent, string label, Vector2 pos, Vector2 size)
    {
        GameObject go = CreateUI(name, parent);
        RectTransform rect = (RectTransform)go.transform;
        SetRect(rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size);

        Toggle toggle = go.AddComponent<Toggle>();
        toggle.isOn = true;

        GameObject bgGo = CreateUI("Background", go.transform);
        RectTransform bgRect = (RectTransform)bgGo.transform;
        SetRect(bgRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(28f, 28f));
        Image bgImg = AddImage(bgGo, backgroundSprite, White);
        bgImg.type = Image.Type.Sliced;
        bgImg.raycastTarget = true;
        toggle.targetGraphic = bgImg;

        GameObject checkGo = CreateUI("Checkmark", bgGo.transform);
        RectTransform checkRect = (RectTransform)checkGo.transform;
        checkRect.anchorMin = new Vector2(0.5f, 0.5f);
        checkRect.anchorMax = new Vector2(0.5f, 0.5f);
        checkRect.pivot = new Vector2(0.5f, 0.5f);
        checkRect.anchoredPosition = Vector2.zero;
        checkRect.sizeDelta = new Vector2(18f, 18f);
        Image checkImg = AddImage(checkGo, checkmarkSprite, DarkText);
        checkImg.type = Image.Type.Simple;
        checkImg.raycastTarget = false;
        toggle.graphic = checkImg;

        GameObject labelGo = CreateUI("Label", go.transform);
        RectTransform labelRect = (RectTransform)labelGo.transform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(40f, 0f);
        labelRect.offsetMax = Vector2.zero;
        AddText(labelGo, label, 24f, LightText, TextAlignmentOptions.Left);

        return toggle;
    }

    private static void CreateLabel(Transform parent, string text, Vector2 pos, Vector2 size, TextAlignmentOptions align)
    {
        GameObject go = CreateUI(text + "Label", parent);
        RectTransform rect = (RectTransform)go.transform;
        SetRect(rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size);
        AddText(go, text, 24f, LightText, align);
    }

    // ------------------------------------------------------------------ 基础工具

    private static GameObject CreateUI(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.localScale = Vector3.one;
        return go;
    }

    private static GameObject CreatePage(string name, Transform parent)
    {
        GameObject page = CreateUI(name, parent);
        Stretch((RectTransform)page.transform);
        return page;
    }

    private static Image AddImage(GameObject go, Sprite sprite, Color color)
    {
        Image image = go.GetComponent<Image>();
        if (image == null)
            image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TextMeshProUGUI AddText(
        GameObject go,
        string text,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment)
    {
        TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
        if (tmp == null)
            tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.raycastTarget = false;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Overflow;
        return tmp;
    }

    private static void SetRect(
        RectTransform rect,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = sizeDelta;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void ResolveAssets()
    {
        if (font == null)
        {
            font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            if (font == null && TMP_Settings.instance != null)
                font = TMP_Settings.defaultFontAsset;
        }

        backgroundSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
        uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        knobSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        checkmarkSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd");
        arrowSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd");

        if (font == null)
        {
            Debug.LogWarning(
                "SettingsMenuBuilder: 找不到 TMP 字体，文本可能无法显示。" +
                "请执行 Window > TextMeshPro > Import TMP Essential Resources。");
        }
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
}
#endif
