using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 编辑器专用的平台中心标记（只在编辑器里显示，不会进构建、不写入场景）。
/// 在 Scene 视图里，给选中的平台（以及 Tile Palette 当前绘制目标）画一个固定屏幕大小的十字：
/// 十字中心就是平台物体的坐标（生成时吸附到的整格点），方便随时确认中心在哪。
/// 不生成物体、不加组件、不改 Tilemap 的 Tile，也不参与碰撞。
/// </summary>
[InitializeOnLoad]
public static class StagePlatformCenterGizmo
{
    // 十字臂长相对于 HandleUtility.GetHandleSize 的倍数，保证缩放到任何距离大小都稳定。
    private const float HandleScreenScale = 0.15f;
    private static readonly Color CrossColor = new Color(1f, 0.9f, 0.2f, 0.95f);

    static StagePlatformCenterGizmo()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (sceneView == null)
            return;

        // 用画笔在 Tile Palette 里直接点平台时，选中物体不一定跟着换，
        // 所以把「当前绘制目标」也算进来，保证正在画的那个平台一直有十字。
        var drawn = new HashSet<int>();
        foreach (Tilemap tilemap in CollectPlatforms())
        {
            if (tilemap == null || !drawn.Add(tilemap.GetInstanceID()))
                continue;

            DrawCenterCross(tilemap.transform.position);
        }
    }

    private static IEnumerable<Tilemap> CollectPlatforms()
    {
        foreach (GameObject go in Selection.gameObjects)
        {
            if (TryGetPlatformTilemap(go, out Tilemap tilemap))
                yield return tilemap;
        }

        GameObject paintTarget = GridPaintingState.scenePaintTarget;
        if (TryGetPlatformTilemap(paintTarget, out Tilemap painted))
            yield return painted;
    }

    private static bool TryGetPlatformTilemap(GameObject go, out Tilemap tilemap)
    {
        tilemap = null;
        if (go == null || !go.scene.IsValid())
            return false;

        // 平台 = 带 Tilemap 的物体；再加 TilemapCollider2D 过滤，避免装饰用 Tilemap 也冒出十字。
        return go.TryGetComponent(out tilemap) &&
               go.TryGetComponent(out TilemapCollider2D _);
    }

    private static void DrawCenterCross(Vector3 center)
    {
        float size = HandleUtility.GetHandleSize(center) * HandleScreenScale;
        Handles.color = CrossColor;

        // 屏幕像素宽度 3 的十字，贴着 XY 平面画，缩放到任何距离都清晰可见。
        Handles.DrawAAPolyLine(3f, center + Vector3.left * size, center + Vector3.right * size);
        Handles.DrawAAPolyLine(3f, center + Vector3.down * size, center + Vector3.up * size);
    }
}
