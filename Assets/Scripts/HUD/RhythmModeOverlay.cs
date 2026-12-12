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
/// 判定线旁有一个常驻文字，始终显示最新评价（Perfect / Early·Late / Too Early·Too Late /
/// Miss / Empty 空打），连续相同评价原地刷新为「评价*N」，不显示毫秒延迟。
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
    [SerializeField, Min(1)] private int notePoolSize = 48;

    [Header("Colors")]
    [SerializeField] private Color perfectColor =
        new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color greatColor =
        new Color(0.3f, 0.65f, 1f, 1f);
    [SerializeField] private Color badMissColor =
        new Color(1f, 0.18f, 0.16f, 1f);
    [SerializeField] private Color emptyColor =
        new Color(0.82f, 0.82f, 0.82f, 1f);

    // Prefab 里的布局引用（按名字解析，见 ResolveLayout）。
    private RectTransform barRect;
    private RectTransform notesRect;
    private RectTransform judgementLineRect;
    private TextMeshProUGUI popupTemplate;
    private GameObject barObject;

    private Player player;
    private ChartPlayer chartPlayer;
    private BasicJudgement judgement;
    private BpmTimeline timeline;
    private float lookaheadBeats;
    private RhythmNote[] rhythmNotes = System.Array.Empty<RhythmNote>();
    private bool layoutResolved;
    private bool initialized;
    private bool subscribed;
    private bool subscribedDeath;

    private readonly List<NoteVisual> notePool = new List<NoteVisual>();
    private TextMeshProUGUI judgementText;
    private string currentLabel;
    private int consecutiveSameCount;
    private bool resetJudgementPending;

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
            judgement.EmptyPressed += HandleEmptyPress;
            subscribed = true;
        }

        if (player != null)
        {
            player.DeathOccurred += HandleDeath;
            subscribedDeath = true;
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

        var judgementObject = Instantiate(
            popupTemplate.gameObject,
            parent,
            false);
        judgementObject.name = "JudgementText";
        judgementText = judgementObject.GetComponent<TextMeshProUGUI>();
        if (judgementText != null)
        {
            judgementText.raycastTarget = false;
            judgementText.gameObject.SetActive(false);
        }
    }

    private void Update()
    {
        if (!initialized || player == null)
            return;

        bool show = player.IsRunning &&
            !player.IsPaused &&
            !player.IsRewinding;

        if (resetJudgementPending)
        {
            ResetJudgementText();
            resetJudgementPending = false;
        }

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
        if (!initialized)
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
                label = result.TimeDelta < 0d ? "Early" : "Late";
                color = greatColor;
                break;
            case JudgementGrade.Bad:
                label = result.TimeDelta < 0d ? "Too Early" : "Too Late";
                color = badMissColor;
                break;
            default:
                label = "Miss";
                color = badMissColor;
                break;
        }

        ShowJudgementText(label, color);
    }

    private void HandleEmptyPress(int consecutiveCount)
    {
        if (!initialized)
            return;

        ShowJudgementText("Empty", emptyColor);
    }

    private void HandleDeath(DeathReason reason)
    {
        // 死亡回溯会重放同一段：标记在下一帧清空常驻文字与连续计数，
        // 避免「死亡前 Perfect*3 + 重生后 Perfect」被误累加为 Perfect*4。
        resetJudgementPending = true;
    }

    /// <summary>常驻判定文字：原地显示最新评价，连续相同评价累加为「评价*N」。</summary>
    private void ShowJudgementText(string label, Color color)
    {
        if (judgementText == null)
            return;

        if (label == currentLabel)
            consecutiveSameCount++;
        else
        {
            currentLabel = label;
            consecutiveSameCount = 1;
        }

        judgementText.text = consecutiveSameCount > 1
            ? $"{label}*{consecutiveSameCount}"
            : label;
        judgementText.color = color;
        judgementText.gameObject.SetActive(true);
    }

    private void ResetJudgementText()
    {
        currentLabel = null;
        consecutiveSameCount = 0;
        if (judgementText != null)
            judgementText.gameObject.SetActive(false);
    }

    private void SetBarVisible(bool visible)
    {
        if (barObject != null && barObject.activeSelf != visible)
            barObject.SetActive(visible);
    }

    private void OnDestroy()
    {
        if (subscribed && judgement != null)
        {
            judgement.JudgementResolved -= HandleJudgement;
            judgement.EmptyPressed -= HandleEmptyPress;
        }
        subscribed = false;

        if (subscribedDeath && player != null)
            player.DeathOccurred -= HandleDeath;
        subscribedDeath = false;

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
