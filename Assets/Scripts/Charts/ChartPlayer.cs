using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>烘焙产物与当前谱面 / 物理配置的差异类型。</summary>
[System.Flags]
public enum BakedDataIssue
{
    None = 0,

    /// <summary>没有 bakedData，或产物不可用（被阻挡 / 未完成）。</summary>
    MissingData = 1 << 0,

    /// <summary>旧版产物（没有签名），无法校验。</summary>
    LegacySignature = 1 << 1,

    /// <summary>场景节点与烘焙时不一致。</summary>
    NodesChanged = 1 << 2,

    /// <summary>BPM / speed 与烘焙时不一致。</summary>
    BpmChanged = 1 << 3,

    /// <summary>物理参数（GameSettings / 项目重力 / 固定步长）与烘焙时不一致。</summary>
    PhysicsChanged = 1 << 4,

    /// <summary>节点还没做旧数据迁移，暂时无法校验。</summary>
    NodeMigrationPending = 1 << 5,

    /// <summary>场景里找不到 Player / PhysicsActionMode，物理参数未校验。</summary>
    PhysicsUnavailable = 1 << 6
}

/// <summary>一次烘焙过期检查的结果，供 Chart Timeline 展示。</summary>
public readonly struct BakedDataStatus
{
    public BakedDataStatus(BakedDataIssue issue)
    {
        Issue = issue;
    }

    public BakedDataIssue Issue { get; }

    public bool Has(BakedDataIssue flag) => (Issue & flag) != 0;

    /// <summary>产物与当前节点 / BPM / 物理参数不一致，需要重新烘焙。</summary>
    public bool IsStale =>
        Has(BakedDataIssue.NodesChanged) ||
        Has(BakedDataIssue.BpmChanged) ||
        Has(BakedDataIssue.PhysicsChanged);

    /// <summary>需要在界面上提醒用户（过期、未烘焙、旧版产物）。</summary>
    public bool NeedsAttention =>
        IsStale ||
        Has(BakedDataIssue.MissingData) ||
        Has(BakedDataIssue.LegacySignature);

    public string Describe()
    {
        if (Issue == BakedDataIssue.None)
            return "已烘焙，与当前谱面一致";

        var parts = new List<string>();
        if (Has(BakedDataIssue.NodesChanged))
            parts.Add("节点已修改");
        if (Has(BakedDataIssue.BpmChanged))
            parts.Add("BPM 已修改");
        if (Has(BakedDataIssue.PhysicsChanged))
            parts.Add("物理参数已修改");
        if (Has(BakedDataIssue.MissingData))
            parts.Add("没有可用的烘焙产物");
        if (Has(BakedDataIssue.LegacySignature))
            parts.Add("旧版产物（无签名）");
        if (Has(BakedDataIssue.NodeMigrationPending))
            parts.Add("节点待迁移，暂无法校验");
        if (Has(BakedDataIssue.PhysicsUnavailable))
            parts.Add("缺少 Player，物理参数未校验");

        return string.Join("、", parts);
    }
}

public class ChartPlayer : MonoBehaviour, IBeatMappable
{
    [Header("Stage")]
    [SerializeField] private AudioClip clip;
    [SerializeField] private BpmTimeline bpmTimeline = new BpmTimeline();

    [Header("Offset")]
    [Tooltip("铺面偏移，单位为毫秒；每个谱面单独设置。正值让该谱面整体晚于音乐。")]
    [SerializeField] private int chartOffsetMilliseconds;

    [Header("Baked")]
    [Tooltip("烘焙产物资产。由 “Bake Stage” 生成，场景/预制体实例里只保存这一个引用。" +
             "不要把上万条采样直接序列化在组件上，否则 Unity 会写成逐元素覆盖，打开场景极慢。")]
    [SerializeField] private BakedStageData bakedData;

    [Header("Playtest")]
    [Tooltip("免烘焙试玩：进入 Play 时用当前场景的 NodeMarker 在内存里重建完美轨道，" +
             "不写资产、不需要保存场景；轨道被阻挡或未完成时也会尽量跟随，便于边改边测。")]
    [SerializeField] private bool noBakePlaytest;

    // 旧版内联烘焙数据，只为兼容与迁移保留；新烘焙只写 bakedData。
    [HideInInspector, SerializeField] private NodeData[] bakedNodes =
        System.Array.Empty<NodeData>();
    [HideInInspector, SerializeField] private PerfectRouteSample[] bakedTrackSamples =
        System.Array.Empty<PerfectRouteSample>();
    [HideInInspector, SerializeField] private bool bakedTrackBlocked;
    [HideInInspector, SerializeField] private bool bakedTrackComplete;

    [Header("Scan & Appearance")]
    public Transform scanRoot;
    [Tooltip("留空时使用 Assets/Prefabs/Node.prefab。")]
    public NodeMarker nodePrefab;
    [Tooltip("按动作类型配置节点与时间轴颜色；留空时使用 Resources/NodeAppearance/NodeAppearanceSet。")]
    public NodeAppearanceSet nodeAppearanceSet;

    [Header("Visual Effects")]
    [Tooltip("视效事件列表，在 Chart Timeline 里编辑；运行时由 StageVfxDriver 触发。")]
    [SerializeField] private List<StageVfxEvent> vfxEvents =
        new List<StageVfxEvent>();

    [System.NonSerialized] private bool updatingPositions;
    [System.NonSerialized] private GameSettingsSO gameSettings;
    [System.NonSerialized] private NodeData[] runtimePreviewNodes;
    [System.NonSerialized] private PerfectRoute runtimePreviewRoute;
    [SerializeField, HideInInspector] private int nodeDataVersion;

    private const int CurrentNodeDataVersion = 2;

    public AudioClip Clip => clip;
    public BpmTimeline BpmTimeline => bpmTimeline;

    public int ChartOffsetMilliseconds
    {
        get => chartOffsetMilliseconds;
        set => chartOffsetMilliseconds = value;
    }

    public float DeviceOffsetSeconds => GameSettings.DeviceOffsetSeconds;
    public float ChartOffsetSeconds => chartOffsetMilliseconds / 1000f;

    /// <summary>设备偏移 + 铺面偏移，单位为秒；正值让谱面整体晚于音乐。</summary>
    public float TotalOffsetSeconds =>
        DeviceOffsetSeconds + ChartOffsetSeconds;

    public BakedStageData BakedData => bakedData;
    public bool NoBakePlaytest
    {
        get => noBakePlaytest;
        set => noBakePlaytest = value;
    }

    public IReadOnlyList<NodeData> Nodes =>
        HasRuntimePreviewTrack
            ? runtimePreviewNodes
            : (bakedData != null ? bakedData.Nodes : bakedNodes);
    public IReadOnlyList<StageVfxEvent> VfxEvents => vfxEvents;
#if UNITY_EDITOR
    public List<StageVfxEvent> VfxEventsEditable => vfxEvents;
#endif
    public bool HasStageData => clip != null && bpmTimeline != null;
    public bool HasBakedTrack =>
        HasRuntimePreviewTrack || HasBakedAssetTrack;
    public bool IsUpdatingPositions => updatingPositions;

    private bool HasBakedAssetTrack =>
        bakedData != null
            ? bakedData.HasRoute
            : bakedTrackSamples != null &&
              bakedTrackSamples.Length > 0 &&
              bakedTrackComplete &&
              !bakedTrackBlocked;

    private bool HasRuntimePreviewTrack =>
        runtimePreviewRoute != null && runtimePreviewRoute.Count > 0;

    /// <summary>还在用旧版内联数组（还没迁移到独立资产）。</summary>
    public bool HasLegacyBakedData =>
        (bakedNodes != null && bakedNodes.Length > 0) ||
        (bakedTrackSamples != null && bakedTrackSamples.Length > 0);

    public PerfectRoute CreateBakedRoute()
    {
        if (HasRuntimePreviewTrack)
            return runtimePreviewRoute;

        return HasBakedTrack
            ? new PerfectRoute(
                bakedData != null ? bakedData.SamplesArray : bakedTrackSamples,
                bakedData != null ? bakedData.Blocked : bakedTrackBlocked,
                bakedData != null ? bakedData.Complete : bakedTrackComplete)
            : null;
    }

    /// <summary>
    /// 检查烘焙产物是否仍对应当前场景节点、BPM 与物理参数。
    /// 只做比对、不改任何东西；供 Chart Timeline 显示「烘焙过期」提示。
    /// 旧版产物（没有签名）返回 <see cref="BakedDataIssue.LegacySignature"/>。
    /// </summary>
    public BakedDataStatus InspectBakedData(Player scenePlayer = null)
    {
        if (bakedData == null || !HasBakedTrack)
            return new BakedDataStatus(BakedDataIssue.MissingData);

        if (!bakedData.HasSignature)
            return new BakedDataStatus(BakedDataIssue.LegacySignature);

        BakedDataIssue issue = BakedDataIssue.None;

        if (nodeDataVersion < CurrentNodeDataVersion)
        {
            issue |= BakedDataIssue.NodeMigrationPending;
        }
        else if (!string.Equals(
                     bakedData.NodeDigest,
                     ComputeNodeDigest(CollectNodeDataForDigest()),
                     System.StringComparison.Ordinal))
        {
            issue |= BakedDataIssue.NodesChanged;
        }

        if (!string.Equals(
                bakedData.BpmDigest,
                ComputeBpmDigest(bpmTimeline),
                System.StringComparison.Ordinal))
        {
            issue |= BakedDataIssue.BpmChanged;
        }

        Player player = scenePlayer != null ? scenePlayer : ResolvePlayer();
        PhysicsActionMode physicsMode = player != null
            ? player.GetComponent<PhysicsActionMode>()
            : null;
        if (physicsMode == null)
        {
            issue |= BakedDataIssue.PhysicsUnavailable;
        }
        else
        {
#if UNITY_EDITOR
            // 编辑器里 GameSettings 刚改过时，组件缓存还是旧值；先刷新再比对。
            if (!Application.isPlaying)
                physicsMode.RefreshSettingsForInspection();
#endif
            if (!string.Equals(
                    bakedData.PhysicsDigest,
                    ComputePhysicsDigest(physicsMode),
                    System.StringComparison.Ordinal))
            {
                issue |= BakedDataIssue.PhysicsChanged;
            }
        }

        return new BakedDataStatus(issue);
    }

    /// <summary>把场景节点按烘焙时的顺序与字段整理成 NodeData，用于签名比对。</summary>
    private NodeData[] CollectNodeDataForDigest()
    {
        Transform root = scanRoot != null ? scanRoot : transform;
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        var data = new NodeData[markers.Length];
        for (int i = 0; i < markers.Length; i++)
        {
            NodeMarker marker = markers[i];
            data[i] = new NodeData
            {
                beat = marker.beat,
                order = marker.order,
                action = marker.action,
                gravity = marker.gravity,
                auto = marker.auto,
                visible = marker.visible,
                tapMode = marker.tapMode,
                strength = marker.strength,
                position = marker.transform.position
            };
        }

        return data;
    }

    /// <summary>
    /// 节点签名：只包含作者可编辑的字段（不含 X，X 是 beat 的派生值），
    /// 按 (beat, order) 排序后逐字段哈希。
    /// </summary>
    public static string ComputeNodeDigest(IReadOnlyList<NodeData> nodes)
    {
        ulong hash = FnvOffsetBasis;
        if (nodes != null)
        {
            var sorted = new List<NodeData>(nodes.Count);
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null)
                    sorted.Add(nodes[i]);
            }

            sorted.Sort((a, b) =>
            {
                int byBeat = a.beat.CompareTo(b.beat);
                return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
            });

            foreach (NodeData node in sorted)
                hash = AppendNodeHash(hash, node);
        }

        return ToDigestString(hash);
    }

    /// <summary>BPM 签名：每段的 beat / bpm / speed。</summary>
    public static string ComputeBpmDigest(BpmTimeline timeline)
    {
        ulong hash = FnvOffsetBasis;
        IReadOnlyList<BpmSegment> segments =
            timeline != null ? timeline.segments : null;
        if (segments != null)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                BpmSegment segment = segments[i];
                if (segment == null)
                {
                    AppendString(ref hash, "null");
                    continue;
                }

                AppendFloat(ref hash, segment.beat);
                AppendFloat(ref hash, segment.bpm);
                AppendFloat(ref hash, segment.speed);
            }
        }

        return ToDigestString(hash);
    }

    /// <summary>
    /// 物理签名：所有会影响离线轨道模拟的参数，加上项目重力和固定步长。
    /// 只改运行时表现（如坠落死亡距离）的字段不参与，避免无意义地报「过期」。
    /// </summary>
    public static string ComputePhysicsDigest(PhysicsActionMode mode)
    {
        ulong hash = FnvOffsetBasis;
        if (mode != null)
        {
            AppendFloat(ref hash, mode.JumpVelocity);
            AppendFloat(ref hash, mode.GravityScale);
            AppendFloat(ref hash, mode.AngularSpeed);
            AppendFloat(ref hash, mode.FastFallImpulse);
            AppendInt(ref hash, mode.GroundLayers.value);
            AppendInt(ref hash, mode.BlockingLayers.value);
            AppendFloat(ref hash, mode.BlockedCheckWindow);
            AppendFloat(ref hash, mode.MinMoveDistance);
            AppendFloat(ref hash, mode.CollisionSkin);
            AppendFloat(ref hash, mode.GroundProbeDistance);
        }

        AppendFloat(ref hash, Physics2D.gravity.y);
        AppendFloat(ref hash, Time.fixedDeltaTime);
        return ToDigestString(hash);
    }

    // FNV-1a：字符串哈希在不同进程/平台间稳定，不用 string.GetHashCode。
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    private static ulong AppendNodeHash(ulong hash, NodeData node)
    {
        AppendFloat(ref hash, node.beat);
        AppendInt(ref hash, node.order);
        AppendInt(ref hash, (int)node.action);
        AppendInt(ref hash, (int)node.gravity);
        AppendBool(ref hash, node.auto);
        AppendBool(ref hash, node.visible);
        AppendInt(ref hash, (int)node.tapMode);
        AppendFloat(ref hash, node.strength);
        AppendFloat(ref hash, node.position.y);
        return hash;
    }

    private static void AppendString(ref ulong hash, string value)
    {
        // 字段分隔符，避免 "1"+"23" 与 "12"+"3" 撞哈希。
        hash ^= 0x2Cu;
        hash *= FnvPrime;

        if (value == null)
        {
            hash ^= 0x2Du;
            hash *= FnvPrime;
            return;
        }

        foreach (char c in value)
        {
            hash ^= (byte)(c & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((c >> 8) & 0xFF);
            hash *= FnvPrime;
        }
    }

    private static void AppendInt(ref ulong hash, int value) =>
        AppendString(ref hash, value.ToString(CultureInfo.InvariantCulture));

    private static void AppendFloat(ref ulong hash, float value) =>
        AppendString(ref hash, value.ToString("R", CultureInfo.InvariantCulture));

    private static void AppendBool(ref ulong hash, bool value) =>
        AppendString(ref hash, value ? "1" : "0");

    private static string ToDigestString(ulong hash) =>
        hash.ToString("x16", CultureInfo.InvariantCulture);

    public GameSettingsSO GameSettings
    {
        get
        {
            if (gameSettings == null)
                gameSettings = GameSettingsSO.LoadDefault();
            return gameSettings;
        }
    }

    // 场景查询缓存：上百上千个舞台动画组件在 Awake 里各查一次 ChartPlayer / Player，
    // 每次都是一遍全场景扫描，进入 Play 会慢好几秒。这里按 Play 会话只查一次。
    private static ChartPlayer cachedScenePlayer;
    [System.NonSerialized] private Player cachedPlayer;

    /// <summary>
    /// 场景内首个 ChartPlayer，按 Play 会话缓存。
    /// 适合 Awake / OnEnable 这类会被大量组件同时调用的场合，避免重复全场景扫描。
    /// </summary>
    public static ChartPlayer FindScenePlayer()
    {
        if (cachedScenePlayer != null)
            return cachedScenePlayer;

        cachedScenePlayer = Object.FindFirstObjectByType<ChartPlayer>();
        return cachedScenePlayer;
    }

    /// <summary>
    /// 关闭 Domain Reload 时静态字段会跨 Play 会话残留，
    /// 在每次进入 Play（场景加载前）主动清空，避免拿到上一次会话的已销毁引用。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetScenePlayerCache()
    {
        cachedScenePlayer = null;
    }

    public Player ResolvePlayer()
    {
        if (cachedPlayer != null && cachedPlayer.chartPlayer == this)
            return cachedPlayer;

        cachedPlayer = null;
        Player[] players = Object.FindObjectsByType<Player>(
            FindObjectsSortMode.None);
        foreach (Player player in players)
        {
            if (player != null && player.chartPlayer == this)
            {
                cachedPlayer = player;
                return player;
            }
        }

        cachedPlayer = players.Length == 1 ? players[0] : null;
        return cachedPlayer;
    }

    /// <summary>把屏幕震动事件作为「主拍点」暴露给编辑器统一平移。</summary>
    public void CollectBeatAnchors(List<BeatAnchor> anchors)
    {
        if (anchors == null || vfxEvents == null)
            return;

        foreach (StageVfxEvent e in vfxEvents)
        {
            if (e == null)
                continue;

            anchors.Add(new BeatAnchor(e.beat, d => e.beat += d));
        }
    }

    private void Awake()
    {
        if (!HasStageData)
        {
            Debug.LogError(
                "ChartPlayer 未配置 AudioClip 或 BpmTimeline（关卡元数据）。",
                this);
            enabled = false;
            return;
        }

        if (noBakePlaytest && !HasRuntimePreviewTrack)
        {
            if (!PrepareRuntimePreview())
            {
                enabled = false;
                return;
            }
        }

        if (!HasBakedTrack)
        {
            Debug.LogError(
                "关卡尚未烘焙：请先在编辑器里对 ChartPlayer 执行 " +
                "“Bake Stage”，或勾选 “免烘焙试玩”，再进入 Play。" +
                "运行阶段不会自动重烘焙。",
                this);
            enabled = false;
            return;
        }

        EnsureNodeDataMigrated();
        RefreshNodeAppearances();
    }

    private void Start()
    {
        HoldRouteVisuals.Create(this, CreateBakedRoute());
        NodeRulerVisuals.Create(this);
        RhythmModeOverlay.Create(this);
    }

    /// <summary>
    /// 把旧 NodeType/NodeTrigger 数据一次性转换成动作 + 重力 + 自动 + 显示，
    /// 再为旧节点补齐显式的力度值。版本号放在 ChartPlayer 上，避免 Prefab 实例继承迁移标记导致漏转。
    /// 现在只迁移场景里的 NodeMarker，不再迁移 ChartSO 资产。
    /// </summary>
    public void EnsureNodeDataMigrated()
    {
        if (nodeDataVersion >= CurrentNodeDataVersion)
            return;

        GameSettingsSO settings = GameSettings;
        Transform root = scanRoot != null ? scanRoot : transform;
        NodeAppearanceSet appearanceSet = ResolveNodeAppearanceSet();
        bool migrateLegacyAction = nodeDataVersion < 1;
        foreach (NodeMarker marker in
                 root.GetComponentsInChildren<NodeMarker>(true))
        {
            if (marker == null)
                continue;

            if (migrateLegacyAction &&
                !(marker.type == NodeType.Jump &&
                  marker.trigger == NodeTrigger.Manual))
            {
                NodeData.MigrateLegacy(
                    marker.type,
                    marker.trigger,
                    out NodeAction action,
                    out NodeGravity gravity,
                    out bool auto);
                marker.action = action;
                marker.gravity = gravity;
                marker.auto = auto;
                marker.visible = true;
            }

            // 直线运动的 strength 是目标 Y，0/负数都有效，不参与“默认力度”补齐。
            if (marker.action != NodeAction.Linear && marker.strength <= 0f)
            {
                marker.strength = NodeData.GetDefaultStrength(
                    marker.action,
                    settings);
            }

            marker.ApplyAppearance(appearanceSet);
            marker.ApplyVisibility();
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                EditorUtility.SetDirty(marker);
                PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
                var scene = marker.gameObject.scene;
                if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
                    EditorSceneManager.MarkSceneDirty(scene);
            }
#endif
        }

        nodeDataVersion = CurrentNodeDataVersion;
#if UNITY_EDITOR
        if (!Application.isPlaying)
            EditorUtility.SetDirty(this);
#endif
    }

    public NodeAppearanceSet ResolveNodeAppearanceSet() =>
        nodeAppearanceSet != null
            ? nodeAppearanceSet
            : NodeAppearanceSet.LoadDefault();

    public void RefreshNodeAppearances()
    {
        NodeAppearanceSet appearanceSet = ResolveNodeAppearanceSet();
        if (appearanceSet == null)
            return;

        Transform root = scanRoot != null ? scanRoot : transform;
        foreach (NodeMarker marker in
                 root.GetComponentsInChildren<NodeMarker>(false))
        {
            if (marker != null)
                marker.ApplyAppearance(appearanceSet);
        }
    }

    public void RefreshChartPositions()
    {
        UpdatePos();
    }

    /// <summary>逻辑拍 → 世界 X 坐标（与 <see cref="UpdatePos"/> 的摆位一致：root 起点 + 累计距离）。</summary>
    public float XAtBeat(float beat)
    {
        Transform root = scanRoot != null ? scanRoot : transform;
        if (bpmTimeline != null)
            return root.position.x + bpmTimeline.DistanceAtBeat(beat);

        return root.position.x + beat * 5f; // 兜底 120 BPM / 速度 5
    }

    /// <summary>世界 X 坐标 → 逻辑拍（<see cref="XAtBeat"/> 的逆运算）。</summary>
    public float BeatAtX(float worldX)
    {
        Transform root = scanRoot != null ? scanRoot : transform;
        float distance = worldX - root.position.x;
        if (bpmTimeline != null)
            return bpmTimeline.BeatAtDistance(distance);

        return Mathf.Max(0f, distance / 5f); // 兜底 120 BPM / 速度 5
    }

    /// <summary>
    /// 推导某个物体动画事件的默认拍点：自身是节点用节点 beat，
    /// 否则用自身 X 坐标反查 beat，仍无结果则 0。
    /// </summary>
    public static float ResolveDefaultBeat(GameObject target)
    {
        if (target == null)
            return 0f;

        NodeMarker node = target.GetComponent<NodeMarker>();
        if (node != null)
            return node.beat;

        ChartPlayer player = Object.FindFirstObjectByType<ChartPlayer>();
        if (player != null)
            return player.BeatAtX(target.transform.position.x);

        return 0f;
    }

    /// <summary>
    /// 按 beat/order 排序场景 NodeMarker，并用 BpmTimeline 计算每个节点的 X 坐标。
    /// Y 坐标保留作者在场景里的摆放。烘焙前会调用，保证节点位置与拍点一致。
    /// </summary>
    public void UpdatePos(float fromBeat = 0f)
    {
        if (bpmTimeline == null)
            return;

        Transform root = scanRoot != null ? scanRoot : transform;
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });
        if (markers.Length == 0)
            return;

        bpmTimeline.RebuildDistanceCache();

        int firstIndex = 0;
        while (firstIndex < markers.Length &&
               markers[firstIndex].beat < fromBeat)
        {
            firstIndex++;
        }
        if (firstIndex >= markers.Length)
            return;

        float previousBeat = 0f;
        float previousX = root.position.x;
        if (firstIndex > 0)
        {
            previousBeat = Mathf.Max(0f, markers[firstIndex - 1].beat);
            previousX = markers[firstIndex - 1].transform.position.x;
        }

        updatingPositions = true;
        try
        {
            for (int i = firstIndex; i < markers.Length; i++)
            {
                NodeMarker marker = markers[i];
                if (marker == null)
                    continue;

                marker.index = i;
                float beat = Mathf.Max(0f, marker.beat);
                float deltaX = bpmTimeline.DistanceBetweenBeats(
                    previousBeat,
                    beat);
                float x = previousX + deltaX;

                bool changed = marker.UpdatePos(x, deltaX);
#if UNITY_EDITOR
                if (changed && !Application.isPlaying)
                {
                    EditorUtility.SetDirty(marker);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(marker.transform);
                }
#endif

                previousBeat = beat;
                previousX = x;
            }
        }
        finally
        {
            updatingPositions = false;
        }
    }

    /// <summary>
    /// 显式烘焙（编辑器内执行一次）：扫描场景 NodeMarker → 生成节点缓存 → 物理模拟
    /// 完美路径 → 结果写进本场景的 BakedStageData 资产（本组件只保存引用）。
    /// 运行阶段只反序列化，不重新模拟。
    /// </summary>
    [ContextMenu("Bake Stage")]
    public void Bake()
    {
        if (this == null || Application.isPlaying)
            return;

        if (!TryCollectNodes(out NodeData[] nodes))
            return;

#if UNITY_EDITOR
        // 烘焙前重读一次物理设置，避免用编辑器会话里缓存的旧值去模拟。
        Player bakePlayer = ResolvePlayer();
        if (bakePlayer != null &&
            bakePlayer.TryGetComponent(out PhysicsActionMode bakePhysics))
        {
            bakePhysics.RefreshSettingsForInspection();
        }
#endif

        if (!TrySimulateRoute(nodes, out PerfectRoute route))
            return;

        PerfectRouteSample[] samples = new PerfectRouteSample[route.Count];
        for (int i = 0; i < route.Count; i++)
            samples[i] = route.Samples[i];

#if UNITY_EDITOR
        BakedStageData data = GetOrCreateBakedDataAsset();
        if (data == null)
            return;

        Player scenePlayer = ResolvePlayer();
        PhysicsActionMode physicsMode = scenePlayer != null
            ? scenePlayer.GetComponent<PhysicsActionMode>()
            : null;

        data.SetData(
            nodes,
            samples,
            route.Blocked,
            route.IsComplete,
            ComputeNodeDigest(nodes),
            ComputeBpmDigest(bpmTimeline),
            ComputePhysicsDigest(physicsMode));
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();

        bakedData = data;
        ClearLegacyBakedData();
        NotifyBakedDataChanged();

        Debug.Log(
            $"烘焙完成：{nodes.Length} 个节点，{samples.Length} 个轨道样本，" +
            $"已写入 {AssetDatabase.GetAssetPath(data)}。",
            this);
#else
        Debug.LogError("Bake 只能在编辑器里执行。", this);
#endif
    }

    /// <summary>
    /// 扫描场景 NodeMarker 并生成 NodeData[]（Bake 与免烘焙试玩共用的第一步，不写资产）。
    /// </summary>
    private bool TryCollectNodes(out NodeData[] nodes)
    {
        nodes = System.Array.Empty<NodeData>();

        if (bpmTimeline == null)
        {
            Debug.LogError("构建节点需要先配置 BpmTimeline", this);
            return false;
        }

        Transform root = scanRoot != null ? scanRoot : transform;
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        if (markers.Length == 0)
        {
            Debug.LogError(
                "构建节点已取消：扫描范围内没有任何启用的 NodeMarker。",
                this);
            return false;
        }

        EnsureNodeDataMigrated();
        UpdatePos();

        markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        var list = new List<NodeData>(markers.Length);
        for (int i = 0; i < markers.Length; i++)
        {
            NodeMarker m = markers[i];
            m.index = i;

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                string newName = $"Node_{i}:{m.beat:0.##}_{m.order}";
                if (m.name != newName)
                    m.name = newName;

                m.transform.SetSiblingIndex(i);
            }
#endif

            var node = new NodeData
            {
                beat = m.beat,
                order = m.order,
                action = m.action,
                gravity = m.gravity,
                auto = m.auto,
                visible = m.visible,
                tapMode = m.tapMode,
                strength = m.strength,
                position = m.transform.position,
                deltaX = m.deltaX
            };
            node.MarkMigrated();
            list.Add(node);
        }

        nodes = list.ToArray();

        string holdError = FindHoldAdjacencyError(nodes);
        if (!string.IsNullOrEmpty(holdError))
        {
            Debug.LogError(holdError, this);
            return false;
        }

        string linearError = FindLinearAdjacencyError(nodes);
        if (!string.IsNullOrEmpty(linearError))
        {
            Debug.LogError(linearError, this);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 校验长按节点的合法邻接：长按必须存在下一个节点，且下一个节点不能是长按
    /// （否则“松开=尾判”与“按下=下一个头”在同一时刻冲突）。
    /// </summary>
    private static string FindHoldAdjacencyError(IReadOnlyList<NodeData> nodes)
    {
        if (nodes == null)
            return null;

        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null || !node.IsHold)
                continue;

            if (i + 1 >= nodes.Count || nodes[i + 1] == null)
            {
                return $"长按节点 Node_{i}（Beat {node.beat:0.###}）是最后一个节点，" +
                    "没有下一个节点可用于尾判。";
            }

            if (nodes[i + 1].IsHold)
            {
                return $"长按节点 Node_{i}（Beat {node.beat:0.###}）与 " +
                    $"Node_{i + 1}（Beat {nodes[i + 1].beat:0.###}）相邻均为长按，" +
                    "长按必须后接点击或自动节点。";
            }
        }

        return null;
    }

    /// <summary>
    /// 校验直线运动节点的邻接：必须有下一节点作为终点，且不能与下一节点同一拍
    /// （否则直线段时长为 0，无法生成轨迹）。
    /// </summary>
    private static string FindLinearAdjacencyError(
        IReadOnlyList<NodeData> nodes)
    {
        if (nodes == null)
            return null;

        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null || node.action != NodeAction.Linear)
                continue;

            if (i + 1 >= nodes.Count || nodes[i + 1] == null)
            {
                return $"直线运动节点 Node_{i}（Beat {node.beat:0.###}）是最后一个节点，" +
                    "没有下一节点作为终点，无法生成直线轨迹。";
            }

            NodeData next = nodes[i + 1];
            if (next.beat <= node.beat + 0.0001f)
            {
                return $"直线运动节点 Node_{i}（Beat {node.beat:0.###}）与 " +
                    $"Node_{i + 1}（Beat {next.beat:0.###}）在同一拍，" +
                    "直线段时长为 0。";
            }
        }

        return null;
    }

    /// <summary>严格模式（Bake 用）：要求轨道完整且未被阻挡。</summary>
    private bool TrySimulateRoute(
        IReadOnlyList<NodeData> nodes,
        out PerfectRoute route)
    {
        route = null;

        if (!TryBuildRoute(nodes, out route, out PerfectRouteBuildFailure failure))
            return false;

        if (route.Blocked || !route.IsComplete)
        {
            route = null;
            LogTrackBuildFailure(failure, nodes);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 从 NodeData 构建完美轨道（内存，不写资产）。只做组件/锚点校验，
    /// 不拒绝被阻挡或未完成的轨道，由调用方决定是否接受。
    /// </summary>
    private bool TryBuildRoute(
        IReadOnlyList<NodeData> nodes,
        out PerfectRoute route,
        out PerfectRouteBuildFailure failure)
    {
        route = null;
        failure = default;

        Player scenePlayer = ResolvePlayer();
        PhysicsActionMode physicsMode = scenePlayer != null
            ? scenePlayer.GetComponent<PhysicsActionMode>()
            : null;
        BoxCollider2D bodyCollider = scenePlayer != null
            ? scenePlayer.GetComponent<BoxCollider2D>()
            : null;
        Rigidbody2D body = scenePlayer != null
            ? scenePlayer.GetComponent<Rigidbody2D>()
            : null;

        if (bpmTimeline == null ||
            scenePlayer == null ||
            physicsMode == null ||
            bodyCollider == null)
        {
            Debug.LogError(
                "构建轨道需要 Player、PhysicsActionMode 和 BoxCollider2D。",
                this);
            return false;
        }

        double startSongTime = -TotalOffsetSeconds;
        double endSongTime = startSongTime;
        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null)
                continue;

            endSongTime = System.Math.Max(
                endSongTime,
                bpmTimeline.BeatToSeconds(node.beat));
        }

        if (clip != null)
        {
            endSongTime = System.Math.Max(
                endSongTime,
                clip.length - TotalOffsetSeconds);
        }

        endSongTime += Mathf.Max(1f, Time.fixedDeltaTime * 2f);

        Vector2 startPosition = scenePlayer.transform.position;
        var config = new PerfectRouteConfig(
            physicsMode,
            scenePlayer.transform.localEulerAngles.z);
        StageCollisionPresence presence = BuildStageCollisionPresence();
        route = PerfectRouteBuilder.Build(
            startPosition,
            startSongTime,
            nodes,
            bpmTimeline,
            config,
            bodyCollider,
            body,
            endSongTime,
            out failure,
            presence.IsActive);

        if (route == null || route.Count == 0)
        {
            route = null;
            LogTrackBuildFailure(failure, nodes);
            return false;
        }

        PerfectRouteSample first = route.Samples[0];
        bool anchorMatches =
            System.Math.Abs(first.Time - startSongTime) <= 0.00001d &&
            Vector2.SqrMagnitude(first.Position - startPosition) <=
            0.000001f;
        if (!anchorMatches)
        {
            PerfectRouteSample actualFirst = route.Samples[0];
            route = null;
            Debug.LogError(
                "轨道首点必须等于角色起点和歌曲起始时刻。\n" +
                $"实际首点：时间 {actualFirst.Time:0.#####} 秒，" +
                $"位置 {actualFirst.Position}\n" +
                $"期望首点：时间 {startSongTime:0.00000} 秒，" +
                $"位置 {startPosition}\n" +
                "这是起点/歌曲时间锚点问题，不是 Node 碰撞。",
                this);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 免烘焙试玩：进入 Play 时用当前场景节点在内存里重建轨道。
    /// 即使轨道被阻挡或未完成也会尽量跟随，方便边改边测。
    /// </summary>
    private bool PrepareRuntimePreview()
    {
        runtimePreviewNodes = null;
        runtimePreviewRoute = null;

        if (!TryCollectNodes(out NodeData[] nodes))
            return false;

        if (!TryBuildRoute(nodes, out PerfectRoute route, out PerfectRouteBuildFailure failure))
            return false;

        if (route.Blocked || !route.IsComplete)
        {
            Debug.LogWarning(
                "免烘焙试玩：轨道未完整生成" +
                (route.Blocked ? "（被阻挡）" : "（未完成）") +
                $"，将沿用现有 {route.Count} 个样本继续跟轨。",
                this);
            LogTrackBuildFailure(failure, nodes, true);
        }

        runtimePreviewNodes = nodes;
        runtimePreviewRoute = route;
        return true;
    }

    private StageCollisionPresence BuildStageCollisionPresence()
    {
        GameObject[] roots = gameObject.scene.IsValid()
            ? gameObject.scene.GetRootGameObjects()
            : null;
        return StageCollisionPresence.Build(bpmTimeline, roots);
    }

    private void LogTrackBuildFailure(
        PerfectRouteBuildFailure failure,
        IReadOnlyList<NodeData> nodes,
        bool asWarning = false)
    {
        void Log(string message)
        {
            if (asWarning)
                Debug.LogWarning(message, this);
            else
                Debug.LogError(message, this);
        }

        if (!failure.Failed)
        {
            Log("轨道构建失败：轨道构建没有返回可用样本。");
            return;
        }

        string previousNode = DescribeNode(
            nodes,
            failure.PreviousNodeIndex);
        string targetNode = DescribeNode(
            nodes,
            failure.TargetNodeIndex);

        switch (failure.Reason)
        {
            case PerfectRouteBuildFailureReason.MissingBpmTimeline:
                Log(
                    "轨道构建失败。\n" +
                    "原因：ChartPlayer 没有配置 BpmTimeline。");
                return;

            case PerfectRouteBuildFailureReason.MissingBodyCollider:
                Log(
                    "轨道构建失败。\n" +
                    "原因：Player 缺少 BoxCollider2D。");
                return;

            case PerfectRouteBuildFailureReason.Blocked:
                Log(
                    "轨道构建失败。\n" +
                    $"相关节点：前往 {targetNode} 的路径，" +
                    $"上一个节点是 {previousNode}。\n" +
                    $"原因：角色在歌曲时间 {failure.SongTime:0.###} 秒、" +
                    $"位置 {failure.Position} 附近移动受阻" +
                    "（横向被挡，或直线运动被平台挡住）。" +
                    DescribeBlockingCollider(failure) + "\n" +
                    $"角色状态：Grounded={failure.Grounded}，" +
                    $"角度={failure.Angle:0.##}°，" +
                    $"竖直速度={failure.VerticalSpeed:0.###}。\n" +
                    "处理建议：检查该节点前后的跳跃/重力/直线运动，或把地面物体从 " +
                    "PhysicsActionMode 的 Blocking Layers 移到专用的 Wall 层。");
                return;

            case PerfectRouteBuildFailureReason.SimulationIncomplete:
                Log(
                    "轨道构建失败。\n" +
                    $"相关节点：前往 {targetNode} 的路径，" +
                    $"上一个节点是 {previousNode}。\n" +
                    $"原因：模拟在歌曲时间 {failure.SongTime:0.###} 秒仍未完成，" +
                    "达到了模拟步数上限。\n" +
                    $"最后位置：{failure.Position}。");
                return;

            default:
                Log("轨道构建失败，未识别的构建错误。");
                return;
        }
    }

    private static string DescribeBlockingCollider(
        PerfectRouteBuildFailure failure)
    {
        if (string.IsNullOrEmpty(failure.BlockingObjectName))
            return "横向 BoxCast 检测到阻挡，但没有返回具体 Collider。";

        string layer = string.IsNullOrEmpty(failure.BlockingLayerName)
            ? "未命名层"
            : failure.BlockingLayerName;
        return
            $"阻挡物体为 '{failure.BlockingObjectName}'" +
            $"（Layer: {layer}），" +
            $"接触点 {failure.BlockingPoint}，" +
            $"法线 {failure.BlockingNormal}。";
    }

    private static string DescribeNode(
        IReadOnlyList<NodeData> nodes,
        int index)
    {
        if (nodes == null ||
            index < 0 ||
            index >= nodes.Count ||
            nodes[index] == null)
        {
            return "无";
        }

        NodeData node = nodes[index];
        return
            $"Node_{index}（Beat {node.beat:0.###}，" +
            $"动作 {node.action}，" +
            $"重力 {node.gravity}，" +
            $"自动 {(node.auto ? "是" : "否")}，" +
            $"显示 {(node.visible ? "是" : "否")}，" +
            $"力度 {node.strength:0.###}，" +
            $"位置 {node.position}）";
    }

#if UNITY_EDITOR
    private const string DefaultNodePrefabPath = "Assets/Prefabs/Node.prefab";
    private const string EditorPlayStartBeatPrefix =
        "Chronotone.ChartTimeline.StartBeat.";

    [System.NonSerialized] public bool dirty;
    [System.NonSerialized] private bool updatePosQueued;
    [System.NonSerialized] private float queuedUpdateBeat;
    [System.NonSerialized] private int positionUpdateBatchDepth;

    /// <summary>烘焙产物变化（Bake / 清空 / 迁移）后触发，供 Chart Timeline 立即刷新过期提示。</summary>
    public static event System.Action<ChartPlayer> BakedDataChanged;

    public static void SetEditorPlayStartBeat(
        ChartPlayer player,
        float startBeat)
    {
        if (player == null)
            return;

        SessionState.SetFloat(
            BuildEditorPlayStartBeatKey(player),
            Mathf.Max(0f, startBeat));
    }

    public static bool TryConsumeEditorPlayStartBeat(
        ChartPlayer player,
        out float startBeat)
    {
        startBeat = 0f;
        if (player == null)
            return false;

        string key = BuildEditorPlayStartBeatKey(player);
        float storedBeat = SessionState.GetFloat(key, float.NaN);
        SessionState.EraseFloat(key);
        if (float.IsNaN(storedBeat))
            return false;

        startBeat = Mathf.Max(0f, storedBeat);
        return true;
    }

    private static string BuildEditorPlayStartBeatKey(ChartPlayer player)
    {
        // 一场景一关卡后，用场景路径作为唯一键（原来是 ChartSO 资产路径）。
        string scenePath = player != null && player.gameObject.scene.IsValid()
            ? player.gameObject.scene.path
            : string.Empty;
        return EditorPlayStartBeatPrefix +
            System.Uri.EscapeDataString(scenePath);
    }

    /// <summary>本场景专属的烘焙资产路径（场景旁边的 “&lt;场景名&gt; Baked.asset”）。</summary>
    public string GetBakedDataAssetPath()
    {
        var scene = gameObject.scene;
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
            return null;

        string folder = System.IO.Path.GetDirectoryName(scene.path);
        if (string.IsNullOrEmpty(folder))
            return null;

        folder = folder.Replace('\\', '/');
        string fileName =
            System.IO.Path.GetFileNameWithoutExtension(scene.path) + " Baked.asset";
        return $"{folder}/{fileName}";
    }

    private BakedStageData GetOrCreateBakedDataAsset()
    {
        string path = GetBakedDataAssetPath();
        if (string.IsNullOrEmpty(path))
        {
            Debug.LogError(
                "Bake 需要场景已保存：烘焙结果要存到场景旁边的 " +
                "“<场景名> Baked.asset”。",
                this);
            return null;
        }

        if (bakedData != null &&
            string.Equals(
                AssetDatabase.GetAssetPath(bakedData),
                path,
                System.StringComparison.OrdinalIgnoreCase))
        {
            return bakedData;
        }

        // 从别的关卡复制过来的引用不要覆盖原资产，改回本场景自己的资产。
        BakedStageData existing = AssetDatabase.LoadAssetAtPath<BakedStageData>(path);
        if (existing != null)
            return existing;

        BakedStageData created = ScriptableObject.CreateInstance<BakedStageData>();
        AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
        return created;
    }

    private void ClearLegacyBakedData()
    {
        bakedNodes = System.Array.Empty<NodeData>();
        bakedTrackSamples = System.Array.Empty<PerfectRouteSample>();
        bakedTrackBlocked = false;
        bakedTrackComplete = false;
    }

    private void NotifyBakedDataChanged()
    {
        EditorUtility.SetDirty(this);
        BakedDataChanged?.Invoke(this);

        if (PrefabUtility.IsPartOfPrefabAsset(this))
        {
            AssetDatabase.SaveAssets();
            return;
        }

        if (PrefabUtility.IsPartOfPrefabInstance(this))
            PrefabUtility.RecordPrefabInstancePropertyModifications(this);

        var scene = gameObject.scene;
        if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
            EditorSceneManager.MarkSceneDirty(scene);
    }

    /// <summary>
    /// 把旧版内联烘焙数组搬到独立资产（不重新模拟），
    /// 避免继续把上万条采样写成场景/预制体实例的逐元素覆盖。
    /// </summary>
    [ContextMenu("迁移旧烘焙数据到独立资产")]
    public void MigrateLegacyBakedData()
    {
        if (Application.isPlaying || bakedData != null)
            return;

        if (!HasLegacyBakedData)
        {
            Debug.LogWarning("没有可迁移的旧烘焙数据。", this);
            return;
        }

        BakedStageData data = GetOrCreateBakedDataAsset();
        if (data == null)
            return;

        data.SetData(
            bakedNodes,
            bakedTrackSamples,
            bakedTrackBlocked,
            bakedTrackComplete);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();

        bakedData = data;
        ClearLegacyBakedData();
        NotifyBakedDataChanged();

        Debug.Log(
            $"已迁移烘焙数据到 {AssetDatabase.GetAssetPath(data)}。" +
            "场景/预制体里的旧内联数组已清空。",
            this);
    }

    /// <summary>
    /// 清空烘焙产物（导入或大幅改动谱面后需要重新执行 Bake Stage）。
    /// 运行阶段不会自动重烘焙，进入 Play 前必须重新 Bake。
    /// </summary>
    public void ClearBakedData()
    {
        bakedData = null;
        ClearLegacyBakedData();
        NotifyBakedDataChanged();
    }

    [InitializeOnLoadMethod]
    private static void HookDomainReload()
    {
        EditorApplication.delayCall -= RefreshAllPositions;
        EditorApplication.delayCall += RefreshAllPositions;
    }

    private static void RefreshAllPositions()
    {
        if (Application.isPlaying)
            return;

        foreach (ChartPlayer player in
                 Object.FindObjectsByType<ChartPlayer>(FindObjectsSortMode.None))
        {
            if (player == null || player.BpmTimeline == null)
                continue;

            // 域名重载后主动补做节点力度迁移，避免必须打开时间轴或进入 Play 才生效。
            player.EnsureNodeDataMigrated();
            player.UpdatePos();
        }
    }

    // 由 Marker 调用：只标记，不再自动烘焙
    public void MarkDirty()
    {
        if (dirty)
            return;

        dirty = true;
        EditorUtility.SetDirty(this);       // 刷新 Inspector 状态
    }

    public void QueueUpdatePos(float fromBeat = 0f)
    {
        if (this == null)
            return;

        fromBeat = Mathf.Max(0f, fromBeat);
        if (updatePosQueued)
            queuedUpdateBeat = Mathf.Min(queuedUpdateBeat, fromBeat);
        else
        {
            queuedUpdateBeat = fromBeat;
            updatePosQueued = true;
        }

        if (positionUpdateBatchDepth > 0)
            return;

        EditorApplication.delayCall -= FlushQueuedUpdatePos;
        EditorApplication.delayCall += FlushQueuedUpdatePos;
    }

    public void BeginPositionUpdateBatch()
    {
        positionUpdateBatchDepth++;
    }

    public void EndPositionUpdateBatch(float fallbackFromBeat)
    {
        positionUpdateBatchDepth = Mathf.Max(0, positionUpdateBatchDepth - 1);
        if (positionUpdateBatchDepth > 0)
            return;

        if (updatePosQueued)
            fallbackFromBeat = Mathf.Min(fallbackFromBeat, queuedUpdateBeat);
        QueueUpdatePos(fallbackFromBeat);
    }

    private void FlushQueuedUpdatePos()
    {
        if (this == null || !updatePosQueued)
            return;

        float fromBeat = queuedUpdateBeat;
        updatePosQueued = false;
        UpdatePos(fromBeat);
    }

    private void OnValidate()
    {
        if (!Application.isPlaying)
            RefreshNodeAppearances();
    }
#endif
}
