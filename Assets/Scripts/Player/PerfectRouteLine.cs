using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 运行时在节点之间显示完美轨道曲线（长按等需要看清移动轨道时使用）。
/// 挂到一个空物体上即可；会自动解析场景里的 ChartPlayer 并沿烘焙轨道生成 LineRenderer。
/// 编辑器模式下的轨道线由 Chart Timeline 的“轨道线”开关负责，本组件只在 Play 时显示。
/// </summary>
[RequireComponent(typeof(LineRenderer))]
[DisallowMultipleComponent]
public sealed class PerfectRouteLine : MonoBehaviour
{
    [SerializeField] private ChartPlayer chartPlayer;
    [SerializeField] private Color color = new Color(0.55f, 0.85f, 1f, 0.5f);
    [SerializeField, Min(0.01f)] private float width = 0.08f;
    [SerializeField, Min(2)] private int maxPoints = 1024;

    private LineRenderer line;

    private void Awake()
    {
        line = GetComponent<LineRenderer>();
        if (line == null)
        {
            Debug.LogError("PerfectRouteLine 缺少 LineRenderer", this);
            enabled = false;
            return;
        }

        if (chartPlayer == null)
            chartPlayer = ChartPlayer.FindScenePlayer();

        if (chartPlayer == null)
        {
            Debug.LogError(
                "PerfectRouteLine 找不到 ChartPlayer，请手动赋值或在场景中放置 ChartPlayer。",
                this);
            enabled = false;
        }
    }

    private void Start()
    {
        if (enabled)
            BuildLine();
    }

    private void BuildLine()
    {
        if (line == null || chartPlayer == null)
            return;

        PerfectRoute route = chartPlayer.CreateBakedRoute();
        if (route == null || route.Count == 0)
        {
            line.positionCount = 0;
            return;
        }

        int count = route.Count;
        int stride = Mathf.Max(1, count / Mathf.Max(2, maxPoints));
        var positions = new List<Vector3>(Mathf.Min(count, maxPoints) + 2);
        float z = transform.position.z;

        for (int i = 0; i < count; i += stride)
        {
            PerfectRouteSample sample = route.Samples[i];
            positions.Add(new Vector3(
                sample.Position.x,
                sample.Position.y,
                z));
        }

        PerfectRouteSample last = route.Samples[count - 1];
        Vector3 lastPoint = new Vector3(
            last.Position.x,
            last.Position.y,
            z);
        if (positions.Count == 0 || positions[positions.Count - 1] != lastPoint)
            positions.Add(lastPoint);

        line.useWorldSpace = true;
        line.loop = false;
        line.numCapVertices = 4;
        line.numCornerVertices = 4;
        line.widthMultiplier = width;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = positions.Count;
        line.SetPositions(positions.ToArray());
    }
}
