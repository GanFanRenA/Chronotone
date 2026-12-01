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
/// 固定到事件的 (positionX, positionY) 实现，事件结束后恢复 Follow。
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

    private Player resolvedPlayer;
    private bool warnedMissingNoise;
    private bool cameraLocking;
    private Transform cameraLockOriginalFollow;

    private void Awake()
    {
        if (chartPlayer == null)
            chartPlayer = Object.FindFirstObjectByType<ChartPlayer>();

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
    /// 并把相机固定在事件的 (positionX, positionY)（保持原 Z）。窗口结束后恢复 Follow。
    /// SongTime 回跳时每帧按当前时间重新判定，自动回到正确状态。
    /// </summary>
    private void ApplyCameraLock(double songTime)
    {
        CinemachineCamera cam = ResolveActiveCamera();
        if (cam == null)
            return;

        StageVfxEvent active = FindActiveCameraLock(songTime);
        if (active != null)
        {
            if (!cameraLocking)
            {
                cameraLocking = true;
                cameraLockOriginalFollow = cam.Follow;
            }

            if (cam.Follow != null)
                cam.Follow = null;

            Vector3 position = cam.transform.position;
            position.x = active.positionX;
            position.y = active.positionY;
            cam.transform.position = position;
        }
        else if (cameraLocking)
        {
            cam.Follow = cameraLockOriginalFollow;
            cameraLocking = false;
            cameraLockOriginalFollow = null;
        }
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

            double end = chartPlayer.BpmTimeline.BeatToSeconds(
                e.beat + e.durationBeats);
            if (songTime >= end)
                continue;

            if (start > bestStart)
            {
                bestStart = start;
                best = e;
            }
        }

        return best;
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
