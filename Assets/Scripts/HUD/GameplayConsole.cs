using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 游玩时的 HUD 指示器（“Console”）：把判定结果与死亡原因作为滚动日志流显示在 Canvas 上。
/// 新条目从最底部出现，旧条目上移，超过最大条数或超时后淡出消失。
/// 挂载到 Canvas 的 Console 上即可（也兼容挂在 ConsolePanel 上），运行时会自动生成单行文本条目。
/// 同时把 Perfect / Great / Bad·Miss / Total 累计写入同级的 ConsoleData 计数条。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayConsole : MonoBehaviour
{
    private enum EntryState
    {
        Idle,
        Visible,
        Fading
    }

    private sealed class Entry
    {
        public GameObject GameObject;
        public RectTransform RectTransform;
        public CanvasGroup CanvasGroup;
        public TextMeshProUGUI Text;
        public float TargetY;
        public float CurrentY;
        public float Age;
        public float Lifetime;
        public EntryState State;
    }

    [Header("References")]
    [SerializeField] private Player player;
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField] private RectTransform container;

    [Header("ConsoleData")]
    [Tooltip("ConsoleData 下的累计计数文本；留空时按名字自动查找。")]
    [SerializeField] private TextMeshProUGUI perfectCountText;
    [SerializeField] private TextMeshProUGUI greatCountText;
    [SerializeField] private TextMeshProUGUI badMissCountText;
    [SerializeField] private TextMeshProUGUI totalCountText;

    [Header("Layout")]
    [SerializeField, Min(0f)] private float rowHeight = 20f;
    [SerializeField, Min(1)] private int maxVisibleEntries = 6;
    [SerializeField, Min(0.1f)] private float entryLifetime = 3f;
    [SerializeField, Min(0.01f)] private float fadeDuration = 0.35f;
    [SerializeField, Min(0f)] private float fadeInDuration = 0.12f;
    [SerializeField, Min(0.1f)] private float shiftSmooth = 10f;
    [SerializeField, Min(4f)] private float fontSize = 16f;
    [SerializeField, Min(4f)] private float minFontSize = 10f;
    [SerializeField, Min(40f)] private float maxRowWidth = 320f;
    [Tooltip("文本左右留白，使文字右缘与 StatPanel 的 Time 数值对齐。")]
    [SerializeField, Min(0f)] private float textPadding = 4f;

    [Header("Colors")]
    [SerializeField] private Color perfectColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color greatColor = new Color(0.3f, 0.65f, 1f, 1f);
    [SerializeField] private Color badColor = new Color(1f, 0.18f, 0.16f, 1f);
    [SerializeField] private Color deathColor = new Color(1f, 0.3f, 0.26f, 1f);
    [SerializeField] private Color emptyColor = new Color(0.82f, 0.82f, 0.82f, 1f);
    [SerializeField] private Color detailColor = Color.white;
    [SerializeField] private Color entryBackgroundColor = new Color(0f, 0f, 0f, 0.35f);

    private BasicJudgement judgement;
    private readonly List<Entry> entries = new List<Entry>();
    private readonly Stack<Entry> pool = new Stack<Entry>();
    private readonly Dictionary<int, JudgementGrade> countedGrades =
        new Dictionary<int, JudgementGrade>();
    private bool subscribed;
    private Entry pendingEmptyEntry;
    private int perfectCount;
    private int greatCount;
    private int badMissCount;

    private void Awake()
    {
        if (container == null)
            container = transform as RectTransform;
    }

    private void Start()
    {
        if (container == null)
        {
            Debug.LogError(
                "GameplayConsole 需要挂在 UI 节点（RectTransform）上",
                this);
            return;
        }

        if (!GameSettingsSO.LoadDefault().ShowConsole)
        {
            enabled = false;
            return;
        }

        if (player == null)
            player = FindFirstObjectByType<Player>();

        if (player != null)
            judgement = player.GetComponent<BasicJudgement>();

        if (player == null || judgement == null)
        {
            Debug.LogWarning(
                "GameplayConsole 未找到 Player / BasicJudgement，指示器不会显示任何内容",
                this);
        }

        HideLegacyMockup();
        WarmUpTmp();
        PrewarmPool();
        ResolveCounterTexts();
        RefreshCounters();
        Subscribe();
    }

    private void OnDestroy()
    {
        Unsubscribe();
    }

    private void WarmUpTmp()
    {
        // 主动加载 TMP Settings，避免首个 TMP 文本在 Awake 中因 Settings 未加载而提前返回。
        TMP_Settings.LoadDefaultSettings();
        if (TMP_Settings.instance == null)
        {
            Debug.LogWarning(
                "GameplayConsole: TMP Settings 未加载。若条目无法显示，" +
                "请执行 Window > TextMeshPro > Import TMP Essential Resources。",
                this);
        }
    }

    private void PrewarmPool()
    {
        TMP_FontAsset font = ResolveFont();
        if (font == null)
        {
            Debug.LogError(
                "GameplayConsole: 找不到可用的 TMP 字体，无法创建指示器条目。" +
                "请检查 TMP Settings，或在 Inspector 的 Font Asset 字段指定字体。",
                this);
            return;
        }

        int count = Mathf.Max(1, maxVisibleEntries + 4);
        for (int i = 0; i < count; i++)
        {
            Entry entry = CreateEntry(font);
            if (entry == null)
                break;

            entry.State = EntryState.Idle;
            entry.GameObject.SetActive(false);
            pool.Push(entry);
        }
    }

    private void Subscribe()
    {
        if (subscribed)
            return;

        if (judgement != null)
        {
            judgement.JudgementResolved += HandleJudgement;
            judgement.EmptyPressed += HandleEmptyPress;
        }
        if (player != null)
            player.DeathOccurred += HandleDeath;

        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (judgement != null)
        {
            judgement.JudgementResolved -= HandleJudgement;
            judgement.EmptyPressed -= HandleEmptyPress;
        }
        if (player != null)
            player.DeathOccurred -= HandleDeath;

        subscribed = false;
    }

    private void HandleJudgement(JudgementResult result)
    {
        CountJudgement(result);

        if (result.Grade == JudgementGrade.Miss)
            return; // Miss 作为死亡原因显示，见 HandleDeath

        string label;
        Color color;
        switch (result.Grade)
        {
            case JudgementGrade.Perfect:
                label = "Perfect";
                color = perfectColor;
                break;
            case JudgementGrade.Great:
                label = result.TimeDelta < 0d ? "Early" : "Late";
                color = greatColor;
                break;
            default:
                label = result.TimeDelta < 0d ? "Too Early" : "Too Late";
                color = badColor;
                break;
        }

        ShowEntry(label, color, FormatDelayMs(result.TimeDelta));
    }

    /// <summary>
    /// 按节点累计判定计数：同一节点被回溯重判时先扣掉旧成绩，避免复活后重复累加。
    /// 脱轨产生的重复结算（NoteConsumed 为 false）不计入。
    /// </summary>
    private void CountJudgement(JudgementResult result)
    {
        if (!result.NoteConsumed || result.NoteIndex < 0)
            return;

        if (countedGrades.TryGetValue(
                result.NoteIndex,
                out JudgementGrade previous))
        {
            AddToCount(previous, -1);
        }

        countedGrades[result.NoteIndex] = result.Grade;
        AddToCount(result.Grade, 1);
        RefreshCounters();
    }

    private void AddToCount(JudgementGrade grade, int delta)
    {
        switch (grade)
        {
            case JudgementGrade.Perfect:
                perfectCount += delta;
                break;
            case JudgementGrade.Great:
                greatCount += delta;
                break;
            case JudgementGrade.Bad:
            case JudgementGrade.Miss:
                badMissCount += delta;
                break;
        }
    }

    private void RefreshCounters()
    {
        if (perfectCountText != null)
            perfectCountText.text = perfectCount.ToString();
        if (greatCountText != null)
            greatCountText.text = greatCount.ToString();
        if (badMissCountText != null)
            badMissCountText.text = badMissCount.ToString();
        if (totalCountText != null)
            totalCountText.text = countedGrades.Count.ToString();
    }

    /// <summary>
    /// 绑定同级 ConsoleData 的计数文本；ConsoleData 不存在时保持日志功能不变。
    /// </summary>
    private void ResolveCounterTexts()
    {
        Transform data = transform.Find("ConsoleData");
        if (data == null && transform.parent != null)
            data = transform.parent.Find("ConsoleData");
        if (data == null)
            return;

        if (perfectCountText == null)
            perfectCountText = FindCounterText(data, "Perfect");
        if (greatCountText == null)
            greatCountText = FindCounterText(data, "Great");
        if (badMissCountText == null)
            badMissCountText = FindCounterText(data, "Bad/Miss");
        if (totalCountText == null)
            totalCountText = FindCounterText(data, "Total");

        if (perfectCountText == null ||
            greatCountText == null ||
            badMissCountText == null ||
            totalCountText == null)
        {
            Debug.LogWarning(
                "GameplayConsole: ConsoleData 下缺少 Perfect / Great / " +
                "Bad/Miss / Total 文本，累计计数不会显示。",
                this);
        }
    }

    private static TextMeshProUGUI FindCounterText(
        Transform parent,
        string childName)
    {
        Transform child = parent.Find(childName);
        return child != null
            ? child.GetComponent<TextMeshProUGUI>()
            : null;
    }

    private void HandleDeath(DeathReason reason)
    {
        ShowEntry("Resynchronize", deathColor, DescribeDeath(reason));
    }

    /// <summary>
    /// 空按提示：连续空按不新增日志，而是在同一条上累加 *1、*2。
    /// </summary>
    private void HandleEmptyPress(int consecutiveCount)
    {
        int count = Mathf.Max(1, consecutiveCount);
        string detail = $"*{count}";

        bool startNew = count <= 1 ||
            pendingEmptyEntry == null ||
            pendingEmptyEntry.State != EntryState.Visible;

        if (startNew)
        {
            pendingEmptyEntry = ShowEntry("Empty", emptyColor, detail);
            return;
        }

        ApplyEntryText(pendingEmptyEntry, emptyColor, "Empty", detail);
        pendingEmptyEntry.Age = 0f;
    }

    private static string DescribeDeath(DeathReason reason)
    {
        return reason switch
        {
            DeathReason.Miss => "Miss",
            DeathReason.ClickTooFast => "Click Too Fast",
            DeathReason.ContinuousBad => "Continuous Bad",
            DeathReason.OutOfTrack => "Out of Track",
            _ => reason.ToString(),
        };
    }

    private static string FormatDelayMs(double timeDelta)
    {
        int milliseconds = Mathf.RoundToInt((float)(timeDelta * 1000d));
        if (milliseconds > 0)
            return $"+{milliseconds}ms";
        if (milliseconds < 0)
            return $"{milliseconds}ms";
        return "0ms";
    }

    private Entry ShowEntry(string label, Color labelColor, string detail)
    {
        Entry entry = AcquireEntry();
        if (entry == null)
            return null;

        ApplyEntryText(entry, labelColor, label, detail);
        entry.Text.color = detailColor;
        entry.CanvasGroup.alpha = fadeInDuration > 0f ? 0f : 1f;
        entry.Age = 0f;
        entry.Lifetime = entryLifetime;
        entry.State = EntryState.Visible;

        entries.Add(entry);
        RecomputeTargets();

        // 直接在底部行淡入，避免新条目从 ConsoleData 黑条下方穿过。
        entry.CurrentY = entry.TargetY;
        entry.RectTransform.anchoredPosition =
            new Vector2(0f, entry.CurrentY);
        return entry;
    }

    /// <summary>
    /// 写入条目文本：超长内容按行宽等比缩小字号，保证文字完整落在 Console 区域内。
    /// </summary>
    private void ApplyEntryText(
        Entry entry,
        Color labelColor,
        string label,
        string detail)
    {
        entry.Text.text =
            $"{ToColorTag(labelColor)}{label}</color> {detail}";
        entry.Text.fontSize = fontSize;

        float available = Mathf.Max(
            minFontSize,
            RowWidth - textPadding * 2f);
        float preferred = entry.Text.GetPreferredValues().x;
        if (preferred > available && preferred > 0.001f)
        {
            entry.Text.fontSize = Mathf.Max(
                minFontSize,
                fontSize * available / preferred);
        }
    }

    /// <summary>条目行宽：优先跟随容器宽度，取不到时退回 Inspector 值。</summary>
    private float RowWidth
    {
        get
        {
            if (container == null)
                return maxRowWidth;

            float width = container.rect.width;
            return width > 1f ? width : maxRowWidth;
        }
    }

    private void Update()
    {
        if (entries.Count == 0)
            return;

        float deltaTime = Time.unscaledDeltaTime;
        bool removedAny = false;

        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry entry = entries[i];
            entry.Age += deltaTime;

            if (entry.State == EntryState.Visible &&
                entry.Age >= entry.Lifetime)
            {
                entry.State = EntryState.Fading;
            }

            if (entry.State == EntryState.Visible &&
                entry.CanvasGroup.alpha < 1f)
            {
                entry.CanvasGroup.alpha = Mathf.MoveTowards(
                    entry.CanvasGroup.alpha,
                    1f,
                    deltaTime / Mathf.Max(0.0001f, fadeInDuration));
            }

            if (entry.State == EntryState.Fading)
            {
                entry.CanvasGroup.alpha = Mathf.MoveTowards(
                    entry.CanvasGroup.alpha,
                    0f,
                    deltaTime / Mathf.Max(0.0001f, fadeDuration));

                if (entry.CanvasGroup.alpha <= 0f)
                {
                    entries.RemoveAt(i);
                    ReleaseEntry(entry);
                    removedAny = true;
                    continue;
                }
            }

            entry.CurrentY = Mathf.Lerp(
                entry.CurrentY,
                entry.TargetY,
                1f - Mathf.Exp(-shiftSmooth * deltaTime));
            entry.RectTransform.anchoredPosition =
                new Vector2(0f, entry.CurrentY);
        }

        if (removedAny)
            RecomputeTargets();
    }

    private void RecomputeTargets()
    {
        int count = entries.Count;
        for (int i = 0; i < count; i++)
            entries[i].TargetY = (count - 1 - i) * rowHeight;

        // 超过最大可见条数的旧条目（最靠上）立即进入淡出。
        int overflow = count - maxVisibleEntries;
        for (int i = 0; i < count && i < overflow; i++)
        {
            if (entries[i].State == EntryState.Visible)
                entries[i].State = EntryState.Fading;
        }
    }

    private Entry AcquireEntry()
    {
        Entry entry;
        if (pool.Count > 0)
        {
            entry = pool.Pop();
            entry.GameObject.SetActive(true);
            return entry;
        }

        TMP_FontAsset font = ResolveFont();
        if (font == null)
            return null;

        return CreateEntry(font);
    }

    private void ReleaseEntry(Entry entry)
    {
        if (pendingEmptyEntry == entry)
            pendingEmptyEntry = null;

        entry.State = EntryState.Idle;
        entry.GameObject.SetActive(false);
        pool.Push(entry);
    }

    private Entry CreateEntry(TMP_FontAsset font)
    {
        var entryObject = new GameObject(
            "ConsoleEntry",
            typeof(RectTransform),
            typeof(CanvasGroup));
        entryObject.layer = gameObject.layer;

        RectTransform rectTransform = entryObject.transform as RectTransform;
        rectTransform.SetParent(container, false);
        rectTransform.anchorMin = new Vector2(1f, 0f);
        rectTransform.anchorMax = new Vector2(1f, 0f);
        rectTransform.pivot = new Vector2(1f, 0f);
        rectTransform.sizeDelta = new Vector2(RowWidth, rowHeight);

        // 同一个 GameObject 只能挂一个 Graphic，背景与文本各用一个子物体。
        var backgroundObject = new GameObject(
            "Background",
            typeof(RectTransform));
        backgroundObject.layer = gameObject.layer;
        RectTransform backgroundRect =
            backgroundObject.transform as RectTransform;
        backgroundRect.SetParent(entryObject.transform, false);
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.offsetMin = Vector2.zero;
        backgroundRect.offsetMax = Vector2.zero;
        Image background = backgroundObject.AddComponent<Image>();
        background.color = entryBackgroundColor;
        background.raycastTarget = false;

        var textObject = new GameObject(
            "Text",
            typeof(RectTransform));
        textObject.layer = gameObject.layer;
        RectTransform textRect = textObject.transform as RectTransform;
        textRect.SetParent(entryObject.transform, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(textPadding, 0f);
        textRect.offsetMax = new Vector2(-textPadding, 0f);

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (text == null)
        {
            Debug.LogError("GameplayConsole: 创建 TextMeshProUGUI 失败。", this);
            Destroy(entryObject);
            return null;
        }

        text.font = font;
        text.fontSize = fontSize;
        text.color = detailColor;
        text.alignment = TextAlignmentOptions.Right;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;

        CanvasGroup canvasGroup = entryObject.GetComponent<CanvasGroup>();
        canvasGroup.blocksRaycasts = false;
        canvasGroup.interactable = false;
        canvasGroup.alpha = 0f;

        return new Entry
        {
            GameObject = entryObject,
            RectTransform = rectTransform,
            CanvasGroup = canvasGroup,
            Text = text,
            State = EntryState.Idle,
        };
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

        if (TMP_Settings.instance == null)
            return null;

        return TMP_Settings.defaultFontAsset;
    }

    private void HideLegacyMockup()
    {
        Transform mockup = container != null
            ? container.Find("Message")
            : null;
        if (mockup != null)
            mockup.gameObject.SetActive(false);
    }

    private static string ToColorTag(Color color)
    {
        return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>";
    }
}
