using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 物体式舞台平台生成工具。
/// 在 Scene 视图按 <b>Ctrl+Shift+E</b>（左手单手即可按下），会在鼠标悬停处生成一个空的「小 Tilemap 平台」：
/// 作为场景 Grid 的子物体 "Platform (N)"，带 Tilemap + TilemapRenderer + TilemapCollider2D，
/// 并把物体放到 Blocking 层（Layer 6，与 GameSettings.blockingLayers = 1&lt;&lt;6 对应）。
/// 生成位置会吸附到鼠标处最近的格点（整数格坐标），保证之后画笔填的 Tile 正好落在整格上。
/// 平台中心（物体坐标）在 Scene 视图里用编辑器专用的十字标出（见 StagePlatformCenterGizmo，仅编辑器显示）。
/// 生成后自动选中、打开 Tile Palette 并切换到画笔（Paint）工具，随后直接用刷子画平台的形状。
/// </summary>
[InitializeOnLoad]
public static class StagePlatformFactory
{
    private const int BlockingLayer = 6;
    private const string TilePaletteMenuPath = "Window/2D/Tile Palette";

    // 打开 Tile Palette 后需要等它注册完绘制状态，才能切到画笔工具。
    private const int MaxBrushActivateAttempts = 20;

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
            e.keyCode != KeyCode.E ||
            !e.control ||
            !e.shift ||
            e.alt)
        {
            return;
        }

        SpawnPlatformAtMouse(sceneView, e.mousePosition);
        e.Use();
    }

    private static void SpawnPlatformAtMouse(SceneView sceneView, Vector2 guiPosition)
    {
        Grid grid = ResolveGrid();
        if (grid == null)
        {
            Debug.LogWarning(
                "[StagePlatformFactory] 场景里没有 Grid（Grid 组件），无法生成平台。" +
                "请先创建 Grid。");
            return;
        }

        Transform gridTransform = grid.transform;
        Vector3 world = GuiToWorldZ0(guiPosition);
        Vector3 local = SnapToCellGrid(grid, gridTransform.InverseTransformPoint(world));

        var go = new GameObject(
            NextPlatformName(gridTransform),
            typeof(Tilemap),
            typeof(TilemapRenderer),
            typeof(TilemapCollider2D));
        go.layer = BlockingLayer;

        Transform t = go.transform;
        t.SetParent(gridTransform, false);
        t.localPosition = local;

        // 平台渲染带与现有场景一致（节点 Sprite 在 10/11，平台在 0）。
        TilemapRenderer renderer = go.GetComponent<TilemapRenderer>();
        if (renderer != null)
            renderer.sortingOrder = 0;

        Undo.RegisterCreatedObjectUndo(go, "Create Stage Platform");
        Selection.activeGameObject = go;

        OpenTilePaletteAndActivatePaintTool(go);

        if (sceneView != null)
            sceneView.Focus();

        MarkSceneDirty(go);
    }

    /// <summary>
    /// 打开 Tile Palette 窗口（打开后 GridPaintingState 才进入绘制状态），
    /// 然后延后一帧把当前工具切成画笔，方便生成完立刻画平台。
    /// </summary>
    private static void OpenTilePaletteAndActivatePaintTool(GameObject platform)
    {
        EditorApplication.ExecuteMenuItem(TilePaletteMenuPath);
        EditorApplication.delayCall += () => TryActivatePaintTool(platform, 0);
    }

    private static void TryActivatePaintTool(GameObject platform, int attempt)
    {
        if (platform == null)
            return;

        // 需要 Tile Palette 已注册绘制状态、且已经拿到画笔，TilemapEditorTool 才可用。
        if (!GridPaintingState.isEditing || GridPaintingState.gridBrush == null)
        {
            if (attempt >= MaxBrushActivateAttempts)
            {
                Debug.LogWarning(
                    "[StagePlatformFactory] 平台已生成，但 Tile Palette 还没有可用的画笔，" +
                    "无法自动切换到画笔工具。请在 Tile Palette 里选一个 Brush。");
                return;
            }

            EditorApplication.delayCall += () => TryActivatePaintTool(platform, attempt + 1);
            return;
        }

        // 让画笔直接作用在刚生成的平台上，不用再手动点一下平台。
        if (GridPaintingState.scenePaintTarget != platform)
            GridPaintingState.scenePaintTarget = platform;

        if (ToolManager.activeToolType != typeof(PaintTool))
            TilemapEditorTool.SetActiveEditorTool(typeof(PaintTool));
    }

    private static Grid ResolveGrid()
    {
        Grid[] grids = Object.FindObjectsByType<Grid>(FindObjectsSortMode.None);
        return grids != null && grids.Length > 0
            ? grids[0]
            : null;
    }

    /// <summary>
    /// 把 Grid 本地坐标吸附到最近的格点（整数格坐标），保证平台的格子与 Grid 的格子对齐，
    /// 之后用画笔填的 Tile 就正好落在整格上。z 保持鼠标所在平面不变。
    /// </summary>
    private static Vector3 SnapToCellGrid(Grid grid, Vector3 local)
    {
        Vector3 cellSize = grid.cellSize;
        return new Vector3(
            SnapAxis(local.x, cellSize.x),
            SnapAxis(local.y, cellSize.y),
            local.z);
    }

    private static float SnapAxis(float value, float cellSize)
    {
        // cellSize 为 0（例如二维 Grid 的 z）时无法按格换算，退回按 1 单位吸附。
        if (Mathf.Approximately(cellSize, 0f))
            return Mathf.Round(value);

        return Mathf.Round(value / cellSize) * cellSize;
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
