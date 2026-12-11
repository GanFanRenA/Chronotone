using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    /// <summary>
    /// 标尺模式（Scene 视图）：显示相邻节点之间的 Y 差（竖直虚线）与 Beat 差（水平实线），
    /// 并在各自旁边标注差值。由 Chart Timeline 工具栏的「标尺」开关控制，只在编辑模式显示。
    /// 颜色沿用 GameSettings 的标尺配色，判定位置取节点的世界坐标。
    /// </summary>
    private void DrawNodeRuler(SceneView sceneView)
    {
        if (Event.current == null ||
            Event.current.type != EventType.Repaint ||
            !showRuler ||
            Application.isPlaying ||
            targetPlayer == null)
        {
            return;
        }

        NodeMarker[] markers = GetMarkers();
        if (markers == null || markers.Length < 2)
            return;

        GameSettingsSO settings = GameSettingsSO.LoadDefault();
        if (settings == null)
            return;

        Color dashColor = settings.RulerDashColor;
        Color solidColor = settings.RulerSolidColor;
        Color labelColor = settings.RulerLabelColor;

        for (int i = 0; i + 1 < markers.Length; i++)
        {
            NodeMarker a = markers[i];
            NodeMarker b = markers[i + 1];
            if (a == null || b == null)
                continue;

            NodeRuler.Segment segment = NodeRuler.MakeSegment(
                a.beat,
                a.transform.position,
                b.beat,
                b.transform.position);

            Vector3 start = NodeRulerToV3(segment.Start);
            Vector3 corner = NodeRulerToV3(segment.Corner);
            Vector3 end = NodeRulerToV3(segment.End);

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
    }

    private static Vector3 NodeRulerToV3(Vector2 value) =>
        new Vector3(value.x, value.y, 0f);
}
