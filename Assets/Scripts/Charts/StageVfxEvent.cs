using UnityEngine;
using UnityEngine.Serialization;

/// <summary>视效事件大类，用于 Chart Timeline 上色与图例。</summary>
public enum StageVfxEventKind
{
    ScreenShake = 0,
    CameraLock = 1
}

/// <summary>
/// 视效事件：直接写在 ChartPlayer 上、在 Chart Timeline 里编辑的演出事件。
/// 目前有屏幕震动（ScreenShake）与镜头锁定（CameraLock）两种，共用同一视效栏。
/// beat 是触发拍点，运行时用 ChartPlayer.BpmTimeline 转成秒。
/// </summary>
[System.Serializable]
public sealed class StageVfxEvent
{
    [Tooltip("触发拍点（相对谱面，运行时用 ChartPlayer.BpmTimeline 转秒）。")]
    public float beat;

    [Tooltip("视效类型。")]
    public StageVfxEventKind kind = StageVfxEventKind.ScreenShake;

    [Tooltip("屏幕震动持续时间（拍）。")]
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

    [Tooltip("镜头锁定进入时间（秒，仅 CameraLock 使用）：相机平滑移动到锁定位置的耗时；0 表示瞬间到位。")]
    [Min(0f)]
    public float enterSeconds;

    [Tooltip("镜头锁定离开时间（秒，仅 CameraLock 使用）：锁定结束后相机平滑回到跟随的耗时；0 表示瞬间回到跟随。")]
    [Min(0f)]
    public float leaveSeconds;

    // 由节奏段模板展开生成时打标，用于识别/同步/重生成。
    [HideInInspector] public string segmentTemplateId;
    [HideInInspector] public string segmentInstanceId;
    [HideInInspector] public int segmentTemplateVfxIndex = -1;
}
