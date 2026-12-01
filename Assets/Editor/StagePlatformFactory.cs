using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 物体式舞台平台生成工具。
/// 在 Scene 视图按 <b>Ctrl+Shift+P</b>，会在鼠标悬停处生成一个空的「小 Tilemap 平台」：
/// 作为场景 Grid 的子物体 "Platform (N)"，带 Tilemap + TilemapRenderer + TilemapCollider2D，
/// 并把物体放到 Blocking 层（Layer 6，与 GameSettings.blockingLayers = 1&lt;&lt;6 对应）。
/// 生成后自动选中并打开 Tile Palette，随后直接用刷子画平台的形状。
/// </summary>
[InitializeOnLoad]
public static class StagePlatformFactory
{
    private const int BlockingLayer = 6;
    private const string TilePaletteMenuPath = "Window/2D/Tile Palette";

    static StagePlatformFactory()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (Application.isPlaying || sceneView == null)
            return;

        Event e = Event.current;
        if (e == null ||
            e.type != EventType.KeyDown ||
            e.keyCode != KeyCode.P ||
            !e.control ||
            !e.shift)
        {
            return;
        }

        SpawnPlatformAtMouse(sceneView, e.mousePosition);
        e.Use();
    }

    private static void SpawnPlatformAtMouse(SceneView sceneView, Vector2 guiPosition)
    {
        Transform grid = ResolveGrid();
        if (grid == null)
        {
            Debug.LogWarning(
                "[StagePlatformFactory] 场景里没有 Grid（Grid 组件），无法生成平台。" +
                "请先创建 Grid。");
            return;
        }

        Vector3 world = GuiToWorldZ0(guiPosition);
        Vector3 local = grid.InverseTransformPoint(world);

        var go = new GameObject(
            NextPlatformName(grid),
            typeof(Tilemap),
            typeof(TilemapRenderer),
            typeof(TilemapCollider2D));
        go.layer = BlockingLayer;

        Transform t = go.transform;
        t.SetParent(grid, false);
        t.localPosition = local;

        // 平台渲染带与现有场景一致（节点 Sprite 在 10/11，平台在 0）。
        TilemapRenderer renderer = go.GetComponent<TilemapRenderer>();
        if (renderer != null)
            renderer.sortingOrder = 0;

        Undo.RegisterCreatedObjectUndo(go, "Create Stage Platform");
        Selection.activeGameObject = go;

        if (sceneView != null)
            sceneView.Focus();

        EditorApplication.ExecuteMenuItem(TilePaletteMenuPath);
        MarkSceneDirty(go);
    }

    private static Transform ResolveGrid()
    {
        Grid[] grids = Object.FindObjectsByType<Grid>(FindObjectsSortMode.None);
        return grids != null && grids.Length > 0
            ? grids[0].transform
            : null;
    }

    private static string NextPlatformName(Transform grid)
    {
        int max = 0;
        for (int i = 0; i < grid.childCount; i++)
        {
            string name = grid.GetChild(i).name;
            if (!name.StartsWith("Platform (", System.StringComparison.Ordinal) ||
                !name.EndsWith(")", System.StringComparison.Ordinal))
            {
                continue;
            }

            string inner = name.Substring(
                "Platform (".Length,
                name.Length - "Platform (".Length - 1);
            if (int.TryParse(inner, out int n) && n > max)
                max = n;
        }

        return $"Platform ({max + 1})";
    }

    private static Vector3 GuiToWorldZ0(Vector2 guiPosition)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(guiPosition);
        var plane = new Plane(Vector3.forward, Vector3.zero);
        if (plane.Raycast(ray, out float enter))
            return ray.GetPoint(enter);

        return ray.origin;
    }

    private static void MarkSceneDirty(GameObject go)
    {
        var scene = go.scene;
        if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
            EditorSceneManager.MarkSceneDirty(scene);
    }
}
