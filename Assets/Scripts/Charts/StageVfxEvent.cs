using UnityEngine;
using UnityEngine.Serialization;

/// <summary>视效事件大类，用于 Chart Timeline 上色与图例。</summary>
public enum StageVfxEventKind
{
    ScreenShake = 0,
    CameraLock = 1,
    CameraRotate = 2,
    CameraZoom = 3
}

/// <summary>
/// 视效事件：直接写在 ChartPlayer 上、在 Chart Timeline 里编辑的演出事件。
/// 目前有屏幕震动（ScreenShake）、镜头锁定（CameraLock）、镜头旋转（CameraRotate）
/// 与镜头缩放（CameraZoom）四种，共用同一视效栏。
/// beat 是触发拍点，运行时用 ChartPlayer.BpmTimeline 转成秒。
/// </summary>
[System.Serializable]
public sealed class StageVfxEvent
{
    [Tooltip("触发拍点（相对谱面，运行时用 ChartPlayer.BpmTimeline 转秒）。")]
    public float beat;

    [Tooltip("视效类型。")]
    public StageVfxEventKind kind = StageVfxEventKind.ScreenShake;

    [Tooltip("事件持续时长（拍）：屏幕震动持续时长；镜头锁定的「保持」时长（不含缓入/缓出）；镜头缩放的过渡时长。")]
    [FormerlySerializedAs("duration")]
    [Min(0f)]
    public float durationBeats = 1f;

    [Tooltip("震动强度（映射为 Cinemachine 噪声的 AmplitudeGain）。")]
    [FormerlySerializedAs("amplitude")]
    [Min(0f)]
    public float strength = 0.25f;

    [Tooltip("震动频率（映射为 Cinemachine 噪声的 FrequencyGain）。")]
    [Min(0f)]
    public float frequency = 1f;

    [Tooltip("镜头锁定 X 坐标（世界坐标，仅 CameraLock 使用）。")]
    public float positionX;

    [Tooltip("镜头锁定 Y 坐标（世界坐标，仅 CameraLock 使用）。")]
    public float positionY;

    [Tooltip("镜头锁定进入时长（拍，仅 CameraLock 使用）：相机平滑移动到锁定位置的拍数；0 表示瞬间到位。")]
    [FormerlySerializedAs("enterSeconds")]
    [Min(0f)]
    public float enterBeats;

    [Tooltip("镜头锁定离开时长（拍，仅 CameraLock 使用）：锁定结束后相机平滑回到跟随的拍数；0 表示瞬间回到跟随。")]
    [FormerlySerializedAs("leaveSeconds")]
    [Min(0f)]
    public float leaveBeats;

    [Tooltip("镜头旋转目标角度（度，绝对角度，仅 CameraRotate 使用）。")]
    public float rotationAngle;

    [Tooltip("镜头旋转方向（仅 CameraRotate 使用）：true 为逆时针，false 为顺时针。")]
    public bool counterClockwise;

    [Tooltip("镜头旋转时长（拍，仅 CameraRotate 使用）：旋转到目标角度的拍数；0 表示瞬间到位。")]
    [FormerlySerializedAs("rotationDuration")]
    [Min(0f)]
    public float rotationBeats;

    [Tooltip("镜头缩放目标尺寸（正交相机 orthographicSize，仅 CameraZoom 使用）：" +
             "在 durationBeats 拍的过渡后停在目标尺寸；数值越大视野越大。")]
    [Min(0.01f)]
    public float orthographicSize = 5f;
}
