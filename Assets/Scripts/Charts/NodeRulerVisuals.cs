using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 标尺模式的运行时可视化：把相邻节点之间的 Y 差（竖直虚线）与 Beat 差（水平实线）
/// 用 LineRenderer + 世界空间文本画出来。由 ChartPlayer 在 Start 时自动创建，
/// 不需要在场景里手摆物体；关闭标尺模式或节点不足两个时不创建任何东西。
/// 判定位置取自烘焙节点数据（NodeData.position），因此飞入动画不会影响标尺读数。
/// </summary>
public static class NodeRulerVisuals
{
    private const float LineWidth = 0.08f;
    private const float LabelFontSize = 0.6f;
    private const float LabelOffset = 0.35f;
    private const float DashWorldLength = 0.6f;
    private const int DashTextureWidth = 8;

    public static GameObject Create(ChartPlayer chartPlayer)
    {
        if (chartPlayer == null)
            return null;

        GameSettingsSO settings = chartPlayer.GameSettings;
        if (settings == null || !settings.RulerMode)
            return null;

        IReadOnlyList<NodeData> nodes = chartPlayer.Nodes;
        if (nodes == null || nodes.Count < 2)
            return null;

        ResolveLineStyle(
            chartPlayer,
            out Material baseMaterial,
            out int sortingLayerId,
            out int sortingOrder);
        if (baseMaterial == null)
        {
            Debug.LogWarning(
                "NodeRulerVisuals 找不到可用的线条材质，标尺线不会显示。",
                chartPlayer);
            return null;
        }

        TMP_FontAsset font = ResolveFont();
        if (font == null)
            Debug.LogWarning(
                "NodeRulerVisuals 找不到可用的字体，标尺标签不会显示。",
                chartPlayer);

        Texture2D dashTexture = CreateDashTexture();

        var root = new GameObject("Ruler Lines");
        root.transform.SetParent(chartPlayer.transform, false);
        root.transform.localPosition = Vector3.zero;

        var owner = root.AddComponent<MaterialOwner>();
        owner.material = baseMaterial;
        owner.texture = dashTexture;

        float z = root.transform.position.z;

        for (int i = 0; i + 1 < nodes.Count; i++)
        {
            NodeData a = nodes[i];
            NodeData b = nodes[i + 1];
            if (a == null || b == null)
                continue;

            NodeRuler.Segment segment = NodeRuler.MakeSegment(
                a.beat,
                a.position,
                b.beat,
                b.position);

            if (segment.YDistance > 0.0001f)
            {
                CreateDashedLine(
                    root.transform,
                    segment.Start,
                    segment.Corner,
                    z,
                    settings.RulerDashColor,
                    baseMaterial,
                    dashTexture,
                    sortingLayerId,
                    sortingOrder);

                if (font != null)
                {
                    CreateLabel(
                        root.transform,
                        (segment.Start + segment.Corner) * 0.5f +
                        Vector2.left * LabelOffset,
                        z,
                        NodeRuler.FormatY(segment.YDistance),
                        settings.RulerLabelColor,
                        font,
                        sortingLayerId,
                        sortingOrder + 1);
                }
            }

            if (segment.BeatDistance > 0.0001f)
            {
                CreateSolidLine(
                    root.transform,
                    segment.Corner,
                    segment.End,
                    z,
                    settings.RulerSolidColor,
                    baseMaterial,
                    sortingLayerId,
                    sortingOrder);

                if (font != null)
                {
                    CreateLabel(
                        root.transform,
                        (segment.Corner + segment.End) * 0.5f +
                        Vector2.up * LabelOffset,
                        z,
                        NodeRuler.FormatBeat(segment.BeatDistance),
                        settings.RulerLabelColor,
                        font,
                        sortingLayerId,
                        sortingOrder + 1);
                }
            }
        }

        if (root.transform.childCount == 0)
        {
            Object.Destroy(root);
            return null;
        }

        return root;
    }

    private static void CreateSolidLine(
        Transform parent,
        Vector2 from,
        Vector2 to,
        float z,
        Color color,
        Material baseMaterial,
        int sortingLayerId,
        int sortingOrder)
    {
        var lineObject = new GameObject("Beat Line");
        lineObject.transform.SetParent(parent, false);

        var line = lineObject.AddComponent<LineRenderer>();
        ConfigureLine(line);
        line.sharedMaterial = baseMaterial;
        line.textureMode = LineTextureMode.Stretch;
        line.startColor = color;
        line.endColor = color;
        line.sortingLayerID = sortingLayerId;
        line.sortingOrder = sortingOrder;
        line.positionCount = 2;
        line.SetPosition(0, new Vector3(from.x, from.y, z));
        line.SetPosition(1, new Vector3(to.x, to.y, z));
    }

    private static void CreateDashedLine(
        Transform parent,
        Vector2 from,
        Vector2 to,
        float z,
        Color color,
        Material baseMaterial,
        Texture2D dashTexture,
        int sortingLayerId,
        int sortingOrder)
    {
        float length = Vector2.Distance(from, to);

        // 每段虚线各用一份材质实例：mainTextureScale.x 需要按线长设置，
        // 才能让虚线密度（每段的实/空长度）在不同长度下保持一致。
        Material dashedMaterial = new Material(baseMaterial)
        {
            hideFlags = HideFlags.DontSave,
            mainTexture = dashTexture
        };
        if (dashedMaterial.HasProperty("_Color"))
            dashedMaterial.color = Color.white;
        dashedMaterial.mainTextureScale = new Vector2(
            Mathf.Max(1f, length / DashWorldLength),
            1f);

        var lineObject = new GameObject("Y Line");
        lineObject.transform.SetParent(parent, false);

        var line = lineObject.AddComponent<LineRenderer>();
        ConfigureLine(line);
        line.sharedMaterial = dashedMaterial;
        line.textureMode = LineTextureMode.Tile;
        line.startColor = color;
        line.endColor = color;
        line.sortingLayerID = sortingLayerId;
        line.sortingOrder = sortingOrder;
        line.positionCount = 2;
        line.SetPosition(0, new Vector3(from.x, from.y, z));
        line.SetPosition(1, new Vector3(to.x, to.y, z));

        lineObject.AddComponent<MaterialOwner>().material = dashedMaterial;
    }

    private static void CreateLabel(
        Transform parent,
        Vector2 position,
        float z,
        string text,
        Color color,
        TMP_FontAsset font,
        int sortingLayerId,
        int sortingOrder)
    {
        var labelObject = new GameObject("Ruler Label");
        labelObject.transform.SetParent(parent, false);
        labelObject.transform.position = new Vector3(position.x, position.y, z);

        var label = labelObject.AddComponent<TextMeshPro>();
        label.font = font;
        label.text = text;
        label.fontSize = LabelFontSize;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.sortingLayerID = sortingLayerId;
        label.sortingOrder = sortingOrder;
    }

    private static void ConfigureLine(LineRenderer line)
    {
        line.useWorldSpace = true;
        line.loop = false;
        line.widthMultiplier = LineWidth;
        line.numCapVertices = 4;
        line.numCornerVertices = 4;
        line.alignment = LineAlignment.View;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
    }

    /// <summary>
    /// 线路材质与排序优先沿用玩家本体的 SpriteRenderer：材质和当前渲染管线兼容，
    /// 排序比玩家低 1，保证标尺线在角色身后。找不到玩家时退回节点样式。
    /// </summary>
    private static void ResolveLineStyle(
        ChartPlayer chartPlayer,
        out Material material,
        out int sortingLayerId,
        out int sortingOrder)
    {
        material = null;
        sortingLayerId = 0;
        sortingOrder = 1;

        Player player = chartPlayer.ResolvePlayer();
        if (player != null)
        {
            Transform visualRoot = player.transform.Find("VisualRoot");
            SpriteRenderer renderer = visualRoot != null
                ? visualRoot.GetComponent<SpriteRenderer>()
                : player.GetComponent<SpriteRenderer>();
            if (renderer != null)
            {
                material = CloneLineMaterial(renderer.sharedMaterial);
                sortingLayerId = renderer.sortingLayerID;
                sortingOrder = Mathf.Max(0, renderer.sortingOrder - 1);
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
    /// 复制 Sprite 的材质以继承当前渲染管线与透明混合，但把贴图换成纯白，
    /// 否则 LineRenderer 会把 Sprite 图案拉伸到整条线上。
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

    private static Texture2D CreateDashTexture()
    {
        var texture = new Texture2D(
            DashTextureWidth,
            1,
            TextureFormat.RGBA32,
            false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };

        var pixels = new Color32[DashTextureWidth];
        int solidCount = DashTextureWidth / 2;
        for (int i = 0; i < DashTextureWidth; i++)
        {
            pixels[i] = i < solidCount
                ? new Color32(255, 255, 255, 255)
                : new Color32(255, 255, 255, 0);
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    private static TMP_FontAsset ResolveFont()
    {
        TMP_Settings.LoadDefaultSettings();

        TMP_FontAsset loaded = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        if (loaded != null)
            return loaded;

        TMP_FontAsset[] fonts =
            Resources.LoadAll<TMP_FontAsset>("Fonts & Materials");
        if (fonts != null)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null)
                    return fonts[i];
            }
        }

        return TMP_Settings.instance != null
            ? TMP_Settings.defaultFontAsset
            : null;
    }

    /// <summary>运行时创建的材质/贴图随根物体一起销毁，避免退出 Play 后残留。</summary>
    private sealed class MaterialOwner : MonoBehaviour
    {
        public Material material;
        public Texture2D texture;

        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);

            if (texture != null)
                Destroy(texture);
        }
    }
}
