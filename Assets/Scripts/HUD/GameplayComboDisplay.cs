using TMPro;
using UnityEngine;

/// <summary>
/// 连击提示（Combo HUD）：屏幕中上方的连击数字 + "Combo" 小字。
/// 读取 <see cref="BasicJudgement"/> 的 Combo / PerfectCombo 计数：
///   - Combo >= 3 且 Combo == PerfectCombo：数字与 "Combo" 小字金色；
///   - Combo >= 3 且 Combo != PerfectCombo：数字与 "Combo" 小字白色，
///     且 PerfectCombo >= 3 时在 "Combo" 小字下方额外显示一个金色 PerfectCombo 数字；
///   - Combo < 3：不显示。
/// 连击增加时整体弹跳一次（Scale 放大再快速回缩）。
/// 挂到 CanvasPrefab 的 Combo 节点上；文本子物体缺失时会在运行时自动创建，
/// 布局与字号/颜色/弹跳参数都可在 Inspector 调整。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayComboDisplay : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Player player;
    [SerializeField] private TMP_FontAsset fontAsset;

    [Header("Texts（留空则运行时自动创建）")]
    [SerializeField] private TextMeshProUGUI comboNumText;
    [SerializeField] private TextMeshProUGUI comboLabelText;
    [SerializeField] private TextMeshProUGUI perfectComboText;

    [Header("Layout")]
    [SerializeField, Min(1f)] private float numberFontSize = 64f;
    [SerializeField, Min(1f)] private float labelFontSize = 20f;
    [SerializeField, Min(1f)] private float perfectFontSize = 18f;

    [Header("Colors")]
    [SerializeField] private Color goldColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color normalColor = Color.white;

    [Header("Bounce")]
    [Tooltip("连击增加时相对 1 的额外放大比例。")]
    [SerializeField, Min(0f)] private float bounceScale = 0.16f;
    [SerializeField, Min(0.01f)] private float bounceDuration = 0.18f;

    private BasicJudgement judgement;
    private Vector3 baseLocalScale = Vector3.one;
    private bool active;
    private int lastCombo;
    private int shownCombo = -1;
    private int shownPerfectCombo = -1;
    private bool shownVisible;
    private float bounceElapsed = -1f;

    private void Awake()
    {
        baseLocalScale = transform.localScale;
    }

    private void Start()
    {
        if (player == null)
            player = FindFirstObjectByType<Player>();

        judgement = player != null
            ? player.GetComponent<BasicJudgement>()
            : null;

        if (judgement == null)
        {
            Debug.LogWarning(
                "GameplayComboDisplay 未找到 Player / BasicJudgement，" +
                "连击提示不会显示。",
                this);
            enabled = false;
            return;
        }

        EnsureTexts();

        lastCombo = judgement.Combo;
        shownCombo = -1;
        shownPerfectCombo = -1;
        shownVisible = false;
        SetTextActive(comboNumText, false);
        SetTextActive(comboLabelText, false);
        SetTextActive(perfectComboText, false);
        active = true;
    }

    private void Update()
    {
        if (!active || judgement == null || player == null)
            return;

        int combo = judgement.Combo;
        int perfectCombo = judgement.PerfectCombo;
        bool show = combo >= 3 &&
            player.IsRunning &&
            !player.IsPaused &&
            !player.IsRewinding;

        // 连击每增加一次就重新触发一次弹跳。
        if (combo > lastCombo)
            bounceElapsed = 0f;
        lastCombo = combo;

        if (show != shownVisible ||
            combo != shownCombo ||
            perfectCombo != shownPerfectCombo)
        {
            shownVisible = show;
            shownCombo = combo;
            shownPerfectCombo = perfectCombo;
            ApplyVisuals(combo, perfectCombo, show);
        }

        UpdateBounce(Time.unscaledDeltaTime);
    }

    private void ApplyVisuals(int combo, int perfectCombo, bool show)
    {
        bool allPerfect = combo == perfectCombo;
        Color color = allPerfect ? goldColor : normalColor;

        if (comboNumText != null)
        {
            SetTextActive(comboNumText, show);
            if (show)
            {
                comboNumText.text = combo.ToString();
                comboNumText.color = color;
            }
        }

        if (comboLabelText != null)
        {
            SetTextActive(comboLabelText, show);
            if (show)
            {
                comboLabelText.text = "Combo";
                comboLabelText.color = color;
            }
        }

        bool showPerfect = show && !allPerfect && perfectCombo >= 3;
        if (perfectComboText != null)
        {
            SetTextActive(perfectComboText, showPerfect);
            if (showPerfect)
            {
                perfectComboText.text = perfectCombo.ToString();
                perfectComboText.color = goldColor;
            }
        }
    }

    private void UpdateBounce(float deltaTime)
    {
        if (bounceElapsed < 0f)
        {
            transform.localScale = baseLocalScale;
            return;
        }

        bounceElapsed += deltaTime;
        float progress = Mathf.Clamp01(
            bounceElapsed / Mathf.Max(0.001f, bounceDuration));

        // 前半程放大、后半程回缩：整体呈现一次「弹跳」。
        float curve = Mathf.Sin(progress * Mathf.PI);
        transform.localScale =
            baseLocalScale * (1f + bounceScale * curve);

        if (progress >= 1f)
        {
            bounceElapsed = -1f;
            transform.localScale = baseLocalScale;
        }
    }

    private void EnsureTexts()
    {
        TMP_Settings.LoadDefaultSettings();

        TMP_FontAsset font = ResolveFont();
        if (font == null)
        {
            Debug.LogError(
                "GameplayComboDisplay: 找不到可用的 TMP 字体，无法创建文本。",
                this);
            enabled = false;
            return;
        }

        if (comboNumText == null)
            comboNumText = EnsureText(
                "ComboNum",
                font,
                numberFontSize,
                new Vector2(0f, 0f),
                new Vector2(300f, 84f));

        if (comboLabelText == null)
            comboLabelText = EnsureText(
                "Label",
                font,
                labelFontSize,
                new Vector2(0f, -84f),
                new Vector2(300f, 26f));

        if (perfectComboText == null)
            perfectComboText = EnsureText(
                "PerfectCombo",
                font,
                perfectFontSize,
                new Vector2(0f, -110f),
                new Vector2(300f, 22f));
    }

    private TextMeshProUGUI EnsureText(
        string objectName,
        TMP_FontAsset font,
        float fontSize,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        Transform existing = transform.Find(objectName);
        if (existing != null)
        {
            TextMeshProUGUI found = existing.GetComponent<TextMeshProUGUI>();
            if (found == null)
            {
                Debug.LogError(
                    $"GameplayComboDisplay: {objectName} 上没有 TextMeshProUGUI。",
                    this);
            }

            return found;
        }

        var textObject = new GameObject(
            objectName,
            typeof(RectTransform));
        textObject.layer = gameObject.layer;

        RectTransform rect = textObject.transform as RectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = sizeDelta;

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (text == null)
        {
            Debug.LogError(
                $"GameplayComboDisplay: 创建 {objectName} 文本失败。",
                this);
            Destroy(textObject);
            return null;
        }

        text.font = font;
        text.fontSize = fontSize;
        text.color = normalColor;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private TMP_FontAsset ResolveFont()
    {
        if (fontAsset != null)
            return fontAsset;

        // 直接从 Resources 读取默认字体，绕开 TMP_Settings 的懒加载。
        TMP_FontAsset loaded = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        if (loaded != null)
            return loaded;

        TMP_FontAsset[] fonts =
            Resources.LoadAll<TMP_FontAsset>("Fonts & Materials");
        if (fonts != null)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null)
                    return fonts[i];
            }
        }

        if (TMP_Settings.instance != null)
            return TMP_Settings.defaultFontAsset;

        return null;
    }

    private static void SetTextActive(
        TextMeshProUGUI text,
        bool active)
    {
        if (text == null)
            return;

        if (text.gameObject.activeSelf != active)
            text.gameObject.SetActive(active);
    }
}
