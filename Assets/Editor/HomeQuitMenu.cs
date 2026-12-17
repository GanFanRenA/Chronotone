#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 编辑器工具：把 <see cref="HomeQuitController"/> 挂到含 Exit 按钮的根 Canvas 上，
/// 并把该 Exit 按钮赋给它的 quitButton。
///
/// 菜单：Tools/Chronotone/Setup Home Quit
/// </summary>
public static class HomeQuitMenu
{
    private const string ExitButtonName = "Exit";

    [MenuItem("Tools/Chronotone/Setup Home Quit", priority = 101)]
    public static void SetupHomeQuit()
    {
        Canvas canvas = FindCanvasWithExitButton(out Button exitButton);
        if (canvas == null || exitButton == null)
        {
            Debug.LogError(
                "HomeQuitMenu: 当前场景未找到带 Button 组件的 Exit 按钮，请先打开 Home 场景并确认退出按钮存在。");
            return;
        }

        HomeQuitController controller = canvas.GetComponent<HomeQuitController>();
        if (controller == null)
            controller = Undo.AddComponent<HomeQuitController>(canvas.gameObject);

        Undo.RecordObject(controller, "Setup Home Quit");

        SerializedObject serialized = new SerializedObject(controller);
        SerializedProperty quitButton = serialized.FindProperty("quitButton");
        if (quitButton != null)
            quitButton.objectReferenceValue = exitButton;
        serialized.ApplyModifiedProperties();

        EditorUtility.SetDirty(controller);
        EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);
        Debug.Log("HomeQuitMenu: 已将 HomeQuitController 挂到 Canvas 并绑定 Exit 按钮。");
    }

    /// <summary>查找层级中包含 Exit 按钮的 Canvas，并返回它的根 Canvas。</summary>
    private static Canvas FindCanvasWithExitButton(out Button exitButton)
    {
        Canvas[] canvases = Object.FindObjectsByType<Canvas>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas candidate = canvases[i];
            if (candidate == null)
                continue;

            Transform exit = FindDescendant(candidate.transform, ExitButtonName);
            Button button = exit != null ? exit.GetComponent<Button>() : null;
            if (button == null)
                continue;

            exitButton = button;
            return candidate.rootCanvas;
        }

        exitButton = null;
        return null;
    }

    private static Transform FindDescendant(Transform root, string name)
    {
        if (root == null)
            return null;

        if (root.name == name)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDescendant(root.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }
}
#endif
