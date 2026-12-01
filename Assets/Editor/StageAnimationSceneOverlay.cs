using UnityEditor;
using UnityEngine;

/// <summary>
/// 在 Scene 视图里可视化「物体式舞台动画」（只读，不改场景）：
/// - 飞入/飞出轨迹线：原始位置 ↔ 偏移点（虚线 + 端点圆点），
/// - 平台旁的 beat 标签：飞入结束拍 / 飞出开始拍 / 淡入结束拍 / 淡出开始拍。
/// 只对当前选中的、带 StageFlyAnimation / StageDisplayAnimation 的物体生效。
/// </summary>
[InitializeOnLoad]
public static class StageAnimationSceneOverlay
{
    private static readonly Color FlyInColor = new Color(0.35f, 0.95f, 0.55f, 0.95f);
    private static readonly Color FlyOutColor = new Color(1f, 0.7f, 0.25f, 0.95f);
    private static readonly Color FadeColor = new Color(0.45f, 0.85f, 1f, 0.95f);
    private static readonly Color AnchorColor = Color.white;

    static StageAnimationSceneOverlay()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (Application.isPlaying || Selection.gameObjects == null)
            return;

        Event e = Event.current;
        if (e == null || e.type != EventType.Repaint)
            return;

        foreach (GameObject go in Selection.gameObjects)
        {
            if (go == null)
                continue;

            StageFlyAnimation fly = go.GetComponent<StageFlyAnimation>();
            if (fly != null)
                DrawFly(fly);

            StageDisplayAnimation fade = go.GetComponent<StageDisplayAnimation>();
            if (fade != null)
                DrawFade(fade);
        }
    }

    private static void DrawFly(StageFlyAnimation fly)
    {
        var so = new SerializedObject(fly);
        bool flyInEnabled = so.FindProperty("flyInEnabled").boolValue;
        float flyInDistance = so.FindProperty("flyInDistance").floatValue;
        float flyInAngle = so.FindProperty("flyInAngle").floatValue;
        float flyInEndBeat = so.FindProperty("flyInEndBeat").floatValue;
        bool flyOutEnabled = so.FindProperty("flyOutEnabled").boolValue;
        float flyOutDistance = so.FindProperty("flyOutDistance").floatValue;
        float flyOutAngle = so.FindProperty("flyOutAngle").floatValue;
        float flyOutStartBeat = so.FindProperty("flyOutStartBeat").floatValue;
        so.Dispose();

        Vector3 original = fly.transform.position;
        float handle = HandleUtility.GetHandleSize(original);

        Handles.color = AnchorColor;
        Handles.DrawSolidDisc(original, Vector3.forward, handle * 0.05f);

        if (flyInEnabled)
        {
            Vector3 start = original + Direction(flyInAngle) * flyInDistance;
            Handles.color = FlyInColor;
            Handles.DrawDottedLine(start, original, 4f);
            Handles.DrawSolidDisc(start, Vector3.forward, handle * 0.04f);
            Handles.Label(start + Vector3.up * 0.35f, $"飞入 {flyInEndBeat:0.##}");
        }

        if (flyOutEnabled)
        {
            Vector3 end = original + Direction(flyOutAngle) * flyOutDistance;
            Handles.color = FlyOutColor;
            Handles.DrawDottedLine(original, end, 4f);
            Handles.DrawSolidDisc(end, Vector3.forward, handle * 0.04f);
            Handles.Label(end + Vector3.up * 0.35f, $"飞出 {flyOutStartBeat:0.##}");
        }
    }

    private static void DrawFade(StageDisplayAnimation fade)
    {
        var so = new SerializedObject(fade);
        bool fadeInEnabled = so.FindProperty("fadeInEnabled").boolValue;
        float fadeInEndBeat = so.FindProperty("fadeInEndBeat").floatValue;
        bool fadeOutEnabled = so.FindProperty("fadeOutEnabled").boolValue;
        float fadeOutStartBeat = so.FindProperty("fadeOutStartBeat").floatValue;
        so.Dispose();

        if (!fadeInEnabled && !fadeOutEnabled)
            return;

        var lines = new System.Collections.Generic.List<string>();
        if (fadeInEnabled)
            lines.Add($"淡入 {fadeInEndBeat:0.##}");
        if (fadeOutEnabled)
            lines.Add($"淡出 {fadeOutStartBeat:0.##}");

        Handles.color = FadeColor;
        Handles.Label(
            fade.transform.position + Vector3.down * 0.4f,
            string.Join("\n", lines));
    }

    private static Vector3 Direction(float angleDegrees)
    {
        float rad = angleDegrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0f);
    }
}
