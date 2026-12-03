using System;
using System.Collections.Generic;
using UnityEngine;

public readonly struct PerfectRouteConfig
{
    public PerfectRouteConfig(PhysicsActionMode mode, float uprightAngle)
    {
        JumpVelocity = mode.JumpVelocity;
        GravityScale = mode.GravityScale;
        FastFallImpulse = mode.FastFallImpulse;
        AngularSpeed = mode.AngularSpeed;
        GroundLayers = mode.GroundLayers;
        BlockingLayers = mode.BlockingLayers;
        BlockedCheckWindow = mode.BlockedCheckWindow;
        MinMoveDistance = mode.MinMoveDistance;
        CollisionSkin = mode.CollisionSkin;
        GroundProbeDistance = mode.GroundProbeDistance;
        UprightAngle = Mathf.DeltaAngle(0f, uprightAngle);
    }

    public float JumpVelocity { get; }
    public float GravityScale { get; }
    public float FastFallImpulse { get; }
    public float AngularSpeed { get; }
    public LayerMask GroundLayers { get; }
    public LayerMask BlockingLayers { get; }
    public float BlockedCheckWindow { get; }
    public float MinMoveDistance { get; }
    public float CollisionSkin { get; }
    public float GroundProbeDistance { get; }
    public float UprightAngle { get; }
}

public enum PerfectRouteBuildFailureReason
{
    None,
    MissingBpmTimeline,
    MissingBodyCollider,
    Blocked,
    SimulationIncomplete
}

public readonly struct PerfectRouteBuildFailure
{
    public PerfectRouteBuildFailure(
        PerfectRouteBuildFailureReason reason,
        double songTime,
        Vector2 position,
        float verticalSpeed,
        float angle,
        bool grounded,
        int previousNodeIndex,
        int targetNodeIndex,
        float targetNodeBeat,
        Vector2 targetNodePosition,
        string blockingObjectName,
        string blockingLayerName,
        Vector2 blockingPoint,
        Vector2 blockingNormal)
    {
        Reason = reason;
        SongTime = songTime;
        Position = position;
        VerticalSpeed = verticalSpeed;
        Angle = angle;
        Grounded = grounded;
        PreviousNodeIndex = previousNodeIndex;
        TargetNodeIndex = targetNodeIndex;
        TargetNodeBeat = targetNodeBeat;
        TargetNodePosition = targetNodePosition;
        BlockingObjectName = blockingObjectName;
        BlockingLayerName = blockingLayerName;
        BlockingPoint = blockingPoint;
        BlockingNormal = blockingNormal;
    }

    public PerfectRouteBuildFailureReason Reason { get; }
    public double SongTime { get; }
    public Vector2 Position { get; }
    public float VerticalSpeed { get; }
    public float Angle { get; }
    public bool Grounded { get; }
    public int PreviousNodeIndex { get; }
    public int TargetNodeIndex { get; }
    public float TargetNodeBeat { get; }
    public Vector2 TargetNodePosition { get; }
    public string BlockingObjectName { get; }
    public string BlockingLayerName { get; }
    public Vector2 BlockingPoint { get; }
    public Vector2 BlockingNormal { get; }
    public bool Failed => Reason != PerfectRouteBuildFailureReason.None;
}

[Serializable]
public struct PerfectRouteSample
{
    [SerializeField] private double time;
    [SerializeField] private Vector2 position;
    [SerializeField] private float verticalSpeed;
    [SerializeField] private float angle;
    [SerializeField] private bool grounded;
    [SerializeField] private bool gravityInverted;
    [SerializeField] private float gravityAccelerationY;

    public PerfectRouteSample(
        double time,
        Vector2 position,
        float verticalSpeed,
        float angle,
        bool grounded,
        bool gravityInverted,
        float gravityAccelerationY)
    {
        this.time = time;
        this.position = position;
        this.verticalSpeed = verticalSpeed;
        this.angle = angle;
        this.grounded = grounded;
        this.gravityInverted = gravityInverted;
        this.gravityAccelerationY = gravityAccelerationY;
    }

    public double Time => time;
    public Vector2 Position => position;
    public float VerticalSpeed => verticalSpeed;
    public float Angle => angle;
    public bool Grounded => grounded;
    public bool GravityInverted => gravityInverted;
    public float GravityAccelerationY => gravityAccelerationY;
}

public sealed class PerfectRoute
{
    private readonly PerfectRouteSample[] samples;

    internal PerfectRoute(
        PerfectRouteSample[] samples,
        bool blocked,
        bool complete)
    {
        this.samples = samples ?? Array.Empty<PerfectRouteSample>();
        Blocked = blocked;
        IsComplete = complete;
    }

    public IReadOnlyList<PerfectRouteSample> Samples => samples;
    public int Count => samples.Length;
    public bool Blocked { get; }
    public bool IsComplete { get; }

    public bool TrySampleAt(double songTime, out PerfectRouteSample sample)
    {
        if (samples.Length == 0)
        {
            sample = default;
            return false;
        }

        if (songTime <= samples[0].Time)
        {
            sample = samples[0];
            return true;
        }

        if (songTime >= samples[samples.Length - 1].Time)
        {
            sample = samples[samples.Length - 1];
            return songTime <= samples[samples.Length - 1].Time + 0.00001d;
        }

        int upper = FindUpperIndex(songTime);
        PerfectRouteSample from = samples[upper - 1];
        PerfectRouteSample to = samples[upper];
        double span = to.Time - from.Time;
        if (span <= 0.0000001d)
        {
            sample = to;
            return true;
        }

        float progress = Mathf.Clamp01(
            (float)((songTime - from.Time) / span));
        sample = new PerfectRouteSample(
            songTime,
            Vector2.Lerp(from.Position, to.Position, progress),
            Mathf.Lerp(from.VerticalSpeed, to.VerticalSpeed, progress),
            Mathf.LerpAngle(from.Angle, to.Angle, progress),
            from.Grounded,
            from.GravityInverted,
            from.GravityAccelerationY);
        return true;
    }

    private int FindUpperIndex(double songTime)
    {
        int low = 1;
        int high = samples.Length - 1;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (samples[middle].Time <= songTime)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }
}

public static class PerfectRouteBuilder
{
    private const int MaxSimulationSteps = 1000000;
    private const double TimeEpsilon = 0.00001d;

    public static PerfectRoute Build(
        Vector2 startPosition,
        double startSongTime,
        IReadOnlyList<NodeData> nodes,
        BpmTimeline bpmTimeline,
        PerfectRouteConfig config,
        BoxCollider2D bodyCollider,
        Rigidbody2D body,
        double endSongTime,
        Func<Collider2D, double, bool> colliderActive = null)
    {
        return Build(
            startPosition,
            startSongTime,
            nodes,
            bpmTimeline,
            config,
            bodyCollider,
            body,
            endSongTime,
            out _,
            colliderActive);
    }

    public static PerfectRoute Build(
        Vector2 startPosition,
        double startSongTime,
        IReadOnlyList<NodeData> nodes,
        BpmTimeline bpmTimeline,
        PerfectRouteConfig config,
        BoxCollider2D bodyCollider,
        Rigidbody2D body,
        double endSongTime,
        out PerfectRouteBuildFailure failure,
        Func<Collider2D, double, bool> colliderActive = null)
    {
        failure = default;
        if (bpmTimeline == null)
        {
            failure = CreateFailure(
                PerfectRouteBuildFailureReason.MissingBpmTimeline,
                startSongTime,
                new RouteState { Position = startPosition },
                nodes,
                bpmTimeline,
                default);
            return null;
        }

        if (bodyCollider == null)
        {
            failure = CreateFailure(
                PerfectRouteBuildFailureReason.MissingBodyCollider,
                startSongTime,
                new RouteState { Position = startPosition },
                nodes,
                bpmTimeline,
                default);
            return null;
        }

        Physics2D.SyncTransforms();
        double fixedDeltaTime = Mathf.Max(0.0001f, Time.fixedDeltaTime);
        endSongTime = Math.Max(startSongTime, endSongTime);

        bool gravityInverted = false;
        var actions = new List<RouteAction>();
        if (nodes != null)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                NodeData node = nodes[i];
                if (node == null)
                    continue;

                double noteTime = bpmTimeline.BeatToSeconds(node.beat);
                if (noteTime < startSongTime - TimeEpsilon)
                {
                    ApplyPastNodeAction(
                        ref gravityInverted,
                        node);
                    continue;
                }

                if (node.HasRouteEffect)
                {
                    double nextEndTime = 0d;
                    float nextEndX = 0f;
                    if (node.action == NodeAction.Linear)
                    {
                        FindNextNodeForLinear(
                            nodes,
                            bpmTimeline,
                            noteTime,
                            out nextEndTime,
                            out nextEndX);
                    }

                    actions.Add(new RouteAction(
                        noteTime,
                        node.action,
                        node.gravity,
                        node.strength,
                        nextEndTime,
                        nextEndX));
                }
            }
        }

        var samples = new List<PerfectRouteSample>();
        var xTimeline = new RouteXTimeline(
            startPosition,
            startSongTime,
            nodes,
            bpmTimeline);
        var state = new RouteState
        {
            Position = startPosition,
            Angle = config.UprightAngle,
            GravityInverted = gravityInverted
        };
        var physics = new RoutePhysics(
            config,
            bodyCollider,
            body,
            state,
            colliderActive);
        physics.SetSongTime(startSongTime);
        state.Grounded = physics.HasSupport(
            state.Position,
            state.Angle);

        bool linearActive = false;
        double linearStartTime = 0d;
        double linearEndTime = 0d;
        float linearStartX = 0f;
        float linearEndX = 0f;
        float linearStartY = 0f;
        float linearTargetY = 0f;

        int nextActionIndex = 0;
        while (nextActionIndex < actions.Count &&
               actions[nextActionIndex].Time <= startSongTime + TimeEpsilon)
        {
            ApplyNodeAction(
                state,
                config,
                actions[nextActionIndex],
                out bool startsLinear);
            if (startsLinear)
            {
                linearActive = true;
                linearStartTime = startSongTime;
                linearEndTime = actions[nextActionIndex].LinearEndTime;
                linearStartX = state.Position.x;
                linearEndX = actions[nextActionIndex].LinearEndX;
                linearStartY = state.Position.y;
                linearTargetY = actions[nextActionIndex].Strength;
            }

            nextActionIndex++;
        }

        samples.Add(ToSample(startSongTime, state, config));

        bool blocked = false;
        bool complete = endSongTime <= startSongTime + TimeEpsilon;
        double previousTickTime = startSongTime;
        int step = 1;
        while (!complete && step <= MaxSimulationSteps)
        {
            double tickTime =
                startSongTime + step * fixedDeltaTime;
            if (tickTime > endSongTime + TimeEpsilon)
            {
                tickTime = endSongTime;
                complete = true;
            }

            float targetX = xTimeline.Sample((float)tickTime);
            float deltaTime =
                (float)(tickTime - previousTickTime);
            physics.SetSongTime(tickTime);

            bool routeBlocked;
            RouteBlockInfo blockInfo;
            if (linearActive)
            {
                float progress = ResolveLinearProgress(
                    tickTime,
                    targetX,
                    linearStartTime,
                    linearEndTime,
                    linearStartX,
                    linearEndX);
                float targetY = Mathf.Lerp(
                    linearStartY,
                    linearTargetY,
                    progress);
                routeBlocked = physics.StepLinear(
                    targetX,
                    targetY,
                    progress,
                    deltaTime,
                    out blockInfo);
                if (progress >= 1f && !routeBlocked)
                {
                    linearActive = false;
                    // 终点正好落在平台上时直接保持 grounded，避免恢复物理后多掉一帧。
                    state.Grounded = physics.HasSupport(
                        state.Position,
                        state.Angle);
                    if (state.Grounded)
                        state.VerticalSpeed = 0f;
                }
            }
            else
            {
                routeBlocked = physics.Step(
                    targetX,
                    deltaTime,
                    out blockInfo);
            }

            if (routeBlocked)
            {
                blocked = true;
                failure = CreateFailure(
                    PerfectRouteBuildFailureReason.Blocked,
                    tickTime,
                    state,
                    nodes,
                    bpmTimeline,
                    blockInfo);
                break;
            }

            while (nextActionIndex < actions.Count &&
                   actions[nextActionIndex].Time <=
                   tickTime + TimeEpsilon)
            {
                RouteAction routeAction = actions[nextActionIndex];
                ApplyNodeAction(
                    state,
                    config,
                    routeAction,
                    out bool startsLinear);
                if (startsLinear)
                {
                    linearActive = true;
                    linearStartTime = tickTime;
                    linearEndTime = routeAction.LinearEndTime;
                    linearStartX = state.Position.x;
                    linearEndX = routeAction.LinearEndX;
                    linearStartY = state.Position.y;
                    linearTargetY = routeAction.Strength;
                }

                nextActionIndex++;
            }

            samples.Add(ToSample(tickTime, state, config));
            previousTickTime = tickTime;
            if (tickTime >= endSongTime - TimeEpsilon)
                complete = true;
            step++;
        }

        if (!blocked && !complete)
        {
            failure = CreateFailure(
                PerfectRouteBuildFailureReason.SimulationIncomplete,
                endSongTime,
                state,
                nodes,
                bpmTimeline,
                default);
        }

        return new PerfectRoute(samples.ToArray(), blocked, complete);
    }

    private static PerfectRouteBuildFailure CreateFailure(
        PerfectRouteBuildFailureReason reason,
        double songTime,
        RouteState state,
        IReadOnlyList<NodeData> nodes,
        BpmTimeline bpmTimeline,
        RouteBlockInfo blockInfo)
    {
        FindNodeContext(
            nodes,
            bpmTimeline,
            songTime,
            out int previousNodeIndex,
            out int targetNodeIndex);

        float targetBeat = 0f;
        Vector2 targetPosition = default;
        if (targetNodeIndex >= 0 &&
            targetNodeIndex < nodes.Count &&
            nodes[targetNodeIndex] != null)
        {
            targetBeat = nodes[targetNodeIndex].beat;
            targetPosition = nodes[targetNodeIndex].position;
        }

        string blockingObjectName = string.Empty;
        string blockingLayerName = string.Empty;
        Vector2 blockingPoint = default;
        Vector2 blockingNormal = default;
        if (blockInfo.HasHit)
        {
            Collider2D collider = blockInfo.Hit.collider;
            if (collider != null)
            {
                blockingObjectName =
                    BuildHierarchyPath(collider.transform);
                blockingLayerName =
                    LayerMask.LayerToName(collider.gameObject.layer);
            }

            blockingPoint = blockInfo.Hit.point;
            blockingNormal = blockInfo.Hit.normal;
        }

        return new PerfectRouteBuildFailure(
            reason,
            songTime,
            state.Position,
            state.VerticalSpeed,
            state.Angle,
            state.Grounded,
            previousNodeIndex,
            targetNodeIndex,
            targetBeat,
            targetPosition,
            blockingObjectName,
            blockingLayerName,
            blockingPoint,
            blockingNormal);
    }

    private static string BuildHierarchyPath(Transform transform)
    {
        if (transform == null)
            return string.Empty;

        var names = new List<string>();
        Transform current = transform;
        while (current != null)
        {
            names.Add(current.name);
            current = current.parent;
        }

        names.Reverse();
        return string.Join("/", names);
    }

    private static void FindNodeContext(
        IReadOnlyList<NodeData> nodes,
        BpmTimeline bpmTimeline,
        double songTime,
        out int previousNodeIndex,
        out int targetNodeIndex)
    {
        previousNodeIndex = -1;
        targetNodeIndex = -1;
        if (nodes == null || bpmTimeline == null)
            return;

        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null)
                continue;

            double nodeTime = bpmTimeline.BeatToSeconds(node.beat);
            if (nodeTime <= songTime + TimeEpsilon)
            {
                previousNodeIndex = i;
                continue;
            }

            targetNodeIndex = i;
            break;
        }
    }

    private static PerfectRouteSample ToSample(
        double time,
        RouteState state,
        PerfectRouteConfig config)
    {
        float gravityAcceleration =
            Physics2D.gravity.y *
            config.GravityScale *
            (state.GravityInverted ? -1f : 1f);

        return new PerfectRouteSample(
            time,
            state.Position,
            state.VerticalSpeed,
            state.Angle,
            state.Grounded,
            state.GravityInverted,
            gravityAcceleration);
    }

    /// <summary>
    /// 执行节点动作。直线运动本身不在这一刻改变位置，只清掉竖直状态并交给
    /// 后续的直线段（<paramref name="startsLinear"/> 为 true 时由调用方接管）。
    /// </summary>
    private static void ApplyNodeAction(
        RouteState state,
        PerfectRouteConfig config,
        RouteAction routeAction,
        out bool startsLinear)
    {
        // 只要不是 None，就先做重力转换；Jump / FastFall 再基于新的重力方向执行。
        ApplyGravity(state, routeAction.Gravity);

        startsLinear = false;
        float supportNormalY = state.GravityInverted ? -1f : 1f;
        switch (routeAction.Action)
        {
            case NodeAction.Jump:
                BeginJump(
                    state,
                    config,
                    supportNormalY,
                    routeAction.Strength);
                break;

            case NodeAction.FastFall:
                ApplyFastFallImpulse(
                    state,
                    config,
                    supportNormalY,
                    routeAction.Strength);
                break;

            case NodeAction.Linear:
                state.Grounded = false;
                state.VerticalSpeed = 0f;
                state.Angle = config.UprightAngle;
                startsLinear =
                    routeAction.LinearEndTime >
                    routeAction.Time + TimeEpsilon;
                break;
        }
    }

    private static void ApplyGravity(
        RouteState state,
        NodeGravity gravity)
    {
        switch (gravity)
        {
            case NodeGravity.Normal:
                state.GravityInverted = !state.GravityInverted;
                state.Grounded = false;
                break;

            case NodeGravity.Reset:
                state.GravityInverted = !state.GravityInverted;
                state.Grounded = false;
                state.VerticalSpeed = 0f;
                break;
        }
    }

    private static void BeginJump(
        RouteState state,
        PerfectRouteConfig config,
        float supportNormalY,
        float strength)
    {
        state.Grounded = false;
        state.VerticalSpeed = supportNormalY *
            NodeData.ResolveStrength(strength, config.JumpVelocity);
    }

    private static void ApplyFastFallImpulse(
        RouteState state,
        PerfectRouteConfig config,
        float supportNormalY,
        float strength)
    {
        state.Grounded = false;
        // 朝角色当前重力的方向加速：正常重力向下，反转重力向上。
        state.VerticalSpeed -=
            supportNormalY *
            NodeData.ResolveStrength(strength, config.FastFallImpulse);
    }

    private static void ApplyPastNodeAction(
        ref bool gravityInverted,
        NodeData node)
    {
        if (node == null)
            return;

        switch (node.gravity)
        {
            case NodeGravity.Normal:
            case NodeGravity.Reset:
                gravityInverted = !gravityInverted;
                break;
        }
    }

    private readonly struct RouteAction
    {
        public RouteAction(
            double time,
            NodeAction action,
            NodeGravity gravity,
            float strength,
            double linearEndTime,
            float linearEndX)
        {
            Time = time;
            Action = action;
            Gravity = gravity;
            Strength = strength;
            LinearEndTime = linearEndTime;
            LinearEndX = linearEndX;
        }

        public double Time { get; }
        public NodeAction Action { get; }
        public NodeGravity Gravity { get; }
        public float Strength { get; }

        /// <summary>直线运动的结束时刻（下一节点时刻）；0 表示没有可用的下一节点。</summary>
        public double LinearEndTime { get; }

        /// <summary>直线运动的终点 X（下一节点的 X）。</summary>
        public float LinearEndX { get; }
    }

    /// <summary>
    /// 找到当前节点之后最近的节点，作为直线运动的终点；返回 false 表示没有下一节点。
    /// </summary>
    private static bool FindNextNodeForLinear(
        IReadOnlyList<NodeData> nodes,
        BpmTimeline bpmTimeline,
        double noteTime,
        out double endTime,
        out float endX)
    {
        endTime = 0d;
        endX = 0f;
        if (nodes == null || bpmTimeline == null)
            return false;

        bool found = false;
        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData candidate = nodes[i];
            if (candidate == null)
                continue;

            double candidateTime =
                bpmTimeline.BeatToSeconds(candidate.beat);
            if (candidateTime <= noteTime + TimeEpsilon)
                continue;

            if (found && candidateTime >= endTime)
                continue;

            found = true;
            endTime = candidateTime;
            endX = candidate.position.x;
        }

        return found && endTime > noteTime + TimeEpsilon;
    }

    /// <summary>
    /// 直线段的进度。优先按 X 进度插值，保证在空间上是一条直线（变速 BPM 也不会弯）；
    /// X 不前进时退回按时间插值。
    /// </summary>
    private static float ResolveLinearProgress(
        double tickTime,
        float targetX,
        double startTime,
        double endTime,
        float startX,
        float endX)
    {
        float span = endX - startX;
        if (span > 0.0001f)
            return Mathf.Clamp01((targetX - startX) / span);

        if (endTime > startTime + TimeEpsilon)
        {
            return Mathf.Clamp01(
                (float)((tickTime - startTime) / (endTime - startTime)));
        }

        return 1f;
    }

    private sealed class RouteState
    {
        public Vector2 Position;
        public float VerticalSpeed;
        public float Angle;
        public bool Grounded;
        public bool GravityInverted;
        public float BlockedElapsed;
        public int BlockedDirection;
    }

    private sealed class RouteXTimeline
    {
        private readonly double[] times;
        private readonly float[] positions;

        public RouteXTimeline(
            Vector2 startPosition,
            double startSongTime,
            IReadOnlyList<NodeData> nodes,
            BpmTimeline bpmTimeline)
        {
            var routeTimes = new List<double>();
            var routePositions = new List<float>();
            routeTimes.Add(startSongTime);
            routePositions.Add(startPosition.x);

            if (nodes != null)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    NodeData node = nodes[i];
                    if (node == null)
                        continue;

                    double noteTime =
                        bpmTimeline.BeatToSeconds(node.beat);
                    if (noteTime <= startSongTime + TimeEpsilon)
                        continue;

                    routeTimes.Add(noteTime);
                    routePositions.Add(node.position.x);
                }
            }

            times = routeTimes.ToArray();
            positions = routePositions.ToArray();
        }

        public float Sample(float songTime)
        {
            if (times.Length == 0)
                return 0f;
            if (songTime <= times[0])
                return positions[0];
            if (songTime >= times[times.Length - 1])
                return positions[positions.Length - 1];

            int low = 1;
            int high = times.Length - 1;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (times[middle] <= songTime)
                    low = middle + 1;
                else
                    high = middle;
            }

            int upper = low;
            int lower = upper - 1;
            double span = times[upper] - times[lower];
            if (span <= TimeEpsilon)
                return positions[upper];

            float progress = Mathf.Clamp01(
                (float)((songTime - times[lower]) / span));
            return Mathf.Lerp(
                positions[lower],
                positions[upper],
                progress);
        }
    }

    private sealed class RoutePhysics
    {
        private readonly PerfectRouteConfig config;
        private readonly BoxCollider2D bodyCollider;
        private readonly Rigidbody2D body;
        private readonly ContactFilter2D groundFilter;
        private readonly ContactFilter2D blockingFilter;
        private readonly ContactFilter2D solidFilter;
        private readonly RaycastHit2D[] castHits =
            new RaycastHit2D[16];
        private readonly RouteState state;
        private readonly Func<Collider2D, double, bool> colliderActive;
        private double currentSongTime;

        public RoutePhysics(
            PerfectRouteConfig config,
            BoxCollider2D bodyCollider,
            Rigidbody2D body,
            RouteState state,
            Func<Collider2D, double, bool> colliderActive)
        {
            this.config = config;
            this.bodyCollider = bodyCollider;
            this.body = body;
            this.state = state;
            this.colliderActive = colliderActive;

            groundFilter = new ContactFilter2D
            {
                useTriggers = false,
                useLayerMask = true,
                layerMask = config.GroundLayers.value
            };
            blockingFilter = new ContactFilter2D
            {
                useTriggers = false,
                useLayerMask = true,
                layerMask = config.BlockingLayers.value
            };
            solidFilter = new ContactFilter2D
            {
                useTriggers = false,
                useLayerMask = true,
                layerMask =
                    config.BlockingLayers.value |
                    config.GroundLayers.value
            };
        }

        public void SetSongTime(double songTime)
        {
            currentSongTime = songTime;
        }

        public bool HasSupport(Vector2 position, float angle)
        {
            return TryGetSupportHit(
                position,
                angle,
                config.GroundProbeDistance + config.CollisionSkin,
                out _);
        }

        public bool Step(
            float targetX,
            float deltaTime,
            out RouteBlockInfo blockInfo)
        {
            blockInfo = default;
            float safeDeltaTime = Mathf.Max(0.0001f, deltaTime);
            float deltaX = targetX - state.Position.x;
            bool horizontallyBlocked =
                TryGetBlockingHit(deltaX, out RaycastHit2D blockingHit);
            if (UpdateBlockedState(
                    horizontallyBlocked,
                    deltaX,
                    safeDeltaTime))
            {
                blockInfo = new RouteBlockInfo(blockingHit);
                return true;
            }

            Vector2 nextPosition = state.Position;
            if (!horizontallyBlocked)
                nextPosition.x = targetX;

            if (state.Grounded &&
                !HasSupport(
                    new Vector2(nextPosition.x, state.Position.y),
                    state.Angle))
            {
                state.Grounded = false;
                state.VerticalSpeed = 0f;
            }

            if (state.Grounded)
            {
                state.VerticalSpeed = 0f;
                state.Angle = config.UprightAngle;
            }
            else
            {
                state.Angle = Mathf.DeltaAngle(
                    0f,
                    state.Angle +
                    config.AngularSpeed * safeDeltaTime);
                state.VerticalSpeed +=
                    GravityAccelerationY *
                    safeDeltaTime;

                ResolveVerticalMotion(
                    ref nextPosition,
                    ref state.Angle,
                    state.VerticalSpeed * safeDeltaTime,
                    out _,
                    out _);
            }

            state.Position = nextPosition;
            return false;
        }

        /// <summary>
        /// 直线运动：X 仍由拍点时间轴驱动，Y 在本步内朝目标 Y 直线推进。
        /// 保留平台碰撞：横向被挡超窗、或直线被平台挡住（含中途落在平台上），
        /// 都按轨道受阻让烘焙失败，避免角色穿模或偏离直线。
        /// </summary>
        public bool StepLinear(
            float targetX,
            float targetY,
            float progress,
            float deltaTime,
            out RouteBlockInfo blockInfo)
        {
            blockInfo = default;
            float safeDeltaTime = Mathf.Max(0.0001f, deltaTime);

            // 直线段内角色不“站”在任何东西上，但横向检测仍按当前角度做 BoxCast。
            state.Grounded = false;
            state.VerticalSpeed = 0f;
            state.Angle = config.UprightAngle;

            float deltaX = targetX - state.Position.x;
            bool horizontallyBlocked =
                TryGetBlockingHit(deltaX, out RaycastHit2D blockingHit);
            if (UpdateBlockedState(
                    horizontallyBlocked,
                    deltaX,
                    safeDeltaTime))
            {
                blockInfo = new RouteBlockInfo(blockingHit);
                return true;
            }

            Vector2 nextPosition = state.Position;
            if (!horizontallyBlocked)
                nextPosition.x = targetX;

            bool obstructed = ResolveVerticalMotion(
                ref nextPosition,
                ref state.Angle,
                targetY - state.Position.y,
                out RaycastHit2D verticalHit,
                out bool landed);
            state.Position = nextPosition;

            // 终点那一帧允许落在平台上；其余任何竖直阻挡都视为直线被平台挡住。
            if (obstructed || (landed && progress < 1f))
            {
                blockInfo = new RouteBlockInfo(verticalHit);
                return true;
            }

            return false;
        }

        private bool UpdateBlockedState(
            bool horizontallyBlocked,
            float deltaX,
            float deltaTime)
        {
            if (Mathf.Abs(deltaX) < config.MinMoveDistance)
            {
                ResetBlockedState();
                return false;
            }

            int direction = deltaX > 0f ? 1 : -1;
            if (state.BlockedDirection != direction)
            {
                ResetBlockedState();
                state.BlockedDirection = direction;
            }

            if (!horizontallyBlocked)
            {
                state.BlockedElapsed = 0f;
                return false;
            }

            state.BlockedElapsed += deltaTime;
            if (state.BlockedElapsed < config.BlockedCheckWindow)
                return false;

            ResetBlockedState();
            return true;
        }

        private void ResetBlockedState()
        {
            state.BlockedElapsed = 0f;
            state.BlockedDirection = 0;
        }

        private bool TryGetBlockingHit(
            float deltaX,
            out RaycastHit2D blockingHit)
        {
            blockingHit = default;
            float distance = Mathf.Abs(deltaX);
            if (distance < config.MinMoveDistance)
                return false;

            Vector2 direction =
                deltaX > 0f ? Vector2.right : Vector2.left;
            Vector2 castPosition = state.Position;
            if (state.Grounded)
            {
                castPosition +=
                    Vector2.up *
                    SupportNormalY *
                    (config.GroundProbeDistance +
                     config.CollisionSkin +
                     0.02f);
            }

            int count = CastAtPose(
                castPosition,
                state.Angle,
                direction,
                distance + config.CollisionSkin,
                blockingFilter);

            for (int i = 0; i < count; i++)
            {
                RaycastHit2D hit = castHits[i];
                if (IsIgnoredHit(hit))
                    continue;

                if (Vector2.Dot(hit.normal, direction) <= -0.55f)
                {
                    blockingHit = hit;
                    return true;
                }
            }

            return false;
        }

        private bool TryGetSupportHit(
            Vector2 position,
            float angle,
            float distance,
            out RaycastHit2D supportHit)
        {
            supportHit = default;
            Vector2 supportNormal =
                Vector2.up * SupportNormalY;
            float probeLift = Mathf.Max(
                config.GroundProbeDistance,
                config.CollisionSkin * 2f);
            Vector2 probePosition =
                position + supportNormal * probeLift;
            int count = CastAtPose(
                probePosition,
                angle,
                -supportNormal,
                distance + probeLift,
                groundFilter);

            float nearestDistance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit2D hit = castHits[i];
                if (IsIgnoredHit(hit) ||
                    Vector2.Dot(hit.normal, supportNormal) <= 0.5f ||
                    hit.distance >= nearestDistance)
                {
                    continue;
                }

                nearestDistance = hit.distance;
                supportHit = hit;
            }

            return nearestDistance < float.PositiveInfinity;
        }

        /// <summary>
        /// 竖直解算。返回 true 表示被非支撑面挡住（顶头 / 逆着重力撞墙）；
        /// <paramref name="landed"/> 表示落在支撑面上。
        /// </summary>
        private bool ResolveVerticalMotion(
            ref Vector2 position,
            ref float angle,
            float displacement,
            out RaycastHit2D blockingHit,
            out bool landed)
        {
            blockingHit = default;
            landed = false;
            if (Mathf.Abs(displacement) < 0.00001f)
                return false;

            Vector2 direction =
                displacement > 0f ? Vector2.up : Vector2.down;
            int count = CastAtPose(
                position,
                angle,
                direction,
                Mathf.Abs(displacement) + config.CollisionSkin,
                solidFilter);

            RaycastHit2D nearestHit = default;
            float nearestDistance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit2D hit = castHits[i];
                if (IsIgnoredHit(hit) ||
                    Vector2.Dot(hit.normal, direction) > -0.1f ||
                    hit.distance >= nearestDistance)
                {
                    continue;
                }

                nearestDistance = hit.distance;
                nearestHit = hit;
            }

            if (nearestDistance == float.PositiveInfinity)
            {
                position += direction * Mathf.Abs(displacement);
                return false;
            }

            float allowedDistance =
                Mathf.Max(
                    0f,
                    nearestDistance - config.CollisionSkin);
            position += direction * allowedDistance;
            blockingHit = nearestHit;

            bool movingTowardSupport =
                direction.y * SupportNormalY < 0f;
            bool hitSupport =
                Vector2.Dot(
                    nearestHit.normal,
                    Vector2.up * SupportNormalY) > 0.5f;

            if (movingTowardSupport && hitSupport)
            {
                state.Grounded = true;
                state.VerticalSpeed = 0f;
                LandOnSupport(
                    ref position,
                    ref angle,
                    nearestHit);
                landed = true;
                return false;
            }

            state.VerticalSpeed = 0f;
            return true;
        }

        private void LandOnSupport(
            ref Vector2 position,
            ref float angle,
            RaycastHit2D hit)
        {
            angle = config.UprightAngle;

            Vector2 halfSize = GetColliderWorldSize() * 0.5f;
            float radians = angle * Mathf.Deg2Rad;
            Vector2 localX = new Vector2(
                Mathf.Cos(radians),
                Mathf.Sin(radians));
            Vector2 localY = new Vector2(
                -Mathf.Sin(radians),
                Mathf.Cos(radians));
            float supportExtent =
                Mathf.Abs(Vector2.Dot(hit.normal, localX)) *
                halfSize.x +
                Mathf.Abs(Vector2.Dot(hit.normal, localY)) *
                halfSize.y;
            Vector2 colliderOffset =
                GetColliderCenter(position, angle) - position;
            Vector2 uprightCenter =
                hit.point +
                hit.normal *
                (supportExtent + config.CollisionSkin);
            position.y = uprightCenter.y - colliderOffset.y;
        }

        private int CastAtPose(
            Vector2 position,
            float angle,
            Vector2 direction,
            float distance,
            ContactFilter2D filter)
        {
            return Physics2D.BoxCast(
                GetColliderCenter(position, angle),
                GetColliderWorldSize(),
                angle,
                direction,
                filter,
                castHits,
                distance);
        }

        private Vector2 GetColliderCenter(
            Vector2 position,
            float angle)
        {
            Vector3 lossyScale = bodyCollider.transform.lossyScale;
            Vector3 scaledOffset = Vector3.Scale(
                bodyCollider.offset,
                lossyScale);
            Vector2 rotatedOffset =
                Quaternion.Euler(0f, 0f, angle) * scaledOffset;
            return position + rotatedOffset;
        }

        private Vector2 GetColliderWorldSize()
        {
            Vector3 lossyScale = bodyCollider.transform.lossyScale;
            return new Vector2(
                Mathf.Abs(bodyCollider.size.x * lossyScale.x),
                Mathf.Abs(bodyCollider.size.y * lossyScale.y));
        }

        private bool IsIgnoredHit(RaycastHit2D hit)
        {
            Collider2D hitCollider = hit.collider;
            if (hitCollider == null || hitCollider.isTrigger)
                return true;

            if (hitCollider == bodyCollider ||
                (body != null &&
                 hitCollider.attachedRigidbody == body))
            {
                return true;
            }

            if (colliderActive != null &&
                !colliderActive(hitCollider, currentSongTime))
            {
                return true;
            }

            return hitCollider.GetComponentInParent<NodeMarker>() != null;
        }

        private float GravityAccelerationY =>
            Physics2D.gravity.y *
            config.GravityScale *
            (state.GravityInverted ? -1f : 1f);

        private float SupportNormalY =>
            state.GravityInverted ? -1f : 1f;
    }

    private readonly struct RouteBlockInfo
    {
        public RouteBlockInfo(RaycastHit2D hit)
        {
            Hit = hit;
        }

        public RaycastHit2D Hit { get; }
        public bool HasHit => Hit.collider != null;
    }
}
