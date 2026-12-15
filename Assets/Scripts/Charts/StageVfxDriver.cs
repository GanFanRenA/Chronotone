using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// 视效事件运行时调度器：读取 ChartPlayer.VfxEvents，按 Player.SongTime 触发。
///
/// 屏幕震动通过 Cinemachine 的 CinemachineBasicMultiChannelPerlin 噪声实现——
/// 到达拍点后，在持续时间内按线性衰减设置 AmplitudeGain，频率用 FrequencyGain。
/// 该噪声组件应挂在场景里的 CinemachineCamera 物体上（与 CinemachineCamera 同级），
/// 并为其 NoiseProfile 赋值一个 NoiseSettings（例如 6D Shake 预设）。
///
/// 镜头锁定（CameraLock）通过暂时解除当前 CinemachineCamera 的 Follow 并把相机
/// 固定到事件的 (positionX, positionY) 实现，事件结束后恢复 Follow；进入/离开拍数
/// 控制相机平滑移动到/离开锁定位置的时长（0 为瞬间到位）。
/// 当两个锁定之间的空档（上一个锁定完全结束到下一个锁定开始）不超过
/// cameraLockBridgeMaxGapBeats 时，上一个锁定结束后不恢复 Follow，而是直接平滑
/// 过渡到下一个锁定的「保持开始」，避免中途闪回跟随目标。
///
/// 镜头旋转（CameraRotate）是独立事件，只旋转、不影响位置：相机从当前朝向平滑
/// 旋转到绝对目标角度，耗时 rotationBeats（拍），方向由 counterClockwise 决定。
///
/// 镜头缩放（CameraZoom）同样是独立事件：在 durationBeats 拍内把当前 CinemachineCamera
/// 的正交尺寸（Lens.OrthographicSize）从当前值平滑过渡到目标 orthographicSize，
/// 过渡结束后保持目标尺寸；多个事件按拍序串联，SongTime 回跳时自动回到正确尺寸。
///
/// SongTime 回跳（死亡回溯）时，震动幅度会随 SongTime 自动收敛到当前正确状态。
/// </summary>
[DisallowMultipleComponent]
public sealed class StageVfxDriver : MonoBehaviour
{
    [Header("Time Source")]
    [Tooltip("用于取 SongTime 与 beat→秒 换算的 ChartPlayer；留空自动查找场景首个。")]
    [SerializeField] private ChartPlayer chartPlayer;
    [Tooltip("用于取 SongTime 的 Player；留空自动从 chartPlayer 解析。")]
    [SerializeField] private Player player;

    [Header("Shake Output")]
    [Tooltip("CinemachineBrain；留空自动查找。")]
    [SerializeField] private CinemachineBrain brain;
    [Tooltip("屏幕震动噪声组件；留空自动从当前激活的 CinemachineCamera 上查找。")]
    [SerializeField] private CinemachineBasicMultiChannelPerlin perlin;

    [Header("Camera Lock Output")]
    [Tooltip("用于镜头锁定的 CinemachineCamera；留空自动从当前激活的 CinemachineCamera 上查找。" +
             "镜头锁定会在事件持续期间暂时解除其 Follow 并把相机固定到事件坐标，结束后恢复 Follow。")]
    [SerializeField] private CinemachineCamera cameraLockCamera;
    [Tooltip("两个镜头锁定之间的空档（上一个锁定完全结束到下一个锁定开始）不超过该拍数时，" +
             "上一个锁定结束后不恢复跟随，而是直接平滑过渡到下一个锁定的保持开始；0 表示禁用该过渡。")]
    [Min(0f)]
    [SerializeField] private float cameraLockBridgeMaxGapBeats = 1f;
    /// <summary>供 Chart Timeline「镜头取景」预览读取同一阈值，保证预览与运行时一致。</summary>
    public float CameraLockBridgeMaxGapBeats => cameraLockBridgeMaxGapBeats;

    private Player resolvedPlayer;
    private bool warnedMissingNoise;
    private bool cameraLocking;
    private Transform cameraLockOriginalFollow;
    private StageVfxEvent cameraLockCurrent;
    private Vector3 cameraLockEnterStartPosition;
    private StageVfxEvent cameraLockPrevious;
    private double cameraLockPreviousEnd;
    private double cameraLockPreviousLeaveEnd;
    private Vector3 cameraLockPreviousPosition;
    private bool cameraLockBridging;
    private StageVfxEvent cameraLockBridgeFrom;
    private StageVfxEvent cameraLockBridgeTo;
    private double cameraLockBridgeStart;
    private double cameraLockBridgeEnd;
    private Vector3 cameraLockBridgeFromPosition;
    private Camera cameraLockOutputCamera;
    private bool cameraRotationRestAngleCaptured;
    private float cameraRotationRestAngle;
    private bool cameraZoomRestSizeCaptured;
    private float cameraZoomRestSize;

    private void Awake()
    {
        if (chartPlayer == null)
            chartPlayer = ChartPlayer.FindScenePlayer();

        resolvedPlayer = player != null
            ? player
            : (chartPlayer != null ? chartPlayer.ResolvePlayer() : null);
    }

    private void Update()
    {
        double songTime = resolvedPlayer != null
            ? resolvedPlayer.SongTime
            : 0d;
        ApplyShake(songTime);
        ApplyCameraLock(songTime);
        ApplyCameraRotation(songTime);
        ApplyCameraZoom(songTime);
    }

    private void ApplyShake(double songTime)
    {
        ResolveNoise();
        if (perlin == null)
            return;

        float amplitude = 0f;
        float frequency = 0f;

        IReadOnlyList<StageVfxEvent> events =
            chartPlayer != null ? chartPlayer.VfxEvents : null;
        if (events != null && chartPlayer.BpmTimeline != null)
        {
            foreach (StageVfxEvent e in events)
            {
                if (e == null ||
                    e.kind != StageVfxEventKind.ScreenShake ||
                    e.durationBeats <= 0f)
                {
                    continue;
                }

                double start = chartPlayer.BpmTimeline.BeatToSeconds(e.beat);
                if (songTime < start)
                    continue;

                double end = chartPlayer.BpmTimeline.BeatToSeconds(
                    e.beat + e.durationBeats);
                if (songTime >= end)
                    continue;

                // 窗口内线性衰减到 0，形成「触一下、震一下、渐停」的观感。
                double span = end - start;
                float progress = span <= 0d
                    ? 0f
                    : (float)((songTime - start) / span);
                float gain = e.strength * (1f - progress);
                if (gain > amplitude)
                    amplitude = gain;
                if (e.frequency > frequency)
                    frequency = e.frequency;
            }
        }

        perlin.AmplitudeGain = amplitude;
        perlin.FrequencyGain = Mathf.Max(0.01f, frequency);
    }

    /// <summary>
    /// 镜头锁定：事件窗口内把当前 CinemachineCamera 的 Follow 暂时置空，
    /// 并按进入/离开时间平滑过渡到/离开锁定位置（保持原 Z）。窗口结束后恢复 Follow。
    /// 进入时间控制从当前相机位置平滑移动到 (positionX, positionY) 的耗时，
    /// 离开时间控制锁定结束后平滑回到跟随目标的耗时；两者为 0 表示瞬间到位。
    /// SongTime 回跳时每帧按当前时间重新判定，自动回到正确状态。
    /// </summary>
    private void ApplyCameraLock(double songTime)
    {
        CinemachineCamera cam = ResolveActiveCamera();
        Camera camera = ResolveOutputCamera();
        if (cam == null || camera == null)
            return;

        // 两个锁定之间的「直接过渡」优先于常规锁定判定：把空档与下一个锁定的进入
        // 合并成一段连续曲线，并在 SongTime 回跳到过渡开始之前时安全退出。
        if (cameraLockBridging)
        {
            if (songTime < cameraLockBridgeStart)
            {
                // 回跳到过渡开始之前：退出过渡，交给常规锁定判定恢复。
                cameraLockBridging = false;
                ClearCameraLockBridge();
            }
            else
            {
                cam.Follow = null;
                if (songTime < cameraLockBridgeEnd)
                {
                    cam.transform.position = ComputeCameraLockBridgePosition(
                        songTime, camera.transform.position);
                    return;
                }

                // 过渡结束：把当前锁定切换为下一个锁定，随后走常规「保持」分支。
                cameraLockBridging = false;
                cameraLockCurrent = cameraLockBridgeTo;
                cameraLockEnterStartPosition = new Vector3(
                    cameraLockBridgeTo.positionX,
                    cameraLockBridgeTo.positionY,
                    camera.transform.position.z);
                ClearCameraLockBridge();
            }
        }

        StageVfxEvent active = FindActiveCameraLock(songTime);
        if (active != null)
        {
            if (!cameraLocking)
            {
                cameraLocking = true;
                cameraLockOriginalFollow = cam.Follow;
                cameraLockEnterStartPosition = camera.transform.position;
                cameraLockCurrent = active;
                cameraLockPrevious = null;
                cameraLockPreviousLeaveEnd = 0d;
            }
            else if (active != cameraLockCurrent)
            {
                // 重叠事件接管：记住上一个锁定，用于「离开 → 进入」的平滑衔接。
                cameraLockPrevious = cameraLockCurrent;
                if (cameraLockPrevious != null)
                {
                    float previousEnter =
                        Mathf.Max(0f, cameraLockPrevious.enterBeats);
                    float previousDuration =
                        Mathf.Max(0f, cameraLockPrevious.durationBeats);
                    float previousLeave =
                        Mathf.Max(0f, cameraLockPrevious.leaveBeats);
                    cameraLockPreviousEnd =
                        chartPlayer.BpmTimeline.BeatToSeconds(
                            cameraLockPrevious.beat +
                            previousEnter + previousDuration);
                    cameraLockPreviousLeaveEnd =
                        chartPlayer.BpmTimeline.BeatToSeconds(
                            cameraLockPrevious.beat +
                            previousEnter + previousDuration + previousLeave);
                    cameraLockPreviousPosition = new Vector3(
                        cameraLockPrevious.positionX,
                        cameraLockPrevious.positionY,
                        camera.transform.position.z);
                }

                cameraLockEnterStartPosition = camera.transform.position;
                cameraLockCurrent = active;
            }

            if (cam.Follow != null)
                cam.Follow = null;

            cam.transform.position = ComputeCameraLockPosition(
                active, songTime, camera.transform.position);
        }
        else if (cameraLocking)
        {
            if (TryBeginCameraLockBridge(songTime, cam, camera))
                return;

            cam.Follow = cameraLockOriginalFollow;
            cameraLocking = false;
            cameraLockOriginalFollow = null;
            cameraLockCurrent = null;
            cameraLockPrevious = null;
            cameraLockPreviousLeaveEnd = 0d;
        }
    }

    private Vector3 ComputeCameraLockPosition(
        StageVfxEvent e,
        double songTime,
        Vector3 currentCameraPosition)
    {
        double start = chartPlayer.BpmTimeline.BeatToSeconds(e.beat);
        float enterBeats = Mathf.Max(0f, e.enterBeats);
        float leaveBeats = Mathf.Max(0f, e.leaveBeats);
        float durationBeats = Mathf.Max(0f, e.durationBeats);
        // durationBeats 只表示「实际锁定（保持）」时长：缓入在前、缓出在后，均不占 duration。
        double holdStart = chartPlayer.BpmTimeline.BeatToSeconds(
            e.beat + enterBeats);
        double end = chartPlayer.BpmTimeline.BeatToSeconds(
            e.beat + enterBeats + durationBeats);
        double leaveEnd = chartPlayer.BpmTimeline.BeatToSeconds(
            e.beat + enterBeats + durationBeats + leaveBeats);

        Vector3 lockPosition = new Vector3(
            e.positionX, e.positionY, currentCameraPosition.z);

        // 连续两个锁定交叠时，把上一个的离开与当前的进入交叉淡化，避免生硬卡顿。
        if (TryComputeCameraLockCrossfade(
                e, songTime, currentCameraPosition, out Vector3 crossfadeResult))
        {
            return crossfadeResult;
        }

        if (enterBeats > 0f && songTime < holdStart)
        {
            double span = holdStart - start;
            float t = span <= 0d
                ? 1f
                : Mathf.SmoothStep(
                    0f, 1f, Mathf.Clamp01((float)((songTime - start) / span)));
            return Vector3.Lerp(cameraLockEnterStartPosition, lockPosition, t);
        }

        if (songTime < end)
            return lockPosition;

        if (leaveBeats > 0f && songTime < leaveEnd)
        {
            double span = leaveEnd - end;
            float t = span <= 0d
                ? 1f
                : Mathf.SmoothStep(
                    0f, 1f, Mathf.Clamp01((float)((songTime - end) / span)));
            Vector3 leaveTarget = cameraLockOriginalFollow != null
                ? new Vector3(
                    cameraLockOriginalFollow.position.x,
                    cameraLockOriginalFollow.position.y,
                    currentCameraPosition.z)
                : lockPosition;
            return Vector3.Lerp(lockPosition, leaveTarget, t);
        }

        return lockPosition;
    }

    /// <summary>
    /// 计算两个锁定之间「直接过渡」的相机位置：从上一个锁定位置平滑移动到下一个
    /// 锁定位置，过渡区间为 [上一个锁定结束, 下一个锁定保持开始]。
    /// </summary>
    private Vector3 ComputeCameraLockBridgePosition(
        double songTime, Vector3 currentCameraPosition)
    {
        Vector3 toPosition = new Vector3(
            cameraLockBridgeTo.positionX,
            cameraLockBridgeTo.positionY,
            currentCameraPosition.z);
        double span = cameraLockBridgeEnd - cameraLockBridgeStart;
        float t = span <= 0d
            ? 1f
            : Mathf.SmoothStep(
                0f, 1f, Mathf.Clamp01((float)((songTime - cameraLockBridgeStart) / span)));
        return Vector3.Lerp(cameraLockBridgeFromPosition, toPosition, t);
    }

    /// <summary>
    /// 当前锁定结束时，若存在「空档不超过阈值」的下一个锁定，则开启直接过渡：
    /// 相机不恢复 Follow，而是从相机当前所在位置平滑移动到下一个锁定的保持开始。
    /// </summary>
    private bool TryBeginCameraLockBridge(
        double songTime, CinemachineCamera cam, Camera camera)
    {
        StageVfxEvent from = cameraLockCurrent;
        if (from == null || chartPlayer == null || chartPlayer.BpmTimeline == null)
            return false;

        float fromEnter = Mathf.Max(0f, from.enterBeats);
        float fromDuration = Mathf.Max(0f, from.durationBeats);
        float fromLeave = Mathf.Max(0f, from.leaveBeats);
        double fromLeaveEnd = chartPlayer.BpmTimeline.BeatToSeconds(
            from.beat + fromEnter + fromDuration + fromLeave);

        // 回跳到上一个锁定结束之前时不开启过渡，交给常规逻辑恢复 Follow。
        if (songTime < fromLeaveEnd)
            return false;

        StageVfxEvent to = FindNextCloseCameraLock(from);
        if (to == null)
            return false;

        float toEnter = Mathf.Max(0f, to.enterBeats);
        double toHoldStart = chartPlayer.BpmTimeline.BeatToSeconds(
            to.beat + toEnter);

        cameraLockBridgeFrom = from;
        cameraLockBridgeTo = to;
        cameraLockBridgeStart = fromLeaveEnd;
        cameraLockBridgeEnd = toHoldStart;
        // 以相机「当前」位置作为过渡起点：若上一个锁定带缓出，缓出已把相机移向跟随，
        // 直接用锁定坐标会跳回；用当前位置可保证过渡起点连续。
        cameraLockBridgeFromPosition = cam.transform.position;
        cameraLockBridging = true;

        // 清除上一个交叠遗留，避免过渡结束后出现虚假的交叉淡化。
        cameraLockPrevious = null;
        cameraLockPreviousLeaveEnd = 0d;

        cam.Follow = null;
        cam.transform.position = ComputeCameraLockBridgePosition(
            songTime, camera.transform.position);
        return true;
    }

    /// <summary>
    /// 在给定锁定完全结束后，查找「开始时间最早」且空档不超过阈值的下一个镜头锁定。
    /// 空档 = 下一个锁定开始拍 - 上一个锁定完全结束拍。
    /// </summary>
    private StageVfxEvent FindNextCloseCameraLock(StageVfxEvent from)
    {
        IReadOnlyList<StageVfxEvent> events =
            chartPlayer != null ? chartPlayer.VfxEvents : null;
        if (events == null || chartPlayer.BpmTimeline == null)
            return null;

        float fromEnter = Mathf.Max(0f, from.enterBeats);
        float fromDuration = Mathf.Max(0f, from.durationBeats);
        float fromLeave = Mathf.Max(0f, from.leaveBeats);
        float fromLeaveEndBeat = from.beat + fromEnter + fromDuration + fromLeave;
        float maxGap = Mathf.Max(0f, cameraLockBridgeMaxGapBeats);

        StageVfxEvent best = null;
        float bestStart = float.PositiveInfinity;
        foreach (StageVfxEvent e in events)
        {
            if (e == null ||
                e.kind != StageVfxEventKind.CameraLock ||
                e.durationBeats <= 0f ||
                e.beat <= fromLeaveEndBeat)
            {
                continue;
            }

            float gap = e.beat - fromLeaveEndBeat;
            if (gap > maxGap)
                continue;

            if (e.beat < bestStart)
            {
                bestStart = e.beat;
                best = e;
            }
        }

        return best;
    }

    private void ClearCameraLockBridge()
    {
        cameraLockBridgeFrom = null;
        cameraLockBridgeTo = null;
        cameraLockBridgeStart = 0d;
        cameraLockBridgeEnd = 0d;
        cameraLockBridgeFromPosition = Vector3.zero;
    }

    /// <summary>
    /// 连续两个镜头锁定（上一个在离开、当前在进入）交叠时，把上一锁定的离开曲线
    /// 与当前锁定的进入曲线按交叠区间交叉淡化，消除切换瞬间的速度跳变。
    /// </summary>
    private bool TryComputeCameraLockCrossfade(
        StageVfxEvent current,
        double songTime,
        Vector3 currentCameraPosition,
        out Vector3 result)
    {
        result = currentCameraPosition;
        if (cameraLockPrevious == null ||
            cameraLockPreviousLeaveEnd <= cameraLockPreviousEnd)
        {
            return false;
        }

        double currentStart =
            chartPlayer.BpmTimeline.BeatToSeconds(current.beat);
        float currentEnterBeats = Mathf.Max(0f, current.enterBeats);
        double currentEnterEnd = chartPlayer.BpmTimeline.BeatToSeconds(
            current.beat + currentEnterBeats);

        double previousLeaveStart = cameraLockPreviousEnd;
        double previousLeaveEnd = cameraLockPreviousLeaveEnd;

        bool currentEntering =
            currentEnterBeats > 0f &&
            songTime >= currentStart &&
            songTime < currentEnterEnd;
        bool previousLeaving =
            songTime >= previousLeaveStart &&
            songTime < previousLeaveEnd;
        if (!currentEntering || !previousLeaving)
            return false;

        double overlapStart = System.Math.Max(previousLeaveStart, currentStart);
        double overlapEnd = System.Math.Min(previousLeaveEnd, currentEnterEnd);
        if (overlapEnd <= overlapStart)
            return false;

        Vector3 followPosition = cameraLockOriginalFollow != null
            ? new Vector3(
                cameraLockOriginalFollow.position.x,
                cameraLockOriginalFollow.position.y,
                currentCameraPosition.z)
            : new Vector3(
                cameraLockPreviousPosition.x,
                cameraLockPreviousPosition.y,
                currentCameraPosition.z);

        Vector3 lockPosition = new Vector3(
            current.positionX,
            current.positionY,
            currentCameraPosition.z);

        double previousSpan = previousLeaveEnd - previousLeaveStart;
        float tPrevious = previousSpan <= 0d
            ? 1f
            : Mathf.SmoothStep(
                0f, 1f, Mathf.Clamp01((float)((songTime - previousLeaveStart) / previousSpan)));
        Vector3 previousLeavePosition = Vector3.Lerp(
            cameraLockPreviousPosition, followPosition, tPrevious);

        double currentSpan = currentEnterEnd - currentStart;
        float tCurrent = currentSpan <= 0d
            ? 1f
            : Mathf.SmoothStep(
                0f, 1f, Mathf.Clamp01((float)((songTime - currentStart) / currentSpan)));
        Vector3 currentEnterPosition = Vector3.Lerp(
            followPosition, lockPosition, tCurrent);

        float weight = Mathf.Clamp01(
            (float)((songTime - overlapStart) / (overlapEnd - overlapStart)));
        result = Vector3.Lerp(
            previousLeavePosition, currentEnterPosition, weight);
        return true;
    }

    private StageVfxEvent FindActiveCameraLock(double songTime)
    {
        IReadOnlyList<StageVfxEvent> events =
            chartPlayer != null ? chartPlayer.VfxEvents : null;
        if (events == null || chartPlayer.BpmTimeline == null)
            return null;

        // 多个锁定重叠时，取「最后开始」的那个。
        StageVfxEvent best = null;
        double bestStart = double.NegativeInfinity;
        foreach (StageVfxEvent e in events)
        {
            if (e == null ||
                e.kind != StageVfxEventKind.CameraLock ||
                e.durationBeats <= 0f)
            {
                continue;
            }

            double start = chartPlayer.BpmTimeline.BeatToSeconds(e.beat);
            if (songTime < start)
                continue;

            float enterBeats = Mathf.Max(0f, e.enterBeats);
            float durationBeats = Mathf.Max(0f, e.durationBeats);
            float leaveBeats = Mathf.Max(0f, e.leaveBeats);
            double leaveEnd = chartPlayer.BpmTimeline.BeatToSeconds(
                e.beat + enterBeats + durationBeats + leaveBeats);
            if (songTime >= leaveEnd)
                continue;

            if (start > bestStart)
            {
                bestStart = start;
                best = e;
            }
        }

        return best;
    }

    /// <summary>
    /// 镜头旋转：独立事件（只旋转、不影响位置），相机仍跟随 Player。
    /// 按触发时间顺序把每个旋转事件解释为「从当前朝向旋转到绝对目标角度」，
    /// 耗时 rotationBeats（拍）；0 表示瞬间到位。SongTime 回跳时每帧重算，自动回到正确状态。
    /// </summary>
    private void ApplyCameraRotation(double songTime)
    {
        CinemachineCamera cam = ResolveActiveCamera();
        if (cam == null)
            return;

        if (!cameraRotationRestAngleCaptured)
        {
            cameraRotationRestAngle = cam.transform.eulerAngles.z;
            cameraRotationRestAngleCaptured = true;
        }

        float angle = ComputeCameraRotationAngle(songTime, cameraRotationRestAngle);
        cam.transform.rotation = Quaternion.Euler(0f, 0f, angle);
    }

    private float ComputeCameraRotationAngle(double songTime, float restAngle)
    {
        IReadOnlyList<StageVfxEvent> events =
            chartPlayer != null ? chartPlayer.VfxEvents : null;
        if (events == null || chartPlayer.BpmTimeline == null)
            return restAngle;

        // 收集旋转事件并按触发拍点排序（BPM 恒正，按 beat 排序等价于按时间排序）。
        var rotates = new List<StageVfxEvent>();
        foreach (StageVfxEvent e in events)
        {
            if (e != null && e.kind == StageVfxEventKind.CameraRotate)
                rotates.Add(e);
        }
        rotates.Sort((a, b) => a.beat.CompareTo(b.beat));

        float angle = restAngle;
        foreach (StageVfxEvent e in rotates)
        {
            double start = chartPlayer.BpmTimeline.BeatToSeconds(e.beat);
            if (songTime < start)
                break;

            float rotationBeats = Mathf.Max(0f, e.rotationBeats);
            float target = ResolveRotationTarget(
                angle, e.rotationAngle, e.counterClockwise);
            double end = chartPlayer.BpmTimeline.BeatToSeconds(
                e.beat + rotationBeats);

            if (songTime <= end)
            {
                double span = end - start;
                float t = span <= 0d
                    ? 1f
                    : Mathf.SmoothStep(
                        0f, 1f, Mathf.Clamp01((float)((songTime - start) / span)));
                return Mathf.Lerp(angle, target, t);
            }

            angle = target;
        }

        return angle;
    }

    /// <summary>
    /// 计算从当前角度旋转到绝对目标角度的「连续终点角度」：
    /// 结果与 target 相差 360 的整数倍，且旋转方向由 ccw 决定
    /// （true=逆时针→角度增大；false=顺时针→角度减小）。
    /// </summary>
    private static float ResolveRotationTarget(
        float current, float target, bool counterClockwise)
    {
        float shortest = Mathf.DeltaAngle(current, target); // [-180, 180)
        float delta;
        if (counterClockwise)
            delta = shortest < 0f ? shortest + 360f : shortest;
        else
            delta = shortest > 0f ? shortest - 360f : shortest;
        return current + delta;
    }

    /// <summary>
    /// 镜头缩放：在 durationBeats 拍内把当前 CinemachineCamera 的正交尺寸从当前值
    /// 平滑过渡到事件目标 orthographicSize，过渡结束后保持目标尺寸。
    /// 多个事件按拍序串联（后一个以上一个的结果为起点）；SongTime 回跳时每帧重算，
    /// 自动回到当前时间点应有的尺寸。
    /// </summary>
    private void ApplyCameraZoom(double songTime)
    {
        CinemachineCamera cam = ResolveActiveCamera();
        if (cam == null)
            return;

        if (!cameraZoomRestSizeCaptured)
        {
            cameraZoomRestSize = cam.Lens.OrthographicSize;
            cameraZoomRestSizeCaptured = true;
        }

        float size = ComputeCameraZoomSize(songTime, cameraZoomRestSize);

        LensSettings lens = cam.Lens;
        if (Mathf.Approximately(lens.OrthographicSize, size))
            return;

        lens.OrthographicSize = size;
        cam.Lens = lens;
    }

    private float ComputeCameraZoomSize(double songTime, float restSize)
    {
        IReadOnlyList<StageVfxEvent> events =
            chartPlayer != null ? chartPlayer.VfxEvents : null;
        if (events == null || chartPlayer.BpmTimeline == null)
            return restSize;

        var zooms = new List<StageVfxEvent>();
        foreach (StageVfxEvent e in events)
        {
            if (e != null && e.kind == StageVfxEventKind.CameraZoom)
                zooms.Add(e);
        }
        zooms.Sort((a, b) => a.beat.CompareTo(b.beat));

        BpmTimeline timeline = chartPlayer.BpmTimeline;
        float size = restSize;
        foreach (StageVfxEvent e in zooms)
        {
            double start = timeline.BeatToSeconds(e.beat);
            if (songTime < start)
                break;

            float target = Mathf.Max(0.01f, e.orthographicSize);
            double end = timeline.BeatToSeconds(e.beat + Mathf.Max(0f, e.durationBeats));

            if (songTime <= end)
            {
                double span = end - start;
                float t = span <= 0d
                    ? 1f
                    : Mathf.SmoothStep(
                        0f, 1f, Mathf.Clamp01((float)((songTime - start) / span)));
                return Mathf.Lerp(size, target, t);
            }

            size = target;
        }

        return size;
    }

    private Camera ResolveOutputCamera()
    {
        if (cameraLockOutputCamera != null)
            return cameraLockOutputCamera;

        if (brain == null)
            brain = Object.FindFirstObjectByType<CinemachineBrain>();

        if (brain != null)
            cameraLockOutputCamera = brain.GetComponent<Camera>();

        if (cameraLockOutputCamera == null)
            cameraLockOutputCamera = Camera.main;

        return cameraLockOutputCamera;
    }

    private CinemachineCamera ResolveActiveCamera()
    {
        if (cameraLockCamera != null)
            return cameraLockCamera;

        if (brain == null)
            brain = Object.FindFirstObjectByType<CinemachineBrain>();

        if (brain != null)
        {
            ICinemachineCamera active = brain.ActiveVirtualCamera;
            if (active is CinemachineCamera activeCamera)
                return activeCamera;
        }

        return Object.FindFirstObjectByType<CinemachineCamera>();
    }

    private void ResolveNoise()
    {
        if (perlin != null)
            return;

        if (brain == null)
            brain = Object.FindFirstObjectByType<CinemachineBrain>();

        if (brain != null)
        {
            ICinemachineCamera active = brain.ActiveVirtualCamera;
            if (active is Component activeCamera)
                perlin = activeCamera.GetComponent<CinemachineBasicMultiChannelPerlin>();
        }

        if (perlin == null)
            perlin = Object.FindFirstObjectByType<CinemachineBasicMultiChannelPerlin>();

        if (perlin == null && !warnedMissingNoise)
        {
            warnedMissingNoise = true;
            Debug.LogWarning(
                "StageVfxDriver 找不到 CinemachineBasicMultiChannelPerlin：" +
                "请在场景的 CinemachineCamera 物体上添加该组件，并为其 NoiseProfile " +
                "赋值一个 NoiseSettings（例如 6D Shake 预设）。",
                this);
        }
    }
}
