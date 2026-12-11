using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 节奏模式（Rhythm Mode）的运行时叠加层：屏幕下方居中的滚动节奏条。
/// 挂在 CanvasPrefab 的 RhythmMode 节点上，条本体（Bar）、判定线（JudgementLine）、
/// 节点容器（Notes）与判定弹字模板（Popup）都在 Prefab 里直接摆好、可拖拽调整布局。
/// 判定线在最左（0ms，完美点击时刻），最右为「当前拍 + lookaheadBeats」；
/// 需要判定（非 auto）的节点按拍从右向左滚动，滚到判定线时即为其正拍。
/// 每次判定在判定线旁弹出「评分 + 延迟」：Perfect 金、Great 蓝、Bad/Miss 红。
/// 纯显示层：不改变原游戏流程，读取 Player.SongTime 与 BasicJudgement 事件同步运行。
/// </summary>
[DisallowMultipleComponent]
public sealed class RhythmModeOverlay : MonoBehaviour
{
    private sealed class NoteVisual
    {
        public GameObject Root;
        public RectTransform Rect;
        public Image Image;

        public NoteVisual(GameObject root, RectTransform rect, Image image)
        {
            Root = root;
            Rect = rect;
            Image = image;
        }
    }

    private sealed class Popup
    {
        public GameObject Root;
        public RectTransform Rect;
        public TextMeshProUGUI Text;
        public CanvasGroup CanvasGroup;
        public float StartX;
        public float Age;
        public bool Active;

        public Popup(
            GameObject root,
            RectTransform rect,
            TextMeshProUGUI text,
            CanvasGroup canvasGroup)
        {
            Root = root;
            Rect = rect;
            Text = text;
            CanvasGroup = canvasGroup;
        }
    }

    private readonly struct RhythmNote
    {
        public RhythmNote(float beat, Color color)
        {
            Beat = beat;
            Color = color;
        }

        public float Beat { get; }
        public Color Color { get; }
    }

    [Header("Layout（可在 CanvasPrefab 里拖拽 Bar/Notes/JudgementLine/Popup 调整）")]
    [SerializeField, Min(1f)] private float nodeSize = 26f;
    [SerializeField, Min(0f)] private float popupRise = 30f;
    [SerializeField, Min(0.05f)] private float popupDuration = 0.9f;
    [SerializeField, Min(1)] private int notePoolSize = 48;
    [SerializeField, Min(1)] private int popupPoolSize = 4;

    [Header("Colors")]
    [SerializeField] private Color perfectColor =
        new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color greatColor =
        new Color(0.3f, 0.65f, 1f, 1f);
    [SerializeField] private Color badMissColor =
        new Color(1f, 0.18f, 0.16f, 1f);

    // Prefab 里的布局引用（按名字解析，见 ResolveLayout）。
    private RectTransform barRect;
    private RectTransform notesRect;
    private RectTransform judgementLineRect;
    private TextMeshProUGUI popupTemplate;
    private GameObject barObject;
    private Vector2 popupBasePosition;

    private Player player;
    private ChartPlayer chartPlayer;
    private BasicJudgement judgement;
    private BpmTimeline timeline;
    private float lookaheadBeats;
    private RhythmNote[] rhythmNotes = System.Array.Empty<RhythmNote>();
    private bool layoutResolved;
    private bool initialized;
    private bool subscribed;

    private readonly List<NoteVisual> notePool = new List<NoteVisual>();
    private readonly List<Popup> popupPool = new List<Popup>();
    private int nextPopupIndex;

    private Sprite circleSprite;
    private Texture2D circleTexture;

    private void Awake()
    {
        ResolveLayout();
    }

    private void Start()
    {
        if (!layoutResolved)
            return;

        if (!ResolveGame())
            return;

        GameSettingsSO settings = chartPlayer.GameSettings;
        if (settings == null || !settings.RhythmModeEnabled)
        {
            SetBarVisible(false);
            enabled = false;
            return;
        }

        lookaheadBeats = Mathf.Max(1f, settings.RhythmModeLookaheadBeats);
        CollectRhythmNotes();
        BuildPools();

        if (judgement != null)
        {
            judgement.JudgementResolved += HandleJudgement;
            subscribed = true;
        }

        initialized = true;
    }

    private void ResolveLayout()
    {
        Transform barTransform = transform.Find("Bar");
        if (barTransform == null)
        {
            Debug.LogError(
                "RhythmModeOverlay 找不到子物体 Bar（节奏条），" +
                "请确认 CanvasPrefab 的 RhythmMode 节点下保留了该层级。",
                this);
            enabled = false;
            return;
        }

        barRect = barTransform as RectTransform;
        barObject = barTransform.gameObject;

        Transform notesTransform = barTransform.Find("Notes");
        notesRect = notesTransform != null
            ? notesTransform as RectTransform
            : barRect;

        Transform lineTransform = barTransform.Find("JudgementLine");
        judgementLineRect = lineTransform != null
            ? lineTransform as RectTransform
            : null;

        Transform popupTransform = barTransform.Find("Popup");
        popupTemplate = popupTransform != null
            ? popupTransform.GetComponent<TextMeshProUGUI>()
            : null;
        popupBasePosition = popupTemplate != null
            ? popupTemplate.rectTransform.anchoredPosition
            : new Vector2(12f, 6f);

        layoutResolved = true;
    }

    private bool ResolveGame()
    {
        player = Object.FindFirstObjectByType<Player>();
        if (player == null)
        {
            Debug.LogWarning(
                "RhythmModeOverlay 未找到 Player，节奏条不会显示。",
                this);
            enabled = false;
            return false;
        }

        chartPlayer = player.chartPlayer != null
            ? player.chartPlayer
            : ChartPlayer.FindScenePlayer();
        if (chartPlayer == null ||
            chartPlayer.BpmTimeline == null ||
            chartPlayer.Nodes == null)
        {
            Debug.LogWarning(
                "RhythmModeOverlay 未找到可用的 ChartPlayer / BpmTimeline / Nodes，" +
                "节奏条不会显示。",
                this);
            enabled = false;
            return false;
        }

        judgement = player.GetComponent<BasicJudgement>();
        timeline = chartPlayer.BpmTimeline;
        return true;
    }

    /// <summary>只收集需要判定（非 auto）的节点，并沿用 NodeAppearanceSet 的动作配色。</summary>
    private void CollectRhythmNotes()
    {
        NodeAppearanceSet appearanceSet =
            chartPlayer.ResolveNodeAppearanceSet();
        IReadOnlyList<NodeData> nodes = chartPlayer.Nodes;

        var list = new List<RhythmNote>();
        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null || !node.IsManuallyTriggered)
                continue;

            Color color = Color.white;
            if (appearanceSet != null)
                appearanceSet.TryGetNodeColor(node.action, out color);
            color.a = 1f;

            list.Add(new RhythmNote(node.beat, color));
        }

        rhythmNotes = list.ToArray();
        System.Array.Sort(rhythmNotes, (a, b) =>
            a.Beat.CompareTo(b.Beat));
    }

    private void BuildPools()
    {
        circleSprite = CreateCircleSprite();
        circleTexture = circleSprite != null
            ? circleSprite.texture
            : null;

        for (int i = 0; i < notePoolSize; i++)
        {
            var noteObject = new GameObject(
                $"Note_{i:00}",
                typeof(RectTransform));
            noteObject.layer = gameObject.layer;
            var noteRect = noteObject.transform as RectTransform;
            noteRect.SetParent(notesRect, false);
            noteRect.anchorMin = new Vector2(0f, 0.5f);
            noteRect.anchorMax = new Vector2(0f, 0.5f);
            noteRect.pivot = new Vector2(0.5f, 0.5f);
            noteRect.sizeDelta = new Vector2(nodeSize, nodeSize);
            var noteImage = noteObject.AddComponent<Image>();
            if (circleSprite != null)
                noteImage.sprite = circleSprite;
            noteImage.type = Image.Type.Simple;
            noteImage.preserveAspect = true;
            noteImage.raycastTarget = false;
            noteObject.SetActive(false);
            notePool.Add(new NoteVisual(
                noteObject,
                noteRect,
                noteImage));
        }

        if (popupTemplate == null)
            return;

        Transform parent = popupTemplate.transform.parent;
        popupTemplate.gameObject.SetActive(false);
        for (int i = 0; i < popupPoolSize; i++)
        {
            var popupObject = Instantiate(
                popupTemplate.gameObject,
                parent,
                false);
            popupObject.name = $"JudgementPopup_{i:00}";

            var popupRect = popupObject.GetComponent<RectTransform>();
            var popupText = popupObject.GetComponent<TextMeshProUGUI>();
            var popupGroup = popupObject.GetComponent<CanvasGroup>();
            if (popupGroup == null)
                popupGroup = popupObject.AddComponent<CanvasGroup>();
            popupGroup.alpha = 0f;
            popupGroup.blocksRaycasts = false;
            popupGroup.interactable = false;
            popupObject.SetActive(false);

            popupPool.Add(new Popup(
                popupObject,
                popupRect,
                popupText,
                popupGroup));
        }
    }

    private void Update()
    {
        if (!initialized || player == null)
            return;

        bool show = player.IsRunning &&
            !player.IsPaused &&
            !player.IsRewinding;
        SetBarVisible(show);
        if (!show)
            return;

        float currentBeat =
            timeline.SecondsToBeat((float)player.SongTime);
        float rightBeat = currentBeat + lookaheadBeats;
        float laneLeft = LaneLeft;
        float laneWidth = LaneWidth;

        int firstIndex = LowerBound(currentBeat);
        int assigned = 0;
        for (int i = firstIndex;
             i < rhythmNotes.Length && assigned < notePool.Count;
             i++)
        {
            float beat = rhythmNotes[i].Beat;
            if (beat > rightBeat)
                break;

            // 0 = 判定线（当前拍），1 = 右缘（当前拍 + lookaheadBeats）。
            float fraction =
                (beat - currentBeat) / lookaheadBeats;
            float x = laneLeft + fraction * laneWidth;

            NoteVisual note = notePool[assigned++];
            note.Image.color = rhythmNotes[i].Color;
            note.Rect.anchoredPosition = new Vector2(x, 0f);
            note.Root.SetActive(true);
        }

        for (int i = assigned; i < notePool.Count; i++)
            notePool[i].Root.SetActive(false);

        UpdatePopups(Time.unscaledDeltaTime);
    }

    private int LowerBound(float beat)
    {
        int low = 0;
        int high = rhythmNotes.Length;
        while (low < high)
        {
            int middle = (low + high) >> 1;
            if (rhythmNotes[middle].Beat < beat)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    /// <summary>判定线（0ms）在条内（Bar 本地空间）的 X；无判定线时取条最左。</summary>
    private float LaneLeft =>
        judgementLineRect != null
            ? judgementLineRect.anchoredPosition.x
            : 0f;

    /// <summary>节点滚动区间宽度：判定线到 Notes 右缘。</summary>
    private float LaneWidth
    {
        get
        {
            float laneRight =
                notesRect != null && notesRect.rect.width > 0.0001f
                    ? notesRect.rect.width
                    : barRect.sizeDelta.x;
            return Mathf.Max(0.0001f, laneRight - LaneLeft);
        }
    }

    private void HandleJudgement(JudgementResult result)
    {
        if (!initialized || popupPool.Count == 0)
            return;

        string label;
        Color color;
        switch (result.Grade)
        {
            case JudgementGrade.Perfect:
                label = "Perfect";
                color = perfectColor;
                break;
            case JudgementGrade.Great:
                label = "Great";
                color = greatColor;
                break;
            case JudgementGrade.Bad:
                label = "Bad";
                color = badMissColor;
                break;
            default:
                label = "Miss";
                color = badMissColor;
                break;
        }

        Popup popup = popupPool[nextPopupIndex];
        nextPopupIndex = (nextPopupIndex + 1) % popupPool.Count;

        popup.Text.text =
            $"{label} {FormatDelayMs(result.TimeDelta)}";
        popup.Text.color = color;
        popup.StartX = LaneLeft + popupBasePosition.x;
        popup.Age = 0f;
        popup.Active = true;
        popup.Rect.anchoredPosition = new Vector2(
            popup.StartX,
            popupBasePosition.y);
        popup.CanvasGroup.alpha = 1f;
        popup.Root.SetActive(true);
    }

    private void UpdatePopups(float deltaTime)
    {
        for (int i = 0; i < popupPool.Count; i++)
        {
            Popup popup = popupPool[i];
            if (!popup.Active)
                continue;

            popup.Age += deltaTime;
            float progress = Mathf.Clamp01(
                popup.Age / Mathf.Max(0.05f, popupDuration));
            popup.CanvasGroup.alpha = 1f - progress;
            popup.Rect.anchoredPosition = new Vector2(
                popup.StartX,
                popupBasePosition.y + popupRise * progress);

            if (progress >= 1f)
            {
                popup.Active = false;
                popup.Root.SetActive(false);
            }
        }
    }

    private void SetBarVisible(bool visible)
    {
        if (barObject != null && barObject.activeSelf != visible)
            barObject.SetActive(visible);
    }

    private void OnDestroy()
    {
        if (subscribed && judgement != null)
            judgement.JudgementResolved -= HandleJudgement;
        subscribed = false;

        if (circleSprite != null)
        {
            Destroy(circleSprite);
            circleSprite = null;
        }

        if (circleTexture != null)
        {
            Destroy(circleTexture);
            circleTexture = null;
        }
    }

    private static string FormatDelayMs(double timeDelta)
    {
        int milliseconds =
            Mathf.RoundToInt((float)(timeDelta * 1000d));
        if (milliseconds > 0)
            return $"+{milliseconds}ms";
        if (milliseconds < 0)
            return $"{milliseconds}ms";
        return "0ms";
    }

    private static Sprite CreateCircleSprite()
    {
        const int size = 64;
        var texture = new Texture2D(
            size,
            size,
            TextureFormat.RGBA32,
            false)
        {
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        float center = (size - 1) * 0.5f;
        float radius = (size - 2) * 0.5f;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(
                    radius - distance + 0.5f);
                pixels[y * size + x] =
                    new Color(1f, 1f, 1f, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            64f);
    }
}
