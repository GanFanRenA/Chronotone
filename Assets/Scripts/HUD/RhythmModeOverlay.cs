using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 节奏模式（Rhythm Mode）的运行时叠加层：在屏幕下方居中显示一条滚动节奏条。
/// 判定线在最左（0ms，完美点击时刻），最右为「当前拍 + lookaheadBeats」；
/// 需要判定（非 auto）的节点按拍从右向左滚动，滚到判定线时即为其正拍。
/// 每次判定在判定线旁弹出「评分 + 延迟」：Perfect 金色、Great 蓝色、Bad/Miss 红色。
/// 纯显示层：不改变原游戏流程，读取 Player.SongTime 与 BasicJudgement 事件同步运行。
/// 由 ChartPlayer 在 Start 时自动创建，无需在场景手摆物体。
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

    // 显示尺寸（参考分辨率 1920×1080，CanvasScaler 负责缩放）。
    private const float BarWidth = 1000f;
    private const float BarHeight = 44f;
    private const float BarBottomOffset = 90f;
    private const float NodeDiameter = 26f;
    private const float JudgementLineWidth = 3f;
    private const float PopupFontSize = 26f;
    private const float PopupRise = 30f;
    private const float PopupDuration = 0.9f;
    private const int NotePoolSize = 48;
    private const int PopupPoolSize = 4;

    private static readonly Color BarColor =
        new Color(0f, 0f, 0f, 0.32f);
    private static readonly Color JudgementLineColor =
        new Color(1f, 0.96f, 0.9f, 0.95f);
    private static readonly Color PerfectColor =
        new Color(1f, 0.843f, 0f, 1f);
    private static readonly Color GreatColor =
        new Color(0.3f, 0.65f, 1f, 1f);
    private static readonly Color BadMissColor =
        new Color(1f, 0.18f, 0.16f, 1f);

    private static readonly Vector2 PopupStartPosition =
        new Vector2(12f, 6f);

    private ChartPlayer chartPlayer;
    private Player player;
    private BasicJudgement judgement;
    private BpmTimeline timeline;
    private float lookaheadBeats;
    private RhythmNote[] rhythmNotes = System.Array.Empty<RhythmNote>();
    private bool initialized;
    private bool subscribed;

    private Canvas canvas;
    private readonly List<NoteVisual> notePool = new List<NoteVisual>();
    private readonly List<Popup> popupPool = new List<Popup>();
    private int nextPopupIndex;

    private Sprite circleSprite;
    private Texture2D circleTexture;

    /// <summary>
    /// 在游玩时按 GameSettings 自动创建节奏条；未开启节奏模式或缺少必要组件时返回 null。
    /// </summary>
    public static RhythmModeOverlay Create(ChartPlayer chartPlayer)
    {
        if (chartPlayer == null)
            return null;

        GameSettingsSO settings = chartPlayer.GameSettings;
        if (settings == null || !settings.RhythmModeEnabled)
            return null;

        Player player = chartPlayer.ResolvePlayer();
        if (player == null)
            return null;

        BasicJudgement judgement = player.GetComponent<BasicJudgement>();
        BpmTimeline timeline = chartPlayer.BpmTimeline;
        IReadOnlyList<NodeData> nodes = chartPlayer.Nodes;
        if (timeline == null || nodes == null)
            return null;

        var root = new GameObject("Rhythm Mode Overlay");
        root.transform.SetParent(chartPlayer.transform, false);

        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        var overlay = root.AddComponent<RhythmModeOverlay>();
        overlay.Initialize(
            chartPlayer,
            player,
            judgement,
            timeline,
            nodes,
            settings.RhythmModeLookaheadBeats);
        overlay.BuildUI();
        return overlay;
    }

    private void Initialize(
        ChartPlayer chartPlayer,
        Player player,
        BasicJudgement judgement,
        BpmTimeline timeline,
        IReadOnlyList<NodeData> nodes,
        float lookaheadBeats)
    {
        this.chartPlayer = chartPlayer;
        this.player = player;
        this.judgement = judgement;
        this.timeline = timeline;
        this.lookaheadBeats = Mathf.Max(1f, lookaheadBeats);
        canvas = GetComponent<Canvas>();

        CollectRhythmNotes(nodes);

        if (judgement != null)
        {
            judgement.JudgementResolved += HandleJudgement;
            subscribed = true;
        }

        initialized = true;
    }

    /// <summary>只收集需要判定（非 auto）的节点，并沿用 NodeAppearanceSet 的动作配色。</summary>
    private void CollectRhythmNotes(IReadOnlyList<NodeData> nodes)
    {
        NodeAppearanceSet appearanceSet =
            chartPlayer != null ? chartPlayer.ResolveNodeAppearanceSet() : null;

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

    private void BuildUI()
    {
        // 条本体：屏幕下方居中。
        var barObject = new GameObject("Bar", typeof(RectTransform));
        barObject.transform.SetParent(transform, false);
        var barRect = barObject.transform as RectTransform;
        barRect.anchorMin = new Vector2(0.5f, 0f);
        barRect.anchorMax = new Vector2(0.5f, 0f);
        barRect.pivot = new Vector2(0.5f, 0f);
        barRect.anchoredPosition = new Vector2(0f, BarBottomOffset);
        barRect.sizeDelta = new Vector2(BarWidth, BarHeight);
        var barImage = barObject.AddComponent<Image>();
        barImage.color = BarColor;
        barImage.raycastTarget = false;

        // 节点容器：与条同宽高，节点在其内部按 x 定位（0 = 判定线，BarWidth = 右缘）。
        var notesObject = new GameObject("Notes", typeof(RectTransform));
        notesObject.transform.SetParent(barObject.transform, false);
        var notesRect = notesObject.transform as RectTransform;
        notesRect.anchorMin = Vector2.zero;
        notesRect.anchorMax = Vector2.one;
        notesRect.offsetMin = Vector2.zero;
        notesRect.offsetMax = Vector2.zero;

        // 判定线：条的最左缘。
        var lineObject = new GameObject(
            "JudgementLine",
            typeof(RectTransform));
        lineObject.transform.SetParent(barObject.transform, false);
        var lineRect = lineObject.transform as RectTransform;
        lineRect.anchorMin = new Vector2(0f, 0f);
        lineRect.anchorMax = new Vector2(0f, 1f);
        lineRect.pivot = new Vector2(0.5f, 0.5f);
        lineRect.sizeDelta = new Vector2(JudgementLineWidth, 0f);
        lineRect.anchoredPosition = Vector2.zero;
        var lineImage = lineObject.AddComponent<Image>();
        lineImage.color = JudgementLineColor;
        lineImage.raycastTarget = false;

        circleSprite = CreateCircleSprite();
        circleTexture = circleSprite != null
            ? circleSprite.texture
            : null;

        // 节点标记对象池。
        for (int i = 0; i < NotePoolSize; i++)
        {
            var noteObject = new GameObject(
                $"Note_{i:00}",
                typeof(RectTransform));
            noteObject.transform.SetParent(notesObject.transform, false);
            var noteRect = noteObject.transform as RectTransform;
            noteRect.anchorMin = new Vector2(0f, 0.5f);
            noteRect.anchorMax = new Vector2(0f, 0.5f);
            noteRect.pivot = new Vector2(0.5f, 0.5f);
            noteRect.sizeDelta = new Vector2(NodeDiameter, NodeDiameter);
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

        // 判定弹字对象池：挂在条的左上角，向上飘并淡出。
        TMP_FontAsset font = ResolveFont();
        for (int i = 0; i < PopupPoolSize; i++)
        {
            var popupObject = new GameObject(
                $"JudgementPopup_{i:00}",
                typeof(RectTransform),
                typeof(CanvasGroup));
            popupObject.transform.SetParent(barObject.transform, false);
            var popupRect = popupObject.transform as RectTransform;
            popupRect.anchorMin = new Vector2(0f, 1f);
            popupRect.anchorMax = new Vector2(0f, 1f);
            popupRect.pivot = new Vector2(0f, 0f);
            popupRect.anchoredPosition = PopupStartPosition;
            popupRect.sizeDelta = new Vector2(320f, 40f);

            var popupText =
                popupObject.AddComponent<TextMeshProUGUI>();
            if (font != null)
                popupText.font = font;
            popupText.fontSize = PopupFontSize;
            popupText.color = Color.white;
            popupText.alignment = TextAlignmentOptions.Left;
            popupText.enableWordWrapping = false;
            popupText.overflowMode = TextOverflowModes.Overflow;
            popupText.raycastTarget = false;
            popupText.outlineWidth = 0.25f;
            popupText.outlineColor = new Color(0f, 0f, 0f, 0.9f);

            var popupGroup = popupObject.GetComponent<CanvasGroup>();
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
        if (canvas != null)
            canvas.enabled = show;
        if (!show)
            return;

        float currentBeat =
            timeline.SecondsToBeat((float)player.SongTime);
        float rightBeat = currentBeat + lookaheadBeats;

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
            float x = fraction * BarWidth;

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
                color = PerfectColor;
                break;
            case JudgementGrade.Great:
                label = "Great";
                color = GreatColor;
                break;
            case JudgementGrade.Bad:
                label = "Bad";
                color = BadMissColor;
                break;
            default:
                label = "Miss";
                color = BadMissColor;
                break;
        }

        Popup popup = popupPool[nextPopupIndex];
        nextPopupIndex = (nextPopupIndex + 1) % popupPool.Count;

        popup.Text.text =
            $"{label} {FormatDelayMs(result.TimeDelta)}";
        popup.Text.color = color;
        popup.Age = 0f;
        popup.Active = true;
        popup.Rect.anchoredPosition = PopupStartPosition;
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
                popup.Age / PopupDuration);
            popup.CanvasGroup.alpha = 1f - progress;
            popup.Rect.anchoredPosition = new Vector2(
                PopupStartPosition.x,
                PopupStartPosition.y + PopupRise * progress);

            if (progress >= 1f)
            {
                popup.Active = false;
                popup.Root.SetActive(false);
            }
        }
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

    private static TMP_FontAsset ResolveFont()
    {
        TMP_Settings.LoadDefaultSettings();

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

        return TMP_Settings.instance != null
            ? TMP_Settings.defaultFontAsset
            : null;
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
