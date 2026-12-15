using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[System.Serializable]
public struct NodeClipboardEntry
{
    public float beat;
    public int order;
    public NodeAction action;
    public NodeGravity gravity;
    public bool auto;
    public bool visible;
    public NodeTapMode tapMode;
    public float strength;
    public float positionY;
}

[System.Serializable]
public struct VfxClipboardEntry
{
    public float beat;
    public StageVfxEventKind kind;
    public float durationBeats;
    public float strength;
    public float frequency;
    public float positionX;
    public float positionY;
    public float enterSeconds;
    public float leaveSeconds;
    public float rotationAngle;
    public bool counterClockwise;
    public float rotationDuration;
    public float orthographicSize;
}

public partial class ChartTimelineWindow : EditorWindow
{
    [SerializeField] private ChartPlayer targetPlayer;
    [SerializeField] private float pixelsPerBeat = 60f;
    [SerializeField] private float scrollBeat;
    [SerializeField] private float snap = 0.25f;
    [SerializeField] private float playheadBeat;
    [SerializeField] private float playStartBeat;
    [SerializeField] private float loopEndBeat;
    [SerializeField] private bool loopEnabled;
    [SerializeField] private List<NodeClipboardEntry> clipboardNodes = new List<NodeClipboardEntry>();
    [SerializeField] private float playbackSpeed = 1f;
    [SerializeField] private NodeMarker nodePrefab;
    [SerializeField] private bool previewEnabled;
    [SerializeField] private bool showCameraFraming;
    [SerializeField] private bool singleNoteMode;
    [SerializeField] private bool nodePlayJudgementSound = true;
    [SerializeField] private bool showTrackLine = true;
    [SerializeField] private bool showRuler;

    private const float BaseToolbarHeight = 54f;
    private const float RulerHeight = 32f;
    private const float BakeBannerHeight = 22f;
    private const double BakeStatusRefreshSeconds = 0.5;

    /// <summary>工具栏高度：需要显示烘焙提示时多一行。</summary>
    private float ToolbarHeight =>
        BaseToolbarHeight + (ShowBakeBanner ? BakeBannerHeight : 0f);
    private const float ScrollbarHeight = 16f;
    private const float MinPixelsPerBeat = 4f;
    private const float MaxPixelsPerBeat = 400f;
    private const float EdgeScrollZone = 40f;
    private const float EdgeScrollSpeed = 600f;
    private const float RedAxisLeftInsetPixels = 24f;
    private const string NodePrefabPath = "Assets/Prefabs/Node.prefab";
    private const float PlaybackLeadTime = 0.1f;
    private const string ClickSoundPath = "Assets/Audio/TimeLineChart/AudioClickSound.ogg";
    private const float ClickTriggerEpsilon = 0.0001f;
    private const float ClickScheduleLookaheadSeconds = 2f;
    private const float ClickPastGraceSeconds = 0.05f;
    private const int ClickSourcePoolSize = 8;
    private const float ClickSourceReleaseMargin = 0.05f;
    private const int MinSnapDivisions = 1;
    private const int MaxSnapDivisions = 32;
    private static readonly GUIContent OffsetLabel =
        new GUIContent("铺面偏移", "铺面偏移，单位是毫秒；每个谱面单独设置。正值让谱面整体晚于音乐。");
    private static readonly GUIContent PlaybackSpeedLabel =
        new GUIContent("倍速", "只调整时间轴试听速度，不改变游戏运行速度。可选 1 / 0.75 / 0.5 / 0.25 / 0.125。");

    private readonly List<NodeMarker> selection = new List<NodeMarker>();
    private readonly HashSet<NodeMarker> selectionLookup = new HashSet<NodeMarker>();
    private readonly List<NodeMarker> boxSelectionBase = new List<NodeMarker>();
    private NodeMarker[] cachedMarkers = System.Array.Empty<NodeMarker>();
    private Transform cachedMarkerRoot;
    private bool markersDirty = true;
    private bool windowVisible = true;

    private Dictionary<NodeMarker, float> dragStartBeats;
    private float dragMouseStartBeat;
    private float dragMinBeat;
    private bool draggingNodes;

    private bool pendingClick;
    private Vector2 pendingStart;
    private Vector2 boxCurrent;
    private float pendingStartBeat;
    private float boxCurrentBeat;
    private bool boxSelecting;

    private double lastEdgeScrollTime;

    private bool playing;
    private bool playbackUsesAudio;
    private double playStartDspTime;
    private float playbackAnchorBeat;
    private AudioSource previewSource;
    private AudioClip clickClip;
    private readonly List<AudioSource> clickSources = new List<AudioSource>();
    private readonly List<double> clickSourceFreeAt = new List<double>();
    private double clickAnchorDspTime;
    private float clickAnchorPosition;
    private float scheduledClickBeat;
    private bool clickClipInfoLogged;
    private bool previewClickDiagnosticLogged;
    private bool previewClickScheduledLogged;

    private float MinScrollBeat =>
        -RedAxisLeftInsetPixels / pixelsPerBeat;

    // 烘焙状态：只用于在工具栏显示「当前铺面烘焙过期」，不做运行时校验。
    private BakedDataStatus bakeStatus;
    private ChartPlayer bakeStatusOwner;
    private double bakeStatusCheckedAt = double.NegativeInfinity;
    private static GUIStyle bakeWarningStyle;

    private bool ShowBakeBanner =>
        targetPlayer != null &&
        bakeStatus.NeedsAttention &&
        !EditorApplication.isPlayingOrWillChangePlaymode;

    private static GUIStyle BakeWarningStyle
    {
        get
        {
            if (bakeWarningStyle == null)
            {
                bakeWarningStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    clipping = TextClipping.Clip
                };
                bakeWarningStyle.normal.textColor =
                    new Color(1f, 0.72f, 0.25f);
            }

            return bakeWarningStyle;
        }
    }

    /// <summary>吸附的分母 N：每个 beat 分成 N 份，步长 = 1/N；范围 1..32。</summary>
    private int SnapDivisions
    {
        get => Mathf.Clamp(
            Mathf.RoundToInt(1f / snap),
            MinSnapDivisions,
            MaxSnapDivisions);
        set => snap = 1f / Mathf.Clamp(
            value, MinSnapDivisions, MaxSnapDivisions);
    }

    [MenuItem("Window/Rhythm/Chart Timeline")]
    public static void Open() => GetWindow<ChartTimelineWindow>("Chart Timeline");

    private void OnEnable()
    {
        titleContent = new GUIContent("Chart Timeline");
        minSize = new Vector2(400, 280);
        // 吸附不再提供「关」；把旧版保存的 0 迁移为按整拍吸附（N=1）。
        if (snap <= 0f)
            snap = 1f;
        NodeAppearanceSet.Changed -= OnNodeAppearanceChanged;
        NodeAppearanceSet.Changed += OnNodeAppearanceChanged;
        NodeMarker.EditorChanged -= OnNodeMarkerChanged;
        NodeMarker.EditorChanged += OnNodeMarkerChanged;
        StageFlyAnimation.EditorChanged -= InvalidateAnimationEvents;
        StageFlyAnimation.EditorChanged += InvalidateAnimationEvents;
        StageDisplayAnimation.EditorChanged -= InvalidateAnimationEvents;
        StageDisplayAnimation.EditorChanged += InvalidateAnimationEvents;
        ChartPlayer.BakedDataChanged -= OnBakedDataChanged;
        ChartPlayer.BakedDataChanged += OnBakedDataChanged;
        if (nodePrefab == null)
            nodePrefab = AssetDatabase.LoadAssetAtPath<NodeMarker>(NodePrefabPath);
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
        EditorApplication.hierarchyChanged += OnHierarchyChanged;
        Undo.undoRedoPerformed -= OnUndoRedoPerformed;
        Undo.undoRedoPerformed += OnUndoRedoPerformed;
        Undo.postprocessModifications -= OnPostprocessModifications;
        Undo.postprocessModifications += OnPostprocessModifications;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        SceneView.duringSceneGui -= DrawTrajectoryPreview;
        SceneView.duringSceneGui += DrawTrajectoryPreview;
        SceneView.duringSceneGui -= DrawTrackLine;
        SceneView.duringSceneGui += DrawTrackLine;
        SceneView.duringSceneGui -= DrawCameraFraming;
        SceneView.duringSceneGui += DrawCameraFraming;
        SceneView.duringSceneGui -= HandleCameraLockDrag;
        SceneView.duringSceneGui += HandleCameraLockDrag;
        SceneView.duringSceneGui -= DrawNodeRuler;
        SceneView.duringSceneGui += DrawNodeRuler;
        windowVisible = true;
        InvalidateMarkerCache();
        EnsurePreviewSource();
        PreparePreviewClip();
        PrepareClickSound();
    }

    private void OnDisable()
    {
        NodeAppearanceSet.Changed -= OnNodeAppearanceChanged;
        NodeMarker.EditorChanged -= OnNodeMarkerChanged;
        StageFlyAnimation.EditorChanged -= InvalidateAnimationEvents;
        StageDisplayAnimation.EditorChanged -= InvalidateAnimationEvents;
        ChartPlayer.BakedDataChanged -= OnBakedDataChanged;
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
        Undo.undoRedoPerformed -= OnUndoRedoPerformed;
        Undo.postprocessModifications -= OnPostprocessModifications;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        SceneView.duringSceneGui -= DrawTrajectoryPreview;
        SceneView.duringSceneGui -= DrawTrackLine;
        SceneView.duringSceneGui -= DrawCameraFraming;
        SceneView.duringSceneGui -= HandleCameraLockDrag;
        SceneView.duringSceneGui -= DrawNodeRuler;
        StopPlayback();
        DisposeAnimationMoveTargets();
        if (previewSource != null && previewSource.gameObject != null)
            DestroyImmediate(previewSource.gameObject);
        previewSource = null;
        foreach (AudioSource source in clickSources)
        {
            if (source != null && source.gameObject != null)
                DestroyImmediate(source.gameObject);
        }
        clickSources.Clear();
        clickSourceFreeAt.Clear();
    }

    private void OnNodeAppearanceChanged(NodeAppearanceSet appearanceSet)
    {
        InvalidateMarkers();
    }

    private void OnNodeMarkerChanged(NodeMarker marker)
    {
        if (marker == null)
            return;

        InvalidateMarkers();
        InvalidateBakeStatus();
    }

    private void OnBecameVisible()
    {
        windowVisible = true;
        InvalidateMarkerCache();
        InvalidateBakeStatus();
    }

    private void OnBecameInvisible()
    {
        windowVisible = false;
        if (draggingNodes && targetPlayer != null)
            targetPlayer.EndPositionUpdateBatch(GetEarliestSelectedBeat());
        draggingNodes = false;
        dragStartBeats = null;
        pendingClick = false;
        boxSelecting = false;
        boxSelectionBase.Clear();
        CancelAnimationDrag();
        vfxBoxPending = false;
        vfxBoxSelecting = false;
        vfxBoxBase.Clear();
    }

    /// <summary>
    /// 节流刷新烘焙状态：编辑节点 / BPM / 物理参数后，最多 0.5 秒反映到工具栏。
    /// 这里只做比对与提示，不做运行时校验、不写日志。
    /// </summary>
    private void RefreshBakeStatus()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            // Play 模式下不做校验，也不显示提示；退出 Play 时由状态回调重新计算。
            bakeStatus = default;
            bakeStatusOwner = targetPlayer;
            bakeStatusCheckedAt = double.PositiveInfinity;
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        if (bakeStatusOwner == targetPlayer &&
            now - bakeStatusCheckedAt < BakeStatusRefreshSeconds)
        {
            return;
        }

        bakeStatusOwner = targetPlayer;
        bakeStatusCheckedAt = now;
        bakeStatus = targetPlayer != null
            ? targetPlayer.InspectBakedData()
            : default;
    }

    private void InvalidateBakeStatus()
    {
        bakeStatusCheckedAt = double.NegativeInfinity;
    }

    /// <summary>Bake / 清空 / 迁移烘焙数据后立即重算，不用等 0.5 秒的节流。</summary>
    private void OnBakedDataChanged(ChartPlayer player)
    {
        InvalidateBakeStatus();
        Repaint();
    }

    private string BuildBakeBannerText()
    {
        if (bakeStatus.Has(BakedDataIssue.MissingData))
        {
            if (targetPlayer != null && targetPlayer.BakedData != null)
            {
                return "当前铺面烘焙产物不可用（被阻挡或模拟未完成）：请重新 Bake Stage";
            }

            bool playtest = targetPlayer != null && targetPlayer.NoBakePlaytest;
            return playtest
                ? "当前铺面尚未烘焙（已勾选免烘焙试玩，可先试玩；正式运行前请 Bake Stage）"
                : "当前铺面尚未烘焙：进入 Play 前请点击 Bake Stage";
        }

        if (bakeStatus.Has(BakedDataIssue.LegacySignature))
        {
            return "当前铺面烘焙产物为旧版（无签名）：建议重新 Bake Stage 以启用过期校验";
        }

        return $"当前铺面烘焙过期：{bakeStatus.Describe()}" +
               "（运行时仍使用旧产物，请重新 Bake Stage）";
    }

    private void DrawBakeBanner()
    {
        if (!ShowBakeBanner)
            return;

        GUILayout.BeginHorizontal(EditorStyles.toolbar);
        GUILayout.Label(
            new GUIContent("\u25B2 " + BuildBakeBannerText()),
            BakeWarningStyle);
        GUILayout.EndHorizontal();
    }

    private void OnGUI()
    {
        if (HandleKeyboardShortcuts(Event.current))
            return;

        RefreshBakeStatus();
        DrawToolbar();

        if (targetPlayer == null)
        {
            StopPlayback();
            EditorGUILayout.HelpBox("请在上方选择 ChartPlayer", MessageType.Info);
            return;
        }

        NodeMarker[] markers = GetMarkers();
        List<StageAnimationEvent> animationEvents = GetAnimationEvents();
        List<StageVfxEvent> vfxEvents = GetVfxEvents();
        ValidateVfxSelection();
        ValidateBpmSelection();

        float detailHeight = GetDetailPanelHeight();
        ResolveLaneHeights(detailHeight, out float waveformHeight, out float nodeHeight, out float vfxHeight, out float animationHeight);

        float contentTop = ToolbarHeight + RulerHeight;

        Rect rulerRect = new Rect(0, ToolbarHeight, position.width, RulerHeight);

        Rect waveformRect = new Rect(0, contentTop, position.width, waveformHeight);
        contentTop += waveformHeight;

        Rect previewRect = new Rect(0, contentTop, position.width, PreviewLaneVisibleHeight);
        contentTop += previewRect.height;

        Rect trackRect = new Rect(0, contentTop, position.width, nodeHeight);
        contentTop += nodeHeight;

        Rect vfxRect = new Rect(0, contentTop, position.width, vfxHeight);
        contentTop += vfxHeight;

        Rect animationRect = new Rect(0, contentTop, position.width, animationHeight);
        contentTop += animationHeight;

        Rect scrollRect = new Rect(0, contentTop, position.width, ScrollbarHeight);
        Rect detailRect = new Rect(0, contentTop + ScrollbarHeight, position.width, detailHeight);

        UpdatePlayheadIfPlaying();

        DrawRuler(rulerRect);
        DrawWaveformLane(waveformRect);
        DrawPreviewLane(previewRect);
        DrawTrack(trackRect, markers);
        DrawVfxLane(vfxRect, vfxEvents);
        DrawAnimationLane(animationRect, animationEvents);
        DrawLaneDividers(waveformRect, trackRect, vfxRect);
        DrawPlayhead(rulerRect, waveformRect, previewRect, trackRect, vfxRect, animationRect);
        DrawScrollbar(scrollRect, markers, animationEvents, vfxEvents);
        DrawBoxSelection();

        if (!HandleLaneDividerInput(waveformRect, trackRect, vfxRect, detailHeight))
        {
            HandleWaveformInput(waveformRect);
            HandlePreviewLaneInput(previewRect);
            HandleInput(rulerRect, trackRect, scrollRect, markers);
            HandleVfxInput(vfxRect);
            HandleAnimationInput(animationRect);
        }
        // 详情面板打开时，点击面板以外的区域会结束正在编辑的字段并提交（与 Enter 一样视为完成）。
        if ((selectedBpmSegmentIndex >= 0 || HasSelectedVfx) &&
            Event.current.type == EventType.MouseDown &&
            !detailRect.Contains(Event.current.mousePosition))
        {
            GUIUtility.keyboardControl = 0;
        }

        if (selectedBpmSegmentIndex >= 0)
            DrawBpmDetailPanel(detailRect);
        else
            DrawVfxDetailPanel(detailRect);

        if (DoEdgeScroll(trackRect))
        {
            if (draggingNodes) UpdateDrag(Event.current, trackRect);
            if (vfxDragging) UpdateVfxDrag(Event.current, vfxLaneRect);
            RequestRepaint();
        }
    }
}
