using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 运行时把每个长按节点（长按头 → 它连接的下一个节点）之间的完美轨道画成半透明曲线。
/// 由 ChartPlayer 在 Start 时创建，不需要在场景里手动摆放物体。
/// 颜色跟随长按节点的动作配色，整首歌的所有长按段常显。
/// </summary>
public static class HoldRouteVisuals
{
    private const float LineWidth = 0.1f;
    private const float LineAlpha = 0.5f;
    private const int MaxPointsPerSegment = 512;
    private const int FallbackSortingOrder = 1;

    /// <summary>
    /// 为谱面里所有长按段创建运行时轨迹线。
    /// 返回承载这些线的根物体；没有可显示的长按段时返回 null。
    /// </summary>
    public static GameObject Create(ChartPlayer chartPlayer, PerfectRoute route)
    {
        if (chartPlayer == null || route == null || route.Count == 0)
            return null;

        IReadOnlyList<NodeData> nodes = chartPlayer.Nodes;
        BpmTimeline timeline = chartPlayer.BpmTimeline;
        if (nodes == null || nodes.Count < 2 || timeline == null)
            return null;

        ResolveLineStyle(
            chartPlayer,
            out Material material,
            out int sortingLayerId,
            out int sortingOrder);
        if (material == null)
        {
            Debug.LogWarning(
                "HoldRouteVisuals 找不到可用的线条材质，长按轨迹将不会显示。",
                chartPlayer);
            return null;
        }

        var root = new GameObject("Hold Route Lines");
        root.transform.SetParent(chartPlayer.transform, false);
        root.transform.localPosition = Vector3.zero;
        root.AddComponent<MaterialOwner>().material = material;

        NodeAppearanceSet appearanceSet = chartPlayer.ResolveNodeAppearanceSet();
        for (int i = 0; i + 1 < nodes.Count; i++)
        {
            NodeData hold = nodes[i];
            NodeData tail = nodes[i + 1];
            if (hold == null || tail == null || !hold.IsHold)
                continue;

            double fromTime = timeline.BeatToSeconds(hold.beat);
            double toTime = timeline.BeatToSeconds(tail.beat);
            if (toTime <= fromTime)
                continue;

            List<Vector3> points = CollectPoints(
                route,
                fromTime,
                toTime,
                root.transform.position.z);
            if (points.Count < 2)
                continue;

            Color color = appearanceSet != null &&
                          appearanceSet.TryGetTimelineColor(
                              hold.action,
                              out Color actionColor)
                ? actionColor
                : Color.white;
            color.a = LineAlpha;

            CreateLine(
                root.transform,
                points,
                color,
                material,
                sortingLayerId,
                sortingOrder);
        }

        if (root.transform.childCount == 0)
        {
            Object.Destroy(root);
            return null;
        }

        return root;
    }

    private static List<Vector3> CollectPoints(
        PerfectRoute route,
        double fromTime,
        double toTime,
        float z)
    {
        var points = new List<Vector3>();
        if (route.TrySampleAt(fromTime, out PerfectRouteSample first))
            points.Add(ToPoint(first, z));

        var middle = new List<PerfectRouteSample>();
        foreach (PerfectRouteSample sample in route.Samples)
        {
            if (sample.Time <= fromTime || sample.Time >= toTime)
                continue;

            middle.Add(sample);
        }

        int stride = Mathf.Max(
            1,
            Mathf.CeilToInt(middle.Count / (float)MaxPointsPerSegment));
        for (int i = 0; i < middle.Count; i += stride)
            points.Add(ToPoint(middle[i], z));

        if (route.TrySampleAt(toTime, out PerfectRouteSample last))
            points.Add(ToPoint(last, z));

        return points;
    }

    private static Vector3 ToPoint(PerfectRouteSample sample, float z) =>
        new Vector3(sample.Position.x, sample.Position.y, z);

    private static void CreateLine(
        Transform parent,
        List<Vector3> points,
        Color color,
        Material material,
        int sortingLayerId,
        int sortingOrder)
    {
        var lineObject = new GameObject("Hold Route");
        lineObject.transform.SetParent(parent, false);

        var line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = false;
        line.widthMultiplier = LineWidth;
        line.numCapVertices = 4;
        line.numCornerVertices = 4;
        line.alignment = LineAlignment.View;
        line.textureMode = LineTextureMode.Stretch;
        line.startColor = color;
        line.endColor = color;
        line.sharedMaterial = material;
        line.sortingLayerID = sortingLayerId;
        line.sortingOrder = sortingOrder;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.positionCount = points.Count;
        line.SetPositions(points.ToArray());
    }

    /// <summary>
    /// 线路材质与排序优先沿用玩家本体的 SpriteRenderer：材质和当前渲染管线兼容，
    /// 排序比玩家低 1，保证曲线在角色身后、平台前面。找不到玩家时退回节点样式。
    /// </summary>
    private static void ResolveLineStyle(
        ChartPlayer chartPlayer,
        out Material material,
        out int sortingLayerId,
        out int sortingOrder)
    {
        material = null;
        sortingLayerId = 0;
        sortingOrder = FallbackSortingOrder;

        Player player = chartPlayer.ResolvePlayer();
        if (player != null)
        {
            Transform visualRoot = player.transform.Find("VisualRoot");
            SpriteRenderer playerRenderer = visualRoot != null
                ? visualRoot.GetComponent<SpriteRenderer>()
                : player.GetComponent<SpriteRenderer>();
            if (playerRenderer != null)
            {
                material = CloneLineMaterial(playerRenderer.sharedMaterial);
                sortingLayerId = playerRenderer.sortingLayerID;
                sortingOrder = Mathf.Max(0, playerRenderer.sortingOrder - 1);
                if (material != null)
                    return;
            }
        }

        Transform root = chartPlayer.scanRoot != null
            ? chartPlayer.scanRoot
            : chartPlayer.transform;
        foreach (NodeMarker marker in
                 root.GetComponentsInChildren<NodeMarker>(true))
        {
            if (marker == null)
                continue;

            SpriteRenderer renderer =
                marker.GetComponentInChildren<SpriteRenderer>(true);
            if (renderer == null)
                continue;

            material = CloneLineMaterial(renderer.sharedMaterial);
            sortingLayerId = renderer.sortingLayerID;
            sortingOrder = Mathf.Max(0, renderer.sortingOrder - 1);
            break;
        }

        if (material == null)
            material = CreateFallbackMaterial();
    }

    /// <summary>
    /// 复制节点 Sprite 的材质以继承当前渲染管线与透明混合，但把贴图换成纯白，
    /// 否则 LineRenderer 会把节点 Sprite 的图案拉伸到整条线上。
    /// </summary>
    private static Material CloneLineMaterial(Material source)
    {
        if (source == null)
            return null;

        var material = new Material(source)
        {
            hideFlags = HideFlags.DontSave
        };
        material.mainTexture = Texture2D.whiteTexture;
        if (material.HasProperty("_Color"))
            material.color = Color.white;
        return material;
    }

    private static Material CreateFallbackMaterial()
    {
        Shader shader = Shader.Find("Sprites/Default")
            ?? Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
            ?? Shader.Find("Unlit/Color");
        return shader != null
            ? new Material(shader) { hideFlags = HideFlags.DontSave }
            : null;
    }

    /// <summary>运行时创建的材质随根物体一起销毁，避免退出 Play 后残留。</summary>
    private sealed class MaterialOwner : MonoBehaviour
    {
        public Material material;

        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);
        }
    }
}
