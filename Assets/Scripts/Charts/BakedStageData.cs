using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一次烘焙的产物：节点缓存 + 完美路径采样。
/// 单独存成资产，ChartPlayer 里只保存一个引用。
/// 如果把上万条采样直接序列化在场景/预制体实例上，Unity 会写成逐元素覆盖，
/// 场景文件会膨胀到十几 MB，打开要几十秒；采样量越大越明显。
///
/// 另外记录烘焙时的「签名」（节点 / BPM / 物理参数），用于 Chart Timeline 判断
/// 当前谱面是否已经改过、需要重新烘焙。旧资产没有签名字段，会退化为「无法校验」。
/// </summary>
[CreateAssetMenu(
    menuName = "Rhythm/Baked Stage Data",
    fileName = "BakedStageData")]
public sealed class BakedStageData : ScriptableObject
{
    /// <summary>当前签名格式版本；0 表示旧版产物（没有签名）。</summary>
    public const int CurrentSignatureVersion = 1;

    [SerializeField] private NodeData[] nodes = Array.Empty<NodeData>();
    [SerializeField] private PerfectRouteSample[] samples =
        Array.Empty<PerfectRouteSample>();
    [SerializeField] private bool blocked;
    [SerializeField] private bool complete;

    [SerializeField, HideInInspector] private int signatureVersion;
    [SerializeField, HideInInspector] private string nodeDigest = string.Empty;
    [SerializeField, HideInInspector] private string bpmDigest = string.Empty;
    [SerializeField, HideInInspector] private string physicsDigest = string.Empty;

    public IReadOnlyList<NodeData> Nodes => nodes ?? Array.Empty<NodeData>();

    internal PerfectRouteSample[] SamplesArray =>
        samples ?? Array.Empty<PerfectRouteSample>();

    public int NodeCount => nodes != null ? nodes.Length : 0;
    public int SampleCount => samples != null ? samples.Length : 0;
    public bool Blocked => blocked;
    public bool Complete => complete;

    /// <summary>可直接用于运行的轨道：有采样、模拟完整、没被阻挡。</summary>
    public bool HasRoute =>
        samples != null && samples.Length > 0 && complete && !blocked;

    /// <summary>是否带有烘焙签名（旧版产物为 false，只提示、不校验）。</summary>
    public bool HasSignature =>
        signatureVersion >= CurrentSignatureVersion &&
        !string.IsNullOrEmpty(nodeDigest);

    public string NodeDigest => nodeDigest ?? string.Empty;
    public string BpmDigest => bpmDigest ?? string.Empty;
    public string PhysicsDigest => physicsDigest ?? string.Empty;

    public void SetData(
        NodeData[] bakedNodes,
        PerfectRouteSample[] routeSamples,
        bool routeBlocked,
        bool routeComplete)
    {
        SetData(
            bakedNodes,
            routeSamples,
            routeBlocked,
            routeComplete,
            string.Empty,
            string.Empty,
            string.Empty);
    }

    /// <summary>
    /// 写入烘焙产物与签名。签名为空时按「旧版产物」处理（不参与过期校验）。
    /// </summary>
    public void SetData(
        NodeData[] bakedNodes,
        PerfectRouteSample[] routeSamples,
        bool routeBlocked,
        bool routeComplete,
        string nodeSignature,
        string bpmSignature,
        string physicsSignature)
    {
        nodes = bakedNodes ?? Array.Empty<NodeData>();
        samples = routeSamples ?? Array.Empty<PerfectRouteSample>();
        blocked = routeBlocked;
        complete = routeComplete;

        bool hasSignature = !string.IsNullOrEmpty(nodeSignature);
        nodeDigest = hasSignature ? nodeSignature : string.Empty;
        bpmDigest = hasSignature ? bpmSignature ?? string.Empty : string.Empty;
        physicsDigest = hasSignature
            ? physicsSignature ?? string.Empty
            : string.Empty;
        signatureVersion = hasSignature ? CurrentSignatureVersion : 0;
    }
}
