using UnityEditor;
using UnityEngine;

/// <summary>
/// 在 Scene 视图里用手柄直接拖拽飞入/飞出的「偏移点」，实时改写距离与角度。
/// 只对当前选中的、带 StageFlyAnimation 的物体生效；拖动会写入距离/角度并记录 Undo。
/// </summary>
[InitializeOnLoad]
public static class StageFlyGizmo
{
    private const float HandleScale = 0.12f;

    static StageFlyGizmo()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (Application.isPlaying || Selection.gameObjects == null)
            return;

        foreach (GameObject go in Selection.gameObjects)
        {
            if (go == null)
                continue;

            StageFlyAnimation fly = go.GetComponent<StageFlyAnimation>();
            if (fly != null)
                EditFly(fly);
        }
    }

    private static void EditFly(StageFlyAnimation fly)
    {
        var so = new SerializedObject(fly);
        so.Update();

        SerializedProperty flyInEnabled = so.FindProperty("flyInEnabled");
        SerializedProperty flyInDistance = so.FindProperty("flyInDistance");
        SerializedProperty flyInAngle = so.FindProperty("flyInAngle");
        SerializedProperty flyOutEnabled = so.FindProperty("flyOutEnabled");
        SerializedProperty flyOutDistance = so.FindProperty("flyOutDistance");
        SerializedProperty flyOutAngle = so.FindProperty("flyOutAngle");

        Vector3 original = fly.transform.position;
        float handleSize = HandleUtility.GetHandleSize(original) * HandleScale;
        bool changed = false;

        if (flyInEnabled.boolValue)
        {
            Vector3 point =
                original + Direction(flyInAngle.floatValue) * flyInDistance.floatValue;
            EditorGUI.BeginChangeCheck();
            Vector3 newPoint = Handles.FreeMoveHandle(
                GUIUtility.GetControlID(FocusType.Passive),
                point,
                Quaternion.identity,
                handleSize,
                Vector3.zero,
                Handles.SphereHandleCap);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(fly, "Drag Fly In");
                WriteDistanceAngle(newPoint - original, flyInDistance, flyInAngle);
                changed = true;
            }
        }

        if (flyOutEnabled.boolValue)
        {
            Vector3 point =
                original + Direction(flyOutAngle.floatValue) * flyOutDistance.floatValue;
            EditorGUI.BeginChangeCheck();
            Vector3 newPoint = Handles.FreeMoveHandle(
                GUIUtility.GetControlID(FocusType.Passive),
                point,
                Quaternion.identity,
                handleSize,
                Vector3.zero,
                Handles.SphereHandleCap);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(fly, "Drag Fly Out");
                WriteDistanceAngle(newPoint - original, flyOutDistance, flyOutAngle);
                changed = true;
            }
        }

        if (changed)
        {
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(fly);
            SceneView.RepaintAll();
        }

        so.Dispose();
    }

    private static void WriteDistanceAngle(
        Vector3 delta,
        SerializedProperty distance,
        SerializedProperty angle)
    {
        Vector2 d = new Vector2(delta.x, delta.y);
        distance.floatValue = d.magnitude;
        angle.floatValue = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
    }

    private static Vector3 Direction(float angleDegrees)
    {
        float rad = angleDegrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0f);
    }
}
