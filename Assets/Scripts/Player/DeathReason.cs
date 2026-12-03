/// <summary>导致角色死亡的触发方式，供 HUD / 指示器展示死亡原因。</summary>
public enum DeathReason
{
    /// <summary>节点在判定窗内未被输入（漏拍）。</summary>
    Miss,

    /// <summary>连续空按（没有可判定节点时按了三次）。</summary>
    ClickTooFast,

    /// <summary>连续 Bad 三次。</summary>
    ContinuousBad,

    /// <summary>脱轨后持续受阻 / 坠落出界。</summary>
    OutOfTrack
}
