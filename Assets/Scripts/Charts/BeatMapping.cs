using System;
using System.Collections.Generic;

/// <summary>
/// 一个可被整体平移的「拍点组」。Beat 是主拍点，Offset 把该组所有拍点平移 delta 拍。
/// </summary>
public readonly struct BeatAnchor
{
    public BeatAnchor(float beat, Action<float> offset)
    {
        Beat = beat;
        Offset = offset;
    }

    public float Beat { get; }
    public Action<float> Offset { get; }
}

/// <summary>
/// 有「按 beat 定位」元素、可被整体平移的组件。新事件类型实现该接口即可被纳入。
/// </summary>
public interface IBeatMappable
{
    void CollectBeatAnchors(List<BeatAnchor> anchors);
}
