using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 游玩时的 HUD 指示器（“Console”）：把判定结果与死亡原因作为滚动日志流显示在 Canvas 上。
/// 新条目从最底部出现，旧条目上移，超过最大条数或超时后淡出消失。
/// 挂载到 Canvas 的 ConsolePanel 上即可：会自动隐藏旧的 Message 模拟行，并生成单行文本条目。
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

    [Header("Layout")]
    [SerializeField, Min(0f)] private float rowHeight = 20f;
    [SerializeField, Min(1)] private int maxVisibleEntries = 6;
    [SerializeField, Min(0.1f)] private float entryLifetime = 3f;
    [SerializeField, Min(0.01f)] private float fadeDuration = 0.35f;
    [SerializeField, Min(0.1f)] private float shiftSmooth = 10f;
    [SerializeField, Min(4f)] private float fontSize = 16f;
    [SerializeField, Min(40f)] private float maxRowWidth = 320f;

    [Header("Colors")]
    [SerializeField] private Color perfectColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color greatColor = new Color(0.3f, 0.65f, 1f, 1f);
    [SerializeField] private Color badColor = new Color(1f, 0.18f, 0.16f, 1f);
    [SerializeField] private Color deathColor = new Color(1f, 0.3f, 0.26f, 1f);
    [SerializeField] private Color detailColor = Color.white;
    [SerializeField] private Color entryBackgroundColor = new Color(0f, 0f, 0f, 0.35f);

    private BasicJudgement judgement;
    private readonly List<Entry> entries = new List<Entry>();
    private readonly Stack<Entry> pool = new Stack<Entry>();
    private bool subscribed;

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
        Subscribe();
    }

    private void OnDestroy()
    {
        Unsubscribe();
    }

    private void Subscribe()
    {
        if (subscribed)
            return;

        if (judgement != null)
            judgement.JudgementResolved += HandleJudgement;
        if (player != null)
            player.DeathOccurred += HandleDeath;

        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (judgement != null)
            judgement.JudgementResolved -= HandleJudgement;
        if (player != null)
            player.DeathOccurred -= HandleDeath;

        subscribed = false;
    }

    private void HandleJudgement(JudgementResult result)
    {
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

    private void HandleDeath(DeathReason reason)
    {
        ShowEntry("Resynchronize", deathColor, DescribeDeath(reason));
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

    private void ShowEntry(string label, Color labelColor, string detail)
    {
        Entry entry = AcquireEntry();
        entry.Text.text =
            $"{ToColorTag(labelColor)}{label}</color> {detail}";
        entry.Text.color = detailColor;
        entry.CanvasGroup.alpha = 1f;
        entry.Age = 0f;
        entry.Lifetime = entryLifetime;
        entry.State = EntryState.Visible;

        entries.Add(entry);
        RecomputeTargets();

        // 新条目从底部（一格之下）升起，营造“从最底下出现”的效果。
        entry.CurrentY = entry.TargetY - rowHeight;
        entry.RectTransform.anchoredPosition =
            new Vector2(0f, entry.CurrentY);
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
        }
        else
        {
            entry = CreateEntry();
        }

        return entry;
    }

    private void ReleaseEntry(Entry entry)
    {
        entry.State = EntryState.Idle;
        entry.GameObject.SetActive(false);
        pool.Push(entry);
    }

    private Entry CreateEntry()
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
        rectTransform.sizeDelta = new Vector2(maxRowWidth, rowHeight);

        Image background = entryObject.AddComponent<Image>();
        background.color = entryBackgroundColor;
        background.raycastTarget = false;
        background.rectTransform.anchorMin = Vector2.zero;
        background.rectTransform.anchorMax = Vector2.one;
        background.rectTransform.offsetMin = Vector2.zero;
        background.rectTransform.offsetMax = Vector2.zero;

        TextMeshProUGUI text = entryObject.AddComponent<TextMeshProUGUI>();
        text.font = ResolveFont();
        text.fontSize = fontSize;
        text.color = detailColor;
        text.alignment = TextAlignmentOptions.Right;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;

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

        TextMeshProUGUI sample = container != null
            ? container.GetComponentInChildren<TextMeshProUGUI>(true)
            : null;
        if (sample != null && sample.font != null)
            return sample.font;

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
