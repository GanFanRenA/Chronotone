using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float BpmDetailPanelHeight = 48f;
    private const float BpmArrowHitHalfWidth = 7f;
    private const float BpmArrowHitHeight = 14f;

    private static readonly Color BpmArrowColor = new Color(0.55f, 0.95f, 0.72f, 0.95f);
    private static readonly Color BpmArrowSelectedColor = new Color(0.40f, 0.90f, 0.60f, 1f);

    private int selectedBpmSegmentIndex = -1;

    private bool bpmDragging;
    private bool bpmDragChanged;
    private bool bpmDragRecorded;
    private int bpmDragIndex = -1;
    private float bpmDragMouseStartBeat;
    private float bpmDragStartBeat;
    private float bpmDragMinBeat;
    private float bpmDragMaxBeat;

    private static Texture2D bpmArrowTexture;
    private static GUIStyle bpmLabelStyle;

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
        if (HasSelectedVfx)
            return VfxDetailPanelHeight;

        return 0f;
    }

    // ---- 绘制：在标尺底部画每段起点的小箭头 ----

    private void DrawBpmArrows(Rect rulerRect)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || segments.Count == 0)
            return;

        Texture2D arrow = EnsureBpmArrowTexture();
        GUIStyle labelStyle = EnsureBpmLabelStyle();

        for (int i = 0; i < segments.Count; i++)
        {
            BpmSegment seg = segments[i];
            if (seg == null)
                continue;

            float x = rulerRect.x + (seg.beat - scrollBeat) * pixelsPerBeat;
            if (x < -80f || x > rulerRect.xMax + 6f)
                continue;

            Color color = i == selectedBpmSegmentIndex ? BpmArrowSelectedColor : BpmArrowColor;

            // 箭头：标尺顶部，朝下
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(x - 5f, rulerRect.y + 2f, 10f, 8f), arrow);
            GUI.color = previous;

            // 小字：BPM / 速度（箭头右边）
            labelStyle.normal.textColor = color;
            GUI.Label(
                new Rect(x + 7f, rulerRect.y + 2f, 72f, 10f),
                new GUIContent($"{seg.bpm:0.##}/{seg.speed:0.#}"),
                labelStyle);
        }
    }

    private static GUIStyle EnsureBpmLabelStyle()
    {
        if (bpmLabelStyle == null)
        {
            bpmLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft
            };
        }

        return bpmLabelStyle;
    }

    private static Texture2D EnsureBpmArrowTexture()
    {
        if (bpmArrowTexture != null)
            return bpmArrowTexture;

        const int width = 10;
        const int height = 8;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            name = "ChartTimeline.BpmArrow",
            filterMode = FilterMode.Bilinear
        };

        var pixels = new Color32[width * height];
        float centerX = (width - 1) * 0.5f;
        for (int y = 0; y < height; y++)
        {
            float t = (float)y / (height - 1);           // 0 顶 → 1 底
            float halfWidth = (1f - t) * centerX;
            for (int x = 0; x < width; x++)
            {
                bool inside = Mathf.Abs(x - centerX) <= halfWidth;
                pixels[y * width + x] = inside
                    ? (Color32)Color.white
                    : new Color32(0, 0, 0, 0);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        bpmArrowTexture = texture;
        return bpmArrowTexture;
    }

    // ---- 详情面板 ----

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

        float newBeat = EditorGUI.DelayedFloatField(new Rect(x, y, fieldWidth, 18f), "起点", seg.beat);
        x += fieldWidth + gap;
        float newBpm = EditorGUI.DelayedFloatField(new Rect(x, y, fieldWidth, 18f), "BPM", seg.bpm);
        x += fieldWidth + gap;
        float newSpeed = EditorGUI.DelayedFloatField(new Rect(x, y, fieldWidth, 18f), "速度", seg.speed);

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
            // 修改完成后自动关闭详情面板，不再占用空间。
            selectedBpmSegmentIndex = -1;
        }
    }

    // ---- 交互：在标尺内点击/拖动箭头 ----

    private bool HandleBpmRulerInput(Event e, Rect rulerRect)
    {
        List<BpmSegment> segments = GetBpmSegments();
        if (segments == null || segments.Count == 0)
            return false;

        // 拖动中优先（鼠标可能已移出标尺）。
        if (bpmDragging)
        {
            if (e.type == EventType.MouseDrag && e.button == 0)
            {
                UpdateBpmDrag(e, rulerRect);
                e.Use();
                RequestRepaint();
                return true;
            }

            if (e.type == EventType.MouseUp && e.button == 0)
            {
                EndBpmDrag();
                e.Use();
                RequestRepaint();
                return true;
            }
        }

        bool rightClick =
            e.type == EventType.ContextClick ||
            (e.type == EventType.MouseDown && e.button == 1);

        if (rightClick && rulerRect.Contains(e.mousePosition))
        {
            if (FindBpmArrowAt(e.mousePosition, rulerRect, segments) >= 0)
            {
                ShowBpmContextMenu(rulerRect, e.mousePosition);
                e.Use();
                return true;
            }
            return false;
        }

        if (e.type == EventType.MouseDown && e.button == 0 && rulerRect.Contains(e.mousePosition))
        {
            int index = FindBpmArrowAt(e.mousePosition, rulerRect, segments);
            if (index < 0)
                return false;

            selectedBpmSegmentIndex = index;
            ClearVfxSelection();
            BeginBpmDrag(e, rulerRect, index);
            e.Use();
            RequestRepaint();
            return true;
        }

        return false;
    }

    private int FindBpmArrowAt(Vector2 mouse, Rect rulerRect, List<BpmSegment> segments)
    {
        // 命中盒只覆盖标尺顶部箭头所在的小区域，避免抢占下方红轴/蓝轴的点击。
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i] == null)
                continue;

            float x = rulerRect.x + (segments[i].beat - scrollBeat) * pixelsPerBeat;
            Rect hit = new Rect(
                x - BpmArrowHitHalfWidth,
                rulerRect.y,
                BpmArrowHitHalfWidth * 2f,
                BpmArrowHitHeight);
            if (hit.Contains(mouse))
                return i;
        }

        return -1;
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
        bpmDragging = index > 0; // 首段 beat=0 不可拖动，但可选中编辑数值。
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
        float newBeat = bpmDragStartBeat + delta;
        if (!(e.control || e.command) && snap > 0f)
            newBeat = Mathf.Round(newBeat / snap) * snap;

        newBeat = Mathf.Clamp(newBeat, bpmDragMinBeat, bpmDragMaxBeat);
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
        InvalidateWaveformTexture();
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
