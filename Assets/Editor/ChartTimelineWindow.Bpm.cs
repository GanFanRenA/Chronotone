using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float BpmLaneHeight = 30f;
    private const float BpmDetailPanelHeight = 48f;
    private const float BpmLaneHeaderHeight = 14f;

    private static readonly Color BpmBarColor = new Color(0.30f, 0.62f, 0.44f, 0.45f);
    private static readonly Color BpmSelectedColor = new Color(0.45f, 0.85f, 0.62f, 0.70f);
    private static readonly Color BpmBoundaryColor = new Color(0.9f, 0.9f, 0.9f, 0.9f);

    private int selectedBpmSegmentIndex = -1;

    private bool bpmDragging;
    private bool bpmDragChanged;
    private bool bpmDragRecorded;
    private int bpmDragIndex = -1;
    private float bpmDragMouseStartBeat;
    private float bpmDragStartBeat;
    private float bpmDragMinBeat;
    private float bpmDragMaxBeat;

    private List<BpmSegment> GetBpmSegments() =>
        targetPlayer != null && targetPlayer.BpmTimeline != null
            ? targetPlayer.BpmTimeline.segments
            : null;

    private void ValidateBpmSelection()
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (selectedBpmSegmentIndex < 0)
            return;

        if (segments == null || selectedBpmSegmentIndex >= segments.Count)
            selectedBpmSegmentIndex = -1;
    }

    private float GetDetailPanelHeight()
    {
        if (selectedBpmSegmentIndex >= 0)
            return BpmDetailPanelHeight;
        if (selectedVfxIndex >= 0)
            return VfxDetailPanelHeight;
        return 0f;
    }

    // ---- 绘制 ----

    private void DrawBpmLane(Rect rect)
    {
        EditorGUI.DrawRect(rect, new Color(0.11f, 0.14f, 0.12f));

        GUI.Label(
            new Rect(rect.x + 8f, rect.y, rect.width - 16f, BpmLaneHeaderHeight),
            "BPM/速度：左键选段 · 拖动改起点拍 · B 在播放头插段 · 右键删除",
            EditorStyles.miniLabel);

        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || segments.Count == 0)
            return;

        float contentY = rect.y + BpmLaneHeaderHeight;
        float contentHeight = Mathf.Max(1f, rect.height - BpmLaneHeaderHeight);

        for (int i = 0; i < segments.Count; i++)
        {
            BpmSegment seg = segments[i];
            if (seg == null)
                continue;

            float startX = rect.x + (seg.beat - scrollBeat) * pixelsPerBeat;
            float endX = i < segments.Count - 1 && segments[i + 1] != null
                ? rect.x + (segments[i + 1].beat - scrollBeat) * pixelsPerBeat
                : rect.xMax;

            if (endX < rect.x - 10f || startX > rect.xMax + 10f)
                continue;

            Rect bar = new Rect(
                startX,
                contentY + 2f,
                Mathf.Max(1f, endX - startX),
                contentHeight - 4f);

            bool selected = i == selectedBpmSegmentIndex;
            EditorGUI.DrawRect(bar, selected ? BpmSelectedColor : BpmBarColor);
            if (selected)
                DrawSelectionOutline(bar);

            EditorGUI.DrawRect(new Rect(startX - 1f, contentY, 2f, contentHeight), BpmBoundaryColor);

            if (bar.width > 42f)
            {
                GUI.Label(
                    new Rect(bar.x + 4f, contentY + 1f, bar.width - 8f, contentHeight - 2f),
                    $"{seg.bpm:0.##} / {seg.speed:0.#}",
                    EditorStyles.miniLabel);
            }
        }
    }

    private void DrawBpmDetailPanel(Rect rect)
    {
        if (rect.height <= 0f)
            return;

        EditorGUI.DrawRect(rect, new Color(0.15f, 0.17f, 0.16f));
        EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), new Color(0.35f, 0.35f, 0.35f));

        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null ||
            selectedBpmSegmentIndex < 0 ||
            selectedBpmSegmentIndex >= segments.Count)
        {
            return;
        }

        BpmSegment seg = segments[selectedBpmSegmentIndex];
        if (seg == null)
            return;

        const float fieldWidth = 90f;
        const float gap = 8f;
        float x = rect.x + 8f;
        float y = rect.y + 6f;

        float previousLabelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 36f;

        EditorGUI.BeginChangeCheck();

        float newBeat = EditorGUI.FloatField(new Rect(x, y, fieldWidth, 18f), "起点", seg.beat);
        x += fieldWidth + gap;
        float newBpm = EditorGUI.FloatField(new Rect(x, y, fieldWidth, 18f), "BPM", seg.bpm);
        x += fieldWidth + gap;
        float newSpeed = EditorGUI.FloatField(new Rect(x, y, fieldWidth, 18f), "速度", seg.speed);

        EditorGUIUtility.labelWidth = previousLabelWidth;

        if (EditorGUI.EndChangeCheck())
        {
            RecordBpmUndo("Edit BPM Segment");
            float oldBeat = seg.beat;
            seg.beat = Mathf.Max(0f, newBeat);
            seg.bpm = Mathf.Max(0.001f, newBpm);
            seg.speed = Mathf.Max(0f, newSpeed);
            NormalizeBpmSegmentBeat(selectedBpmSegmentIndex);
            CommitBpmEdit(Mathf.Max(0f, Mathf.Min(oldBeat, seg.beat)));
        }
    }

    // ---- 交互 ----

    private void HandleBpmInput(Rect rect)
    {
        Event e = Event.current;

        if (HandleTimelineWheel(e, rect))
            return;

        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || segments.Count == 0)
            return;

        bool rightClick =
            e.type == EventType.ContextClick ||
            (e.type == EventType.MouseDown && e.button == 1);

        if (rightClick && rect.Contains(e.mousePosition))
        {
            ShowBpmContextMenu(rect, e.mousePosition);
            e.Use();
            return;
        }

        if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
        {
            float beat = ScreenXToBeat(e.mousePosition.x, rect);
            int index = FindBpmSegmentAtBeat(segments, beat);
            if (index >= 0)
            {
                selectedBpmSegmentIndex = index;
                selectedVfxIndex = -1;
                BeginBpmDrag(e, rect, index);
            }
            else
            {
                selectedBpmSegmentIndex = -1;
            }

            e.Use();
            RequestRepaint();
            return;
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && bpmDragging)
        {
            UpdateBpmDrag(e, rect);
            e.Use();
            RequestRepaint();
            return;
        }

        if (e.type == EventType.MouseUp && e.button == 0 && bpmDragging)
        {
            EndBpmDrag();
            e.Use();
            RequestRepaint();
            return;
        }
    }

    private void ShowBpmContextMenu(Rect rect, Vector2 mouse)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null)
            return;

        float beat = ScreenXToBeat(mouse.x, rect);
        if (snap > 0f)
            beat = Mathf.Round(beat / snap) * snap;
        beat = Mathf.Max(0f, beat);

        int index = FindBpmSegmentAtBeat(segments, beat);

        var menu = new GenericMenu();
        if (index > 0)
        {
            menu.AddItem(
                new GUIContent($"删除 BPM 段（beat {segments[index].beat:0.###}）"),
                false,
                () => DeleteBpmSegment(index));
            menu.AddSeparator(string.Empty);
        }
        else if (index == 0)
        {
            menu.AddDisabledItem(new GUIContent("首段（beat 0）不能删除"));
        }

        menu.AddItem(
            new GUIContent($"在 beat {beat:0.###} 插入 BPM 段"),
            false,
            () => InsertBpmSegmentAt(beat));
        menu.ShowAsContext();
    }

    private int FindBpmSegmentAtBeat(List<BpmSegment> segments, float beat)
    {
        int result = -1;
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i] == null)
                continue;
            if (beat >= segments[i].beat)
                result = i;
            else
                break;
        }

        return result;
    }

    // ---- 拖动改起点 ----

    private void BeginBpmDrag(Event e, Rect rect, int index)
    {
        bpmDragging = index > 0; // 首段 beat=0 不可拖动，但可选中编辑数值
        if (!bpmDragging)
            return;

        List<BpmSegment> segments = GetBpmSegments();
        bpmDragChanged = false;
        bpmDragRecorded = false;
        bpmDragIndex = index;
        bpmDragMouseStartBeat = ScreenXToBeat(e.mousePosition.x, rect);
        bpmDragStartBeat = segments[index].beat;
        bpmDragMinBeat = segments[index - 1] != null ? segments[index - 1].beat + 0.001f : 0.001f;
        bpmDragMaxBeat = index + 1 < segments.Count && segments[index + 1] != null
            ? segments[index + 1].beat - 0.001f
            : float.MaxValue;
    }

    private void UpdateBpmDrag(Event e, Rect rect)
    {
        if (!bpmDragging || bpmDragIndex < 0)
            return;

        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || bpmDragIndex >= segments.Count)
            return;

        float mouseBeat = ScreenXToBeat(e.mousePosition.x, rect);
        float delta = mouseBeat - bpmDragMouseStartBeat;
        if (!(e.control || e.command) && snap > 0f)
            delta = Mathf.Round(delta / snap) * snap;

        float newBeat = Mathf.Clamp(bpmDragStartBeat + delta, bpmDragMinBeat, bpmDragMaxBeat);
        if (Mathf.Approximately(segments[bpmDragIndex].beat, newBeat))
            return;

        if (!bpmDragRecorded)
        {
            RecordBpmUndo("Move BPM Segment");
            bpmDragRecorded = true;
        }

        segments[bpmDragIndex].beat = newBeat;
        bpmDragChanged = true;
    }

    private void EndBpmDrag()
    {
        bpmDragging = false;
        int index = bpmDragIndex;
        bpmDragIndex = -1;

        if (bpmDragChanged && targetPlayer != null && index >= 0)
        {
            List<BpmSegment> segments = GetBpmSegments();
            float finalBeat = segments != null && index < segments.Count
                ? segments[index].beat
                : bpmDragStartBeat;
            CommitBpmEdit(Mathf.Max(0f, Mathf.Min(bpmDragStartBeat, finalBeat)));
        }
        else
        {
            RequestRepaint();
        }

        bpmDragChanged = false;
        bpmDragRecorded = false;
    }

    // ---- 增删段 ----

    private void AddBpmSegmentAtPlayhead()
    {
        if (targetPlayer == null)
            return;

        float beat = Mathf.Max(0f, playheadBeat);
        if (snap > 0f)
            beat = Mathf.Round(beat / snap) * snap;

        InsertBpmSegmentAt(beat);
    }

    private void InsertBpmSegmentAt(float beat)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || segments.Count == 0)
            return;

        beat = Mathf.Max(0.001f, beat);
        int index = FindBpmSegmentAtBeat(segments, beat);
        if (index < 0)
            return;

        // 已落在某段起点上则不重复插入。
        if (Mathf.Abs(segments[index].beat - beat) <= 0.0001f)
        {
            selectedBpmSegmentIndex = index;
            RequestRepaint();
            return;
        }

        RecordBpmUndo("Insert BPM Segment");
        var segment = new BpmSegment
        {
            beat = beat,
            bpm = segments[index].bpm,
            speed = segments[index].speed
        };
        segments.Insert(index + 1, segment);
        selectedBpmSegmentIndex = index + 1;
        CommitBpmEdit(beat);
    }

    private void DeleteBpmSegment(int index)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || index <= 0 || index >= segments.Count)
            return;

        RecordBpmUndo("Delete BPM Segment");
        segments.RemoveAt(index);
        if (selectedBpmSegmentIndex == index)
            selectedBpmSegmentIndex = -1;
        else if (selectedBpmSegmentIndex > index)
            selectedBpmSegmentIndex--;

        CommitBpmEdit(0f);
    }

    // ---- 工具 ----

    private void RecordBpmUndo(string name)
    {
        if (targetPlayer != null)
            Undo.RecordObject(targetPlayer, name);
    }

    private void CommitBpmEdit(float updatePosFromBeat)
    {
        if (targetPlayer == null)
            return;

        if (targetPlayer.BpmTimeline != null)
            targetPlayer.BpmTimeline.RebuildDistanceCache();

        targetPlayer.UpdatePos(updatePosFromBeat);
        targetPlayer.MarkDirty();
        EditorUtility.SetDirty(targetPlayer);
        InvalidateMarkers();
        RequestRepaint();
        SceneView.RepaintAll();
    }

    private void NormalizeBpmSegmentBeat(int index)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || index < 0 || index >= segments.Count)
            return;

        if (index == 0)
        {
            segments[index].beat = 0f;
            return;
        }

        float minBeat = segments[index - 1] != null ? segments[index - 1].beat + 0.001f : 0.001f;
        float maxBeat = index + 1 < segments.Count && segments[index + 1] != null
            ? segments[index + 1].beat - 0.001f
            : float.MaxValue;
        segments[index].beat = Mathf.Clamp(segments[index].beat, minBeat, maxBeat);
    }
}
