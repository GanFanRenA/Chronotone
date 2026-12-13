using TMPro;
using UnityEngine;

/// <summary>
/// 连击提示（Combo HUD）：屏幕中上方的连击数字 + "Combo" 小字。
/// 读取 <see cref="BasicJudgement"/> 的 Combo / PerfectCombo 计数：
///   - Combo >= 3 且 Combo == PerfectCombo：数字与 "Combo" 小字金色；
///   - Combo >= 3 且 Combo != PerfectCombo：数字与 "Combo" 小字白色，
///     且 PerfectCombo >= 3 时在 "Combo" 小字下方额外显示一个金色 PerfectCombo 数字；
///   - Combo < 3：不显示。
/// 连击增加时整体弹跳一次；跨越升阶阈值（20/50/100/200）时猛烈弹跳一次；
/// 连击断开时数字迅速抖动一下再淡出消失。
/// 挂到 CanvasPrefab 的 Combo 节点上；文本子物体缺失时会在运行时自动创建，
/// 布局与字号/颜色/弹跳/抖动参数都可在 Inspector 调整。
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

    [Header("Tier Jump（升阶猛烈跳）")]
    [Tooltip("升阶阈值，与四边粒子档位一致（20/50/100/200）。")]
    [SerializeField] private int[] tierThresholds = { 20, 50, 100, 200 };
    [Tooltip("升阶时相对 1 的额外放大比例（比普通弹跳更大更猛）。")]
    [SerializeField, Min(0f)] private float tierJumpScale = 0.45f;
    [SerializeField, Min(0.01f)] private float tierJumpDuration = 0.3f;

    [Header("Combo Break Shake（断连抖动）")]
    [Tooltip("断连后抖动再消失的总时长（秒）。")]
    [SerializeField, Min(0.01f)] private float breakShakeDuration = 0.3f;
    [Tooltip("抖动位移幅度（Canvas 单位）。")]
    [SerializeField, Min(0f)] private float breakShakeStrength = 12f;
    [Tooltip("抖动旋转幅度（度）。")]
    [SerializeField, Min(0f)] private float breakShakeRotation = 6f;
    [Tooltip("抖动振荡次数（越大抖得越碎）。")]
    [SerializeField, Min(0.1f)] private float breakShakeCycles = 2.5f;
    [Tooltip("开始淡出的进度（0~1，1 为不淡出直接消失）。")]
    [SerializeField, Range(0f, 1f)] private float breakFadeStart = 0.5f;

    private BasicJudgement judgement;
    private Vector3 baseLocalScale = Vector3.one;
    private RectTransform rectTransform;
    private Vector2 shakeBasePosition;
    private Quaternion shakeBaseRotation;
    private CanvasGroup comboGroup;
    private bool active;
    private int lastCombo;
    private int shownCombo = -1;
    private int shownPerfectCombo = -1;
    private bool shownVisible;
    private float bounceElapsed = -1f;
    private float tierJumpElapsed = -1f;
    private float breakShakeElapsed = -1f;

    private void Awake()
    {
        baseLocalScale = transform.localScale;
        rectTransform = transform as RectTransform;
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

        if (!GameSettingsSO.LoadDefault().ShowCombo)
        {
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

        comboGroup = GetComponent<CanvasGroup>();
        if (comboGroup == null)
            comboGroup = gameObject.AddComponent<CanvasGroup>();
        comboGroup.alpha = 1f;
        comboGroup.interactable = false;
        comboGroup.blocksRaycasts = false;

        active = true;
    }

    private void Update()
    {
        if (!active || judgement == null || player == null)
            return;

        int combo = judgement.Combo;
        int perfectCombo = judgement.PerfectCombo;
        float deltaTime = Time.unscaledDeltaTime;

        // 连击每增加一次就重新触发一次弹跳；跨越升阶阈值则换成猛烈跳。
        if (combo > lastCombo)
        {
            if (CrossesTier(lastCombo, combo))
                tierJumpElapsed = 0f;
            else
                bounceElapsed = 0f;
        }
        else if (combo < lastCombo && shownVisible && breakShakeElapsed < 0f)
        {
            // 连击断开：冻结当前数字，迅速抖动一下再淡出消失。
            // 仅在未抖动时采样基准位姿，避免抖动中途再次触发时采样到已旋转的临时值。
            breakShakeElapsed = 0f;
            bounceElapsed = -1f;
            tierJumpElapsed = -1f;
            transform.localScale = baseLocalScale;
            if (rectTransform != null)
                shakeBasePosition = rectTransform.anchoredPosition;
            shakeBaseRotation = transform.localRotation;
        }
        lastCombo = combo;

        // 断连抖动进行中：跳过常规显示逻辑，只推进抖动与淡出。
        if (breakShakeElapsed >= 0f)
        {
            UpdateBreakShake(deltaTime);
            return;
        }

        bool show = combo >= 3 &&
            player.IsRunning &&
            !player.IsPaused &&
            !player.IsRewinding;

        if (show != shownVisible ||
            combo != shownCombo ||
            perfectCombo != shownPerfectCombo)
        {
            shownVisible = show;
            shownCombo = combo;
            shownPerfectCombo = perfectCombo;
            ApplyVisuals(combo, perfectCombo, show);
        }

        UpdateScaleEffects(deltaTime);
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

    private void UpdateScaleEffects(float deltaTime)
    {
        if (tierJumpElapsed >= 0f)
        {
            tierJumpElapsed += deltaTime;
            float progress = Mathf.Clamp01(
                tierJumpElapsed / Mathf.Max(0.001f, tierJumpDuration));
            float curve = Mathf.Sin(progress * Mathf.PI);
            transform.localScale =
                baseLocalScale * (1f + tierJumpScale * curve);

            if (progress >= 1f)
            {
                tierJumpElapsed = -1f;
                transform.localScale = baseLocalScale;
            }
            return;
        }

        if (bounceElapsed >= 0f)
        {
            bounceElapsed += deltaTime;
            float progress = Mathf.Clamp01(
                bounceElapsed / Mathf.Max(0.001f, bounceDuration));
            float curve = Mathf.Sin(progress * Mathf.PI);
            transform.localScale =
                baseLocalScale * (1f + bounceScale * curve);

            if (progress >= 1f)
            {
                bounceElapsed = -1f;
                transform.localScale = baseLocalScale;
            }
            return;
        }

        transform.localScale = baseLocalScale;
    }

    private void UpdateBreakShake(float deltaTime)
    {
        breakShakeElapsed += deltaTime;
        float progress = Mathf.Clamp01(
            breakShakeElapsed / Mathf.Max(0.0001f, breakShakeDuration));

        float decay = 1f - progress;
        float angle = progress * Mathf.PI * 2f * breakShakeCycles;
        float offsetX = Mathf.Sin(angle) * breakShakeStrength * decay;
        float offsetY = Mathf.Cos(angle * 1.3f) *
            breakShakeStrength * 0.6f * decay;
        float rotation = Mathf.Sin(angle * 0.7f) *
            breakShakeRotation * decay;

        if (rectTransform != null)
            rectTransform.anchoredPosition =
                shakeBasePosition + new Vector2(offsetX, offsetY);
        transform.localRotation = shakeBaseRotation *
            Quaternion.Euler(0f, 0f, rotation);

        if (comboGroup != null)
        {
            float alpha = 1f;
            if (progress >= breakFadeStart)
            {
                float fadeRange = Mathf.Max(0.0001f, 1f - breakFadeStart);
                alpha = 1f - (progress - breakFadeStart) / fadeRange;
            }
            comboGroup.alpha = Mathf.Clamp01(alpha);
        }

        if (progress >= 1f)
        {
            breakShakeElapsed = -1f;
            if (rectTransform != null)
                rectTransform.anchoredPosition = shakeBasePosition;
            transform.localRotation = shakeBaseRotation;
            if (comboGroup != null)
                comboGroup.alpha = 1f;

            shownVisible = false;
            shownCombo = 0;
            shownPerfectCombo = 0;
            ApplyVisuals(0, 0, false);
        }
    }

    private bool CrossesTier(int from, int to)
    {
        for (int i = 0; i < tierThresholds.Length; i++)
        {
            int threshold = tierThresholds[i];
            if (threshold > from && threshold <= to)
                return true;
        }

        return false;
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
