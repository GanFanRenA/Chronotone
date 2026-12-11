using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 标尺模式的编辑器可视化：在 Scene 视图里用 Handle 画出相邻节点之间的曼哈顿折线
/// （竖直虚线 = Y 差，水平实线 = Beat 差，旁边标注差值）。
/// 只在编辑模式显示，进入 Play 后由运行时的 NodeRulerVisuals 接管。
/// 不生成物体、不写入场景，颜色与开关都来自 GameSettings 的标尺模式配置。
/// </summary>
[InitializeOnLoad]
public static class NodeRulerGizmo
{
    private static readonly List<ChartPlayer> Players = new List<ChartPlayer>();
    private static readonly Dictionary<ChartPlayer, NodeMarker[]> MarkersByPlayer =
        new Dictionary<ChartPlayer, NodeMarker[]>();
    private static readonly List<NodeRuler.Segment> Segments =
        new List<NodeRuler.Segment>();
    private static bool dirty = true;

    static NodeRulerGizmo()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;

        EditorApplication.hierarchyChanged -= MarkDirty;
        EditorApplication.hierarchyChanged += MarkDirty;

        Undo.undoRedoPerformed -= MarkDirty;
        Undo.undoRedoPerformed += MarkDirty;

        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;

        NodeMarker.EditorChanged -= OnMarkerEditorChanged;
        NodeMarker.EditorChanged += OnMarkerEditorChanged;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state) => MarkDirty();

    private static void OnMarkerEditorChanged(NodeMarker marker) => MarkDirty();

    private static void MarkDirty() => dirty = true;

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (sceneView == null || Application.isPlaying)
            return;

        Event current = Event.current;
        if (current == null || current.type != EventType.Repaint)
            return;

        GameSettingsSO settings = GameSettingsSO.LoadDefault();
        if (settings == null || !settings.RulerMode)
            return;

        EnsureCache();

        Color dashColor = settings.RulerDashColor;
        Color solidColor = settings.RulerSolidColor;
        Color labelColor = settings.RulerLabelColor;

        foreach (ChartPlayer player in Players)
        {
            if (player == null ||
                !MarkersByPlayer.TryGetValue(player, out NodeMarker[] markers) ||
                markers == null ||
                markers.Length < 2)
            {
                continue;
            }

            Segments.Clear();
            for (int i = 0; i + 1 < markers.Length; i++)
            {
                NodeMarker a = markers[i];
                NodeMarker b = markers[i + 1];
                if (a == null || b == null)
                    continue;

                Segments.Add(NodeRuler.MakeSegment(
                    a.beat,
                    a.transform.position,
                    b.beat,
                    b.transform.position));
            }

            foreach (NodeRuler.Segment segment in Segments)
                DrawSegment(segment, dashColor, solidColor, labelColor);
        }
    }

    private static void EnsureCache()
    {
        if (!dirty)
            return;

        dirty = false;
        Players.Clear();
        MarkersByPlayer.Clear();

        ChartPlayer[] players =
            Object.FindObjectsByType<ChartPlayer>(FindObjectsSortMode.None);
        foreach (ChartPlayer player in players)
        {
            if (player == null)
                continue;

            Transform root = player.scanRoot != null
                ? player.scanRoot
                : player.transform;
            NodeMarker[] markers =
                root.GetComponentsInChildren<NodeMarker>(false);
            System.Array.Sort(markers, (a, b) =>
            {
                int byBeat = a.beat.CompareTo(b.beat);
                return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
            });

            Players.Add(player);
            MarkersByPlayer[player] = markers;
        }
    }

    private static void DrawSegment(
        NodeRuler.Segment segment,
        Color dashColor,
        Color solidColor,
        Color labelColor)
    {
        Vector3 start = ToV3(segment.Start);
        Vector3 corner = ToV3(segment.Corner);
        Vector3 end = ToV3(segment.End);

        if (segment.YDistance > 0.0001f)
        {
            Handles.color = dashColor;
            Handles.DrawDottedLine(start, corner, 4f);
        }

        if (segment.BeatDistance > 0.0001f)
        {
            Handles.color = solidColor;
            Handles.DrawAAPolyLine(3f, corner, end);
        }

        float handleSize = HandleUtility.GetHandleSize(corner);
        Handles.color = labelColor;

        if (segment.YDistance > 0.0001f)
        {
            Vector3 mid = (start + corner) * 0.5f;
            Handles.Label(
                mid + Vector3.left * (handleSize * 0.2f),
                NodeRuler.FormatY(segment.YDistance));
        }

        if (segment.BeatDistance > 0.0001f)
        {
            Vector3 mid = (corner + end) * 0.5f;
            Handles.Label(
                mid + Vector3.up * (handleSize * 0.2f),
                NodeRuler.FormatBeat(segment.BeatDistance));
        }
    }

    private static Vector3 ToV3(Vector2 value) =>
        new Vector3(value.x, value.y, 0f);
}
