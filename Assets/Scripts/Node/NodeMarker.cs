using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class NodeMarker : MonoBehaviour, IBeatMappable
{
    public float beat;
    public int order;

    [Tooltip("动作类型：None 无动作 / Jump 跳跃 / FastFall 快速下落 / Respawn 重生点 / " +
             "Linear 直线运动（到下一节点时抵达 Strength 指定的 Y）。")]
    public NodeAction action = NodeAction.Jump;

    [Tooltip("重力：None 不改变 / Normal 反转方向并保留竖直速度 / Reset 反转方向并把垂直速度清零。重力转换永远先于动作执行。")]
    public NodeGravity gravity = NodeGravity.None;

    [Tooltip("自动：不判定、不计分、不显示判定提示，始终跟随轨道；Respawn 自动时经过即保存检查点。")]
    public bool auto;

    [Tooltip("显示：关闭后只在运行时隐藏节点，编辑模式仍然可见。")]
    public bool visible = true;

    [Tooltip("点击方式：Tap 点击（按下即判定，默认）/ Hold 长按（按住直到下一个节点，松开触发尾判）。")]
    public NodeTapMode tapMode = NodeTapMode.Tap;

    [Tooltip("动作力度：Jump 为起跳速度，FastFall 为沿当前重力方向的速度脉冲（越大落得越快），" +
             "Linear 为目标 Y 坐标（0 与负数都有效），Respawn 无效。其余动作 0 表示使用 GameSettings 默认值。")]
    public float strength;

    [HideInInspector] public int index;
    [HideInInspector, System.NonSerialized] public float deltaX;

    [Header("Gravity Indicator")]
    [Tooltip("Gravity 不是 None 时显示的小白圆心。把 Node 下白色 Circle 子物体的 SpriteRenderer 拖到这里。")]
    [SerializeField] private SpriteRenderer gravityDot;

    // 仅供旧数据迁移，不再参与运行逻辑。由 ChartPlayer 统一迁移。
    [HideInInspector] public NodeType type;
    [HideInInspector] public NodeTrigger trigger;

    [System.NonSerialized] private SpriteRenderer nodeRenderer;
    private static bool missingGravityDotReported;

    public bool IsManuallyTriggered => !auto;

    /// <summary>是否为长按节点。</summary>
    public bool IsHold => tapMode == NodeTapMode.Hold;

    public bool HasRouteEffect =>
        action == NodeAction.Jump ||
        action == NodeAction.FastFall ||
        action == NodeAction.Linear ||
        gravity != NodeGravity.None;

    /// <summary>把节点 beat 作为「主拍点」暴露给编辑器统一平移。</summary>
    public void CollectBeatAnchors(List<BeatAnchor> anchors)
    {
        if (anchors != null)
            anchors.Add(new BeatAnchor(beat, d => beat += d));
    }

    public bool UpdatePos(float x, float deltaX)
    {
        Vector3 position = transform.position;
        bool changed = !Mathf.Approximately(position.x, x) ||
            !Mathf.Approximately(this.deltaX, deltaX);
        position.x = x;
        transform.position = position;
        this.deltaX = deltaX;
        return changed;
    }

    public void ApplyAppearance(NodeAppearanceSet appearanceSet)
    {
        if (appearanceSet == null ||
            !appearanceSet.TryGetNodeColor(action, out Color color))
        {
            return;
        }

        EnsureRenderer();
        if (nodeRenderer == null)
            return;

        if (nodeRenderer.color == color)
            return;

        nodeRenderer.color = color;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(nodeRenderer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(nodeRenderer);
        }
#endif
    }

    /// <summary>
    /// 运行时按 visible 隐藏节点；编辑模式一律显示，方便摆位。
    /// 白色重力圆心只由 gravity 决定，并和节点本体一起受 visible 控制。
    /// </summary>
    public void ApplyVisibility()
    {
        EnsureRenderer();
        bool editing = !Application.isPlaying;
        bool showNode = editing || visible;
        if (nodeRenderer != null && nodeRenderer.enabled != showNode)
            nodeRenderer.enabled = showNode;

        ApplyGravityDot(editing || visible);
    }

    private void ApplyGravityDot(bool allowed)
    {
        EnsureGravityDot();
        if (gravityDot == null)
        {
            ReportMissingGravityDot();
            return;
        }

        bool show = allowed && gravity != NodeGravity.None;
        if (gravityDot.enabled != show)
            gravityDot.enabled = show;

        if (!show)
            return;

        if (gravityDot.color != Color.white)
            gravityDot.color = Color.white;

        if (nodeRenderer == null)
            return;

        if (gravityDot.sortingLayerID != nodeRenderer.sortingLayerID)
            gravityDot.sortingLayerID = nodeRenderer.sortingLayerID;

        int sortingOrder = nodeRenderer.sortingOrder + 1;
        if (gravityDot.sortingOrder != sortingOrder)
            gravityDot.sortingOrder = sortingOrder;
    }

    private void EnsureRenderer()
    {
        if (nodeRenderer != null)
            return;

        // 旧 Prefab 里 SpriteRenderer 直接挂在根物体上。
        TryGetComponent(out nodeRenderer);
        if (nodeRenderer != null)
            return;

        // 新 Prefab 把节点本体 Sprite 放在子物体上（Sprite/Apperance），
        // 同层级还放了一个 GravityNode 子物体作为重力圆心。先解析重力圆心，
        // 再取子物体里第一个不是重力圆心的 SpriteRenderer 作为节点本体。
        EnsureGravityDot();
        foreach (SpriteRenderer candidate in
                 GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (candidate == null || candidate == gravityDot)
                continue;
            nodeRenderer = candidate;
            return;
        }
    }

    private void EnsureGravityDot()
    {
        if (gravityDot != null)
            return;

        // 允许把重力圆心子物体命名成 GravityNode（新 Prefab，可能嵌套在 Sprite 下）
        // 或 GravityDot（旧命名），省去手动拖引用。递归查找以兼容嵌套层级。
        gravityDot = FindChildSprite(transform, "GravityNode")
            ?? FindChildSprite(transform, "GravityDot");
    }

    private static SpriteRenderer FindChildSprite(
        Transform parent,
        string childName)
    {
        foreach (Transform child in parent)
        {
            if (child.name == childName &&
                child.TryGetComponent(out SpriteRenderer renderer))
            {
                return renderer;
            }

            SpriteRenderer nested = FindChildSprite(child, childName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    private void ReportMissingGravityDot()
    {
#if UNITY_EDITOR
        if (missingGravityDotReported ||
            gravity == NodeGravity.None ||
            Application.isPlaying)
        {
            return;
        }

        missingGravityDotReported = true;
        Debug.LogWarning(
            "NodeMarker 找不到 GravityNode：请在 Node.prefab 下添加一个名为 " +
            "GravityNode 的子物体，挂白色 Circle 的 SpriteRenderer（缩放约 0.1）。" +
            "也可以手动把该 SpriteRenderer 拖到 Gravity Indicator 字段。",
            this);
#endif
    }

    private void ApplyOwnedAppearance()
    {
        ChartPlayer owner = GetComponentInParent<ChartPlayer>();
        NodeAppearanceSet appearanceSet = owner != null
            ? owner.ResolveNodeAppearanceSet()
            : NodeAppearanceSet.LoadDefault();
        ApplyAppearance(appearanceSet);
    }

    private void Awake()
    {
        EnsureRenderer();
        ApplyOwnedAppearance();
        ApplyVisibility();
    }

#if UNITY_EDITOR
    /// <summary>
    /// 编辑器里任意节点字段（动作、重力、力度、位置等）变化后触发，
    /// 用于让 Chart Timeline 立即失效预览路线并重绘。
    /// </summary>
    public static event System.Action<NodeMarker> EditorChanged;

    private float lastValidatedBeat = float.NaN;
    private NodeAction lastObservedAction;
    private bool actionObserved;

    private void OnValidate()
    {
        // 直线运动默认目标 Y = 节点自身 Y（而非 0）：
        // 仅在动作从非 Linear 切到 Linear 的这一次设置，之后尊重用户手填的值（含 0 / 负数）。
        if (actionObserved &&
            lastObservedAction != NodeAction.Linear &&
            action == NodeAction.Linear)
        {
            strength = transform.position.y;
        }
        lastObservedAction = action;
        actionObserved = true;

        // 直线运动的 Strength 是目标 Y，负数与 0 都有效；其余动作仍要求非负力度。
        if (strength < 0f && action != NodeAction.Linear)
            strength = 0f;

        ApplyOwnedAppearance();
        ApplyVisibility();
        EditorChanged?.Invoke(this);
        ValidateHoldPlacement();
        ValidateLinearPlacement();

        ChartPlayer player = GetComponentInParent<ChartPlayer>();
        if (player == null || player.IsUpdatingPositions)
            return;

        player.MarkDirty();
        if (float.IsNaN(lastValidatedBeat) ||
            !Mathf.Approximately(lastValidatedBeat, beat))
        {
            lastValidatedBeat = beat;
            player.QueueUpdatePos(beat);
        }
    }

    /// <summary>编辑时即时提示长按节点的非法邻接（相邻长按 / 长按为最后一个节点）。</summary>
    private void ValidateHoldPlacement()
    {
        if (tapMode != NodeTapMode.Hold)
            return;

        ChartPlayer player = GetComponentInParent<ChartPlayer>();
        if (player == null || player.IsUpdatingPositions)
            return;

        Transform root = player.scanRoot != null ? player.scanRoot : player.transform;
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        int myIndex = System.Array.IndexOf(markers, this);
        if (myIndex < 0)
            return;

        NodeMarker previous = myIndex > 0 ? markers[myIndex - 1] : null;
        NodeMarker next = myIndex + 1 < markers.Length ? markers[myIndex + 1] : null;

        if (previous != null && previous.tapMode == NodeTapMode.Hold)
        {
            Debug.LogWarning(
                $"[长按] 节点 {name} 与上一个节点 {previous.name} 相邻均为长按，" +
                "长按必须后接点击或自动节点。", this);
        }

        if (next != null && next.tapMode == NodeTapMode.Hold)
        {
            Debug.LogWarning(
                $"[长按] 节点 {name} 与下一个节点 {next.name} 相邻均为长按，" +
                "长按必须后接点击或自动节点。", this);
        }

        if (next == null)
        {
            Debug.LogWarning(
                $"[长按] 节点 {name} 是最后一个节点，长按没有下一个节点可用于尾判。", this);
        }
    }

    private void Reset() => OnValidate();

    /// <summary>
    /// 编辑时即时提示直线运动节点的非法邻接：直线运动必须有下一节点作为终点，
    /// 且两者不能在同一拍（否则直线段时长为 0）。
    /// </summary>
    private void ValidateLinearPlacement()
    {
        if (action != NodeAction.Linear)
            return;

        ChartPlayer player = GetComponentInParent<ChartPlayer>();
        if (player == null || player.IsUpdatingPositions)
            return;

        Transform root = player.scanRoot != null ? player.scanRoot : player.transform;
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        int myIndex = System.Array.IndexOf(markers, this);
        if (myIndex < 0)
            return;

        NodeMarker next = myIndex + 1 < markers.Length ? markers[myIndex + 1] : null;
        if (next == null)
        {
            Debug.LogWarning(
                $"[直线运动] 节点 {name} 是最后一个节点，没有下一节点作为终点，" +
                "直线运动不会生效。", this);
            return;
        }

        if (next.beat <= beat + 0.0001f)
        {
            Debug.LogWarning(
                $"[直线运动] 节点 {name} 与下一个节点 {next.name} 在同一拍，" +
                "直线段时长为 0，无法生成轨迹。", this);
        }
    }
#endif
}
