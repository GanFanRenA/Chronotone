using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// 场景「飞入 / 飞出」动画组件（物体式舞台动画）。
/// 按 beat 定时移动物体自身 Transform（只改 localPosition），并自行门控自身碰撞体：
/// 碰撞体只在 [CollisionEnterBeat, CollisionExitBeat) 窗口内开启，其余时间关闭，
/// 因此 collideDuringFly 在运行时同样生效（无需外部控制器）。
///
/// 目标（自身 Transform）与时间源全部自动获取，不在 Inspector 暴露：
/// - ChartPlayer：场景内首个 ChartPlayer；Player：由其 ResolvePlayer() 解析。
/// 时间用 Player.SongTime 驱动，因此死亡回溯会随 SongTime 自动回退到对应位置。
///
/// 语义（原始位置 = 物体在场景里摆好的位置；偏移点 = 原始位置 + 角度方向 × Distance）：
/// - 飞入：从「结束拍 - Duration」开始在偏移点，经过 Duration 飞到原始位置，在结束拍抵达。
/// - 飞出：从「开始拍」自原始位置出发，经过 Duration 飞到偏移点。
/// - 两者可同时启用，偏移按向量相加（正常使用两者不重叠）。
/// </summary>
[DisallowMultipleComponent]
public sealed class StageFlyAnimation :
    MonoBehaviour,
    IStageAnimationEventSource,
    IStageAnimationSource,
    IStageAppearanceAnimation,
    IBeatMappable
{
    [Header("Fly In（飞入）")]
    [Tooltip("勾选后：从「结束拍 - 时长」开始在偏移点，经过时长飞到原始位置，在结束拍抵达。")]
    [SerializeField] private bool flyInEnabled;
    [Tooltip("偏移距离（世界单位），默认 10。")]
    [SerializeField] private float flyInDistance = 10f;
    [Tooltip("偏移方向角度（度；0°=右 +X，逆时针为正）。正下方 = -90°。")]
    [SerializeField] private float flyInAngle = -90f;
    [Tooltip("飞行时长（拍），默认 1。")]
    [Min(0f)]
    [SerializeField] private float flyInDurationBeats = 1f;
    [Tooltip("飞入结束拍点（抵达原始位置的拍点）。")]
    [SerializeField] private float flyInEndBeat;

    [Header("Fly Out（飞出）")]
    [Tooltip("勾选后：从「开始拍」自原始位置出发，经过时长飞到偏移点。")]
    [SerializeField] private bool flyOutEnabled;
    [Tooltip("偏移距离（世界单位），默认 10。")]
    [SerializeField] private float flyOutDistance = 10f;
    [Tooltip("偏移方向角度（度；0°=右 +X，逆时针为正）。正下方 = -90°。")]
    [SerializeField] private float flyOutAngle = -90f;
    [Tooltip("飞行时长（拍），默认 1。")]
    [Min(0f)]
    [SerializeField] private float flyOutDurationBeats = 1f;
    [Tooltip("飞出开始拍点（自原始位置出发的拍点）。")]
    [SerializeField] private float flyOutStartBeat;

    [Header("Collision（碰撞）")]
    [Tooltip("勾选后：飞入 / 飞出动画过程中保持碰撞体开启；取消则只在飞入结束到飞出开始之间可碰撞。")]
    [SerializeField] private bool collideDuringFly = true;

    private ChartPlayer chartPlayer;
    private Player resolvedPlayer;
    private Vector3 originalLocalPosition;
    private StageAnimationDriver driver;
    private bool driverDriven;
    private Collider2D[] managedColliders = System.Array.Empty<Collider2D>();

    private const float BeatEpsilon = 0.0001f;

    private void Awake()
    {
        ResolveTimeSource();
        originalLocalPosition = transform.localPosition;
        CacheManagedColliders();
    }

    private void OnEnable()
    {
        driver = StageAnimationDriver.FindDriver();
        driverDriven = driver != null;
        if (!driverDriven)
        {
            StageAnimationDriver.WarnMissingDriver(this);
            return;
        }

        if (flyInEnabled)
        {
            driver.RegisterWindow(
                this,
                flyInEndBeat - flyInDurationBeats,
                flyInEndBeat);
        }

        if (flyOutEnabled)
        {
            driver.RegisterWindow(
                this,
                flyOutStartBeat,
                flyOutStartBeat + flyOutDurationBeats);
        }
    }

    private void OnDisable()
    {
        if (driverDriven && driver != null)
            driver.Unregister(this);

        driverDriven = false;
        driver = null;
    }

    private void Start()
    {
        ApplyState(double.NegativeInfinity);
    }

    private void Update()
    {
        if (driverDriven)
            return;

        double songTime = resolvedPlayer != null
            ? resolvedPlayer.SongTime
            : 0d;
        ApplyState(songTime);
    }

    public void ApplyAt(double songTime)
    {
        ApplyState(songTime);
    }

    private void ApplyState(double songTime)
    {
        ApplyOffset(ComputeOffset(songTime));
        ApplyCollision(songTime);
    }

    private void ApplyCollision(double songTime)
    {
        if (managedColliders.Length == 0)
            return;

        float currentBeat = ToBeat(songTime);
        bool collidable =
            currentBeat >= CollisionEnterBeat - BeatEpsilon &&
            currentBeat < CollisionExitBeat - BeatEpsilon;

        foreach (Collider2D collider in managedColliders)
        {
            if (collider != null && collider.enabled != collidable)
                collider.enabled = collidable;
        }
    }

    private void CacheManagedColliders()
    {
        var colliders = new List<Collider2D>();
        foreach (Collider2D collider in GetComponentsInChildren<Collider2D>(true))
        {
            if (collider != null && !collider.isTrigger)
                colliders.Add(collider);
        }

        managedColliders = colliders.ToArray();
    }

    private float ToBeat(double songTime)
    {
        if (chartPlayer != null && chartPlayer.BpmTimeline != null)
            return chartPlayer.BpmTimeline.SecondsToBeat((float)songTime);

        return (float)songTime * 2f; // 兜底 120 BPM
    }

    public float CollisionEnterBeat
    {
        get
        {
            if (!flyInEnabled)
                return float.NegativeInfinity;

            return collideDuringFly
                ? flyInEndBeat - flyInDurationBeats
                : flyInEndBeat;
        }
    }

    public float CollisionExitBeat
    {
        get
        {
            if (!flyOutEnabled)
                return float.PositiveInfinity;

            return collideDuringFly
                ? flyOutStartBeat + flyOutDurationBeats
                : flyOutStartBeat;
        }
    }

    public void CollectAnimationEvents(List<StageAnimationEvent> events)
    {
        if (events == null)
            return;

        if (flyInEnabled && flyOutEnabled && flyOutStartBeat > flyInEndBeat)
        {
            events.Add(new StageAnimationEvent(
                flyInEndBeat,
                flyOutStartBeat,
                StageAnimationEventKind.Fly,
                "飞入→飞出",
                gameObject));
            return;
        }

        if (flyInEnabled)
            events.Add(new StageAnimationEvent(
                flyInEndBeat, StageAnimationEventKind.Fly, "飞入", gameObject));

        if (flyOutEnabled)
            events.Add(new StageAnimationEvent(
                flyOutStartBeat, StageAnimationEventKind.Fly, "飞出", gameObject));
    }

    /// <summary>把飞入/飞出拍点作为「主拍点」暴露给编辑器统一平移。</summary>
    public void CollectBeatAnchors(List<BeatAnchor> anchors)
    {
        if (anchors == null)
            return;

        bool span = flyInEnabled && flyOutEnabled && flyOutStartBeat > flyInEndBeat;
        if (span)
        {
            anchors.Add(new BeatAnchor(
                flyInEndBeat,
                d =>
                {
                    flyInEndBeat += d;
                    flyOutStartBeat += d;
                }));
            return;
        }

        if (flyInEnabled)
            anchors.Add(new BeatAnchor(flyInEndBeat, d => flyInEndBeat += d));

        if (flyOutEnabled)
            anchors.Add(new BeatAnchor(flyOutStartBeat, d => flyOutStartBeat += d));
    }

    private void ResolveTimeSource()
    {
        if (chartPlayer == null)
            chartPlayer = ChartPlayer.FindScenePlayer();

        resolvedPlayer = chartPlayer != null
            ? chartPlayer.ResolvePlayer()
            : null;
    }

    private Vector3 ComputeOffset(double songTime)
    {
        Vector3 offset = Vector3.zero;

        if (flyInEnabled)
            offset += FlyInOffset(songTime);

        if (flyOutEnabled)
            offset += FlyOutOffset(songTime);

        return offset;
    }

    private Vector3 FlyInOffset(double songTime)
    {
        double start = BeatToSeconds(flyInEndBeat - flyInDurationBeats);
        double end = BeatToSeconds(flyInEndBeat);
        float remaining = 1f - Progress01(songTime, start, end);
        return Direction(flyInAngle) * (flyInDistance * remaining);
    }

    private Vector3 FlyOutOffset(double songTime)
    {
        double start = BeatToSeconds(flyOutStartBeat);
        double end = BeatToSeconds(flyOutStartBeat + flyOutDurationBeats);
        float progress = Progress01(songTime, start, end);
        return Direction(flyOutAngle) * (flyOutDistance * progress);
    }

    private static float Progress01(
        double songTime,
        double startSeconds,
        double endSeconds)
    {
        double duration = endSeconds - startSeconds;
        if (duration <= 0d)
            return songTime < startSeconds ? 0f : 1f;

        double progress = System.Math.Clamp(
            (songTime - startSeconds) / duration,
            0d,
            1d);
        return (float)progress;
    }

    private static Vector3 Direction(float angleDegrees)
    {
        float rad = angleDegrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0f);
    }

    private void ApplyOffset(Vector3 offset)
    {
        Vector3 target = originalLocalPosition + offset;
        if ((transform.localPosition - target).sqrMagnitude > 1e-12f)
            transform.localPosition = target;
    }

    private double BeatToSeconds(float beat)
    {
        if (chartPlayer != null && chartPlayer.BpmTimeline != null)
            return chartPlayer.BpmTimeline.BeatToSeconds(beat);

        return beat * 0.5d; // 兜底 120 BPM
    }

#if UNITY_EDITOR
    /// <summary>编辑器里飞入飞出参数变化后触发，让 Chart Timeline 立即失效预览并重绘。</summary>
    public static event System.Action EditorChanged;

    /// <summary>
    /// 右键菜单：把「飞入结束拍 / 飞出开始拍」对齐到自身 X 坐标反查出的拍点，
    /// 与刚添加该组件时 Reset 的行为一致（自身是节点则用节点 beat）。
    /// </summary>
    [ContextMenu("按自身 X 坐标对齐拍点(Auto Adjust Beats)")]
    private void AutoAdjustBeatsToOwnX()
    {
        float beat = ChartPlayer.ResolveDefaultBeat(gameObject);

        Undo.RecordObject(this, "Auto Adjust Animation Beats");
        flyInEndBeat = beat;
        flyOutStartBeat = beat;
        EditorUtility.SetDirty(this);
        if (gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(gameObject.scene);

        EditorChanged?.Invoke();
    }

    private void OnValidate() => EditorChanged?.Invoke();

    private void Reset()
    {
        float beat = ChartPlayer.ResolveDefaultBeat(gameObject);
        flyInEndBeat = beat;
        flyOutStartBeat = beat;
        EditorChanged?.Invoke();
    }
#endif
}
