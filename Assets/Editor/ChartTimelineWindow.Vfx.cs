using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float VfxLaneHeaderHeight = 16f;
    private const float VfxDotSize = 8f;
    private const float VfxEndDotSize = 6f;
    private const float VfxBarThickness = 4f;
    private const float VfxDetailPanelHeight = 64f;
    private const float VfxHitThreshold = 6f;
    private const float VfxRowHeight = 10f;
    private const float VfxLanePaddingY = 3f;
    private const float VfxScrollbarWidth = 12f;
    private const float VfxBeatEpsilon = 0.0001f;

    private static readonly Color ScreenShakeColor =
        new Color(0.85f, 0.5f, 1f);
    private static readonly Color CameraLockColor =
        new Color(0.35f, 0.85f, 0.95f);
    private static readonly Color CameraRotateColor =
        new Color(0.55f, 0.9f, 0.45f);

    private sealed class PositionedVfxEvent
    {
        public StageVfxEvent Event;
        public int Index;
        public bool IsSpan;
        public float StartBeat;
        public float EndBeat;
        public int Row;
        public float X;
        public float EndX;
        public float CenterY;
        public Rect DotRect;
        public Rect EndDotRect;
    }

    private enum VfxHitPart
    {
        None = 0,
        Start = 1,   // 起点圆点 / 条身：改拍点
        End = 2      // 末端圆点：改时长
    }

    private int selectedVfxIndex = -1;
    private bool vfxDragging;
    private int vfxDragIndex = -1;
    private float vfxDragStartBeat;
    private float vfxDragStartDurationBeats;
    private float vfxDragStartEndBeat;
    private bool vfxDragResizeIsRotate;
    private float vfxDragMouseStartBeat;
    private bool vfxDragResize;
    private bool vfxDragChanged;
    private bool vfxDragRecorded;

    private readonly List<PositionedVfxEvent> positionedVfxEvents =
        new List<PositionedVfxEvent>();
    private float vfxContentHeight;
    private float vfxMaxScrollY;
    [SerializeField] private float vfxScrollY;

    // ---- 数据 ----

    private List<StageVfxEvent> GetVfxEvents()
    {
        return targetPlayer != null ? targetPlayer.VfxEventsEditable : null;
    }

    private void ValidateVfxSelection()
    {
        List<StageVfxEvent> events = GetVfxEvents();
        if (selectedVfxIndex < 0)
            return;

        if (events == null || selectedVfxIndex >= events.Count)
            selectedVfxIndex = -1;
    }

    private void RecordVfxUndo(string name)
    {
        if (targetPlayer != null)
            Undo.RecordObject(targetPlayer, name);
    }

    private void CommitVfxEdit()
    {
        if (targetPlayer == null)
            return;

        EditorUtility.SetDirty(targetPlayer);
        ValidateVfxSelection();
        RequestRepaint();
    }

    /// <summary>
    /// 事件在时间轴上的结束拍。镜头旋转用 rotationDuration（秒）换算成拍长，
    /// 其余类型用 durationBeats；因此 rotationDuration 会改变旋转事件在时间轴上的显示长度。
    /// </summary>
    private float VfxEndBeat(StageVfxEvent e)
    {
        if (e == null)
            return 0f;

        if (e.kind == StageVfxEventKind.CameraRotate)
        {
            if (targetPlayer != null && targetPlayer.BpmTimeline != null)
            {
                float startSeconds = targetPlayer.BpmTimeline.BeatToSeconds(e.beat);
                return targetPlayer.BpmTimeline.SecondsToBeat(
                    startSeconds + Mathf.Max(0f, e.rotationDuration));
            }
            return e.beat;
        }

        return e.beat + Mathf.Max(0f, e.durationBeats);
    }

    // ---- 绘制 ----

    private void DrawVfxLane(Rect rect, List<StageVfxEvent> events)
    {
        EditorGUI.DrawRect(rect, new Color(0.13f, 0.12f, 0.16f));
        DrawVfxLegend(new Rect(rect.x, rect.y, rect.width, VfxLaneHeaderHeight));
        EditorGUI.DrawRect(
            new Rect(rect.x, rect.y + VfxLaneHeaderHeight - 1, rect.width, 1),
            new Color(0.3f, 0.3f, 0.3f));

        BuildVfxLayout(rect, events);

        Rect content = VfxContentRect(rect);

        // 先画时长条身。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (!p.IsSpan || !IsVfxEventVisible(p, content))
                continue;

            Color c = ColorForVfxKind(p.Event.kind);
            Color bar = new Color(c.r, c.g, c.b, 0.35f);
            float left = Mathf.Min(p.X, p.EndX);
            float right = Mathf.Max(p.X, p.EndX);
            Rect barRect = new Rect(
                left,
                p.CenterY - VfxBarThickness * 0.5f,
                right - left,
                VfxBarThickness);
            EditorGUI.DrawRect(barRect, bar);
            GUI.Label(barRect, new GUIContent(string.Empty, VfxTooltip(p.Event)));
        }

        // 再画点（起点 + 区间末端）。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (!IsVfxEventVisible(p, content))
                continue;

            Color c = ColorForVfxKind(p.Event.kind);
            string tooltip = VfxTooltip(p.Event);
            DrawDot(p.DotRect, c);
            GUI.Label(p.DotRect, new GUIContent(string.Empty, tooltip));

            if (p.IsSpan)
            {
                DrawDot(p.EndDotRect, c);
                GUI.Label(p.EndDotRect, new GUIContent(string.Empty, tooltip));
            }
        }

        // 选中高亮。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (p.Index != selectedVfxIndex || !IsVfxEventVisible(p, content))
                continue;

            if (p.IsSpan)
            {
                float left = Mathf.Min(p.X, p.EndX);
                float right = Mathf.Max(p.X, p.EndX);
                DrawSelectionOutline(new Rect(
                    left - 2f,
                    p.CenterY - VfxDotSize - 2f,
                    right - left + 4f,
                    VfxDotSize * 2f + 4f));
            }
            else
            {
                DrawSelectionOutline(p.DotRect);
            }
        }

        DrawVfxScrollbar(rect);
    }

    private Rect VfxContentRect(Rect laneRect)
    {
        return new Rect(
            laneRect.x,
            laneRect.y + VfxLaneHeaderHeight,
            laneRect.width - VfxScrollbarWidth,
            laneRect.height - VfxLaneHeaderHeight);
    }

    private void BuildVfxLayout(Rect laneRect, List<StageVfxEvent> events)
    {
        positionedVfxEvents.Clear();
        if (events == null || events.Count == 0)
        {
            vfxContentHeight = 0f;
            vfxMaxScrollY = 0f;
            vfxScrollY = 0f;
            return;
        }

        Rect content = VfxContentRect(laneRect);

        var spans = new List<PositionedVfxEvent>();
        var dots = new List<PositionedVfxEvent>();
        for (int i = 0; i < events.Count; i++)
        {
            StageVfxEvent e = events[i];
            if (e == null)
                continue;

            var p = new PositionedVfxEvent
            {
                Event = e,
                Index = i,
                StartBeat = e.beat,
                EndBeat = VfxEndBeat(e)
            };
            p.IsSpan = p.EndBeat - p.StartBeat > VfxBeatEpsilon;
            positionedVfxEvents.Add(p);
            if (p.IsSpan)
                spans.Add(p);
            else
                dots.Add(p);
        }

        // 区间：贪婪区间着色，重叠的才分到不同行；不重叠可共用一行。
        spans.Sort((a, b) => a.StartBeat.CompareTo(b.StartBeat));
        var spanRowEnds = new List<float>();
        foreach (PositionedVfxEvent span in spans)
        {
            int row = 0;
            while (row < spanRowEnds.Count && spanRowEnds[row] > span.StartBeat)
                row++;

            if (row == spanRowEnds.Count)
                spanRowEnds.Add(span.EndBeat);
            else
                spanRowEnds[row] = span.EndBeat;

            span.Row = row;
        }
        int spanRowCount = spanRowEnds.Count;

        // 点：按 beat 分组，同一 beat 从区间行之后开始纵向堆叠。
        dots.Sort((a, b) => a.StartBeat.CompareTo(b.StartBeat));
        int maxDotGroupSize = 0;
        int idx = 0;
        while (idx < dots.Count)
        {
            float groupBeat = dots[idx].StartBeat;
            int j = idx;
            while (j < dots.Count &&
                   Mathf.Abs(dots[j].StartBeat - groupBeat) <= VfxBeatEpsilon)
            {
                j++;
            }

            int groupCount = j - idx;
            if (groupCount > maxDotGroupSize)
                maxDotGroupSize = groupCount;

            for (int k = 0; k < groupCount; k++)
                dots[idx + k].Row = spanRowCount + k;

            idx = j;
        }

        int totalRows = Mathf.Max(1, spanRowCount + maxDotGroupSize);
        float viewportHeight = content.height;
        vfxContentHeight = VfxLanePaddingY * 2f + totalRows * VfxRowHeight;
        vfxMaxScrollY = Mathf.Max(0f, vfxContentHeight - viewportHeight);
        vfxScrollY = Mathf.Clamp(vfxScrollY, 0f, vfxMaxScrollY);

        // 回填屏幕坐标。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            p.X = content.x + (p.StartBeat - scrollBeat) * pixelsPerBeat;
            p.EndX = p.IsSpan
                ? content.x + (p.EndBeat - scrollBeat) * pixelsPerBeat
                : p.X;
            p.CenterY = content.y + VfxLanePaddingY - vfxScrollY +
                p.Row * VfxRowHeight + VfxRowHeight * 0.5f;
            p.DotRect = new Rect(
                p.X - VfxDotSize * 0.5f,
                p.CenterY - VfxDotSize * 0.5f,
                VfxDotSize,
                VfxDotSize);
            p.EndDotRect = p.IsSpan
                ? new Rect(
                    p.EndX - VfxEndDotSize * 0.5f,
                    p.CenterY - VfxEndDotSize * 0.5f,
                    VfxEndDotSize,
                    VfxEndDotSize)
                : p.DotRect;
        }
    }

    private static bool IsVfxEventVisible(PositionedVfxEvent p, Rect content)
    {
        float verticalMargin = VfxDotSize;
        if (p.CenterY < content.y - verticalMargin ||
            p.CenterY > content.yMax + verticalMargin)
        {
            return false;
        }

        float left = Mathf.Min(p.X, p.EndX);
        float right = Mathf.Max(p.X, p.EndX);
        return right >= content.x - 20f && left <= content.xMax + 20f;
    }

    private void DrawVfxScrollbar(Rect laneRect)
    {
        if (vfxContentHeight <= 0f || vfxMaxScrollY <= 0f)
            return;

        Rect content = VfxContentRect(laneRect);
        Rect track = new Rect(
            laneRect.xMax - VfxScrollbarWidth,
            content.y,
            VfxScrollbarWidth,
            content.height);

        EditorGUI.DrawRect(track, new Color(0.09f, 0.09f, 0.09f));

        float ratio = content.height / vfxContentHeight;
        float thumbHeight = Mathf.Max(12f, content.height * ratio);
        float thumbTravel = Mathf.Max(0f, content.height - thumbHeight);
        float thumbY = track.y +
            thumbTravel * (vfxScrollY / vfxMaxScrollY);
        EditorGUI.DrawRect(
            new Rect(track.x + 1f, thumbY, track.width - 2f, thumbHeight),
            new Color(0.42f, 0.42f, 0.45f));
    }

    private void DrawVfxLegend(Rect header)
    {
        DrawLegendItem(4f, header.y + 2f, ScreenShakeColor, "屏幕震动", 72f);
        DrawLegendItem(80f, header.y + 2f, CameraLockColor, "镜头锁定", 72f);
        DrawLegendItem(156f, header.y + 2f, CameraRotateColor, "镜头旋转", 72f);
        GUI.Label(
            new Rect(232f, header.y + 2f, header.width - 236f, 14f),
            "右键添加震动/锁定/旋转 · S 播放头加震动 · 拖起点改拍点 · 拖末端改时长 · Delete 删除",
            EditorStyles.miniLabel);
    }

    private void DrawVfxDetailPanel(Rect rect)
    {
        if (rect.height <= 0f)
            return;

        EditorGUI.DrawRect(rect, new Color(0.16f, 0.16f, 0.19f));
        EditorGUI.DrawRect(
            new Rect(rect.x, rect.y, rect.width, 1),
            new Color(0.35f, 0.35f, 0.35f));

        List<StageVfxEvent> events = GetVfxEvents();
        if (events == null ||
            selectedVfxIndex < 0 ||
            selectedVfxIndex >= events.Count)
        {
            return;
        }

        StageVfxEvent e = events[selectedVfxIndex];
        if (e == null)
            return;

        const float fieldWidth = 90f;
        const float gap = 8f;
        const float left = 8f;
        const float row1Y = 6f;
        const float row2Y = row1Y + 18f + 4f;

        float previousLabelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 42f;

        EditorGUI.BeginChangeCheck();

        float newBeat = e.beat;
        float newDuration = e.durationBeats;
        float newValueA = 0f;
        float newValueB = 0f;
        float newValueC = 0f;
        float newValueD = 0f;
        bool newCounterClockwise = e.counterClockwise;

        // 第一行：拍点 + 随类型而变的字段。
        float x = rect.x + left;
        newBeat = EditorGUI.FloatField(
            new Rect(x, rect.y + row1Y, fieldWidth, 18f), "拍点", e.beat);
        x += fieldWidth + gap;

        switch (e.kind)
        {
            case StageVfxEventKind.ScreenShake:
                newDuration = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "时长拍", e.durationBeats);
                x += fieldWidth + gap;
                newValueA = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "强度", e.strength);
                x += fieldWidth + gap;
                newValueB = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "频率", e.frequency);
                break;

            case StageVfxEventKind.CameraLock:
                newDuration = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "时长拍", e.durationBeats);
                x += fieldWidth + gap;
                newValueA = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "X", e.positionX);
                x += fieldWidth + gap;
                newValueB = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "Y", e.positionY);

                // 第二行：进入/离开时间（秒）。
                x = rect.x + left;
                newValueC = EditorGUI.FloatField(
                    new Rect(x, rect.y + row2Y, fieldWidth, 18f), "进入", e.enterSeconds);
                x += fieldWidth + gap;
                newValueD = EditorGUI.FloatField(
                    new Rect(x, rect.y + row2Y, fieldWidth, 18f), "离开", e.leaveSeconds);
                break;

            case StageVfxEventKind.CameraRotate:
                newValueA = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "旋转到", e.rotationAngle);
                x += fieldWidth + gap;
                newCounterClockwise = EditorGUI.Toggle(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f),
                    new GUIContent("逆时针", "勾选为逆时针旋转，取消勾选为顺时针旋转"),
                    e.counterClockwise);
                x += fieldWidth + gap;
                newValueB = EditorGUI.FloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "时长秒", e.rotationDuration);
                break;
        }

        EditorGUIUtility.labelWidth = previousLabelWidth;

        if (EditorGUI.EndChangeCheck())
        {
            RecordVfxUndo("Edit VFX Event");
            e.beat = Mathf.Max(0f, newBeat);
            switch (e.kind)
            {
                case StageVfxEventKind.ScreenShake:
                    e.durationBeats = Mathf.Max(0f, newDuration);
                    e.strength = Mathf.Max(0f, newValueA);
                    e.frequency = Mathf.Max(0f, newValueB);
                    break;

                case StageVfxEventKind.CameraLock:
                    e.durationBeats = Mathf.Max(0f, newDuration);
                    e.positionX = newValueA;
                    e.positionY = newValueB;
                    e.enterSeconds = Mathf.Max(0f, newValueC);
                    e.leaveSeconds = Mathf.Max(0f, newValueD);
                    break;

                case StageVfxEventKind.CameraRotate:
                    e.rotationAngle = newValueA;
                    e.counterClockwise = newCounterClockwise;
                    e.rotationDuration = Mathf.Max(0f, newValueB);
                    break;
            }
            CommitVfxEdit();
            SyncVfxToTemplate(e);
        }
    }

    private static Color ColorForVfxKind(StageVfxEventKind kind)
    {
        switch (kind)
        {
            case StageVfxEventKind.ScreenShake:
                return ScreenShakeColor;
            case StageVfxEventKind.CameraLock:
                return CameraLockColor;
            case StageVfxEventKind.CameraRotate:
                return CameraRotateColor;
            default:
                return Color.white;
        }
    }

    private static string VfxTooltip(StageVfxEvent e)
    {
        if (e.kind == StageVfxEventKind.ScreenShake)
        {
            return $"屏幕震动 · beat {e.beat:0.###} → {e.beat + e.durationBeats:0.###} · " +
                   $"强度 {e.strength:0.##} · 频率 {e.frequency:0.##}";
        }

        if (e.kind == StageVfxEventKind.CameraLock)
        {
            return $"镜头锁定 · beat {e.beat:0.###} → {e.beat + e.durationBeats:0.###} · " +
                   $"X {e.positionX:0.##} · Y {e.positionY:0.##} · " +
                   $"进入 {e.enterSeconds:0.##}s · 离开 {e.leaveSeconds:0.##}s";
        }

        if (e.kind == StageVfxEventKind.CameraRotate)
        {
            return $"镜头旋转 · beat {e.beat:0.###} · 旋转到 {e.rotationAngle:0.##}° · " +
                   $"{(e.counterClockwise ? "逆时针" : "顺时针")} · 时长 {e.rotationDuration:0.##}s";
        }

        return $"视效 · beat {e.beat:0.###}";
    }

    // ---- 交互 ----

    private void HandleVfxInput(Rect rect)
    {
        Event e = Event.current;
        List<StageVfxEvent> events = GetVfxEvents();

        Rect scrollArea = VfxContentRect(rect);

        // 滚轮：默认横向滚动时间轴、ctrl 缩放，shift 上下滚动多列内容。
        if (e.type == EventType.ScrollWheel && rect.Contains(e.mousePosition))
        {
            if (e.shift && !(e.control || e.command) &&
                scrollArea.Contains(e.mousePosition))
            {
                ScrollVfxVertically(e.delta.y * 40f);
                e.Use();
                RequestRepaint();
                return;
            }

            if (HandleTimelineWheel(e, rect))
                return;
        }

        bool rightClick =
            e.type == EventType.ContextClick ||
            (e.type == EventType.MouseDown && e.button == 1);

        if (rightClick && rect.Contains(e.mousePosition))
        {
            ShowVfxContextMenu(rect, events, e.mousePosition);
            e.Use();
            return;
        }

        if (e.type == EventType.MouseDown &&
            e.button == 0 &&
            scrollArea.Contains(e.mousePosition))
        {
            TryHitVfxEvent(
                events,
                e.mousePosition,
                rect,
                out int hit,
                out VfxHitPart part);
            if (hit >= 0)
            {
                selectedVfxIndex = hit;
                selectedBpmSegmentIndex = -1;
                BeginVfxDrag(e, rect, events, part);
            }
            else
            {
                selectedVfxIndex = -1;
            }

            e.Use();
            RequestRepaint();
            return;
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && vfxDragging)
        {
            UpdateVfxDrag(e, rect, events);
            e.Use();
            RequestRepaint();
            return;
        }

        if (e.type == EventType.MouseUp && e.button == 0 && vfxDragging)
        {
            EndVfxDrag();
            e.Use();
            RequestRepaint();
            return;
        }
    }

    private void ScrollVfxVertically(float delta)
    {
        vfxScrollY = Mathf.Clamp(vfxScrollY + delta, 0f, vfxMaxScrollY);
    }

    private void ShowVfxContextMenu(
        Rect rect,
        List<StageVfxEvent> events,
        Vector2 mouse)
    {
        float beat = ScreenXToBeatVfx(mouse.x, rect);
        if (snap > 0f)
            beat = Mathf.Round(beat / snap) * snap;
        beat = Mathf.Max(0f, beat);

        TryHitVfxEvent(events, mouse, rect, out int hit, out VfxHitPart _);

        var menu = new GenericMenu();
        if (hit >= 0)
        {
            StageVfxEvent hitEvent = events[hit];
            string kindName = hitEvent != null ? VfxKindName(hitEvent.kind) : "视效";
            menu.AddItem(
                new GUIContent($"删除{kindName}事件 (beat {events[hit].beat:0.###})"),
                false,
                () => DeleteVfxEventAt(hit));
            menu.AddSeparator(string.Empty);
        }

        menu.AddItem(
            new GUIContent($"添加屏幕震动事件 (beat {beat:0.###})"),
            false,
            () => AddVfxEventAt(beat, StageVfxEventKind.ScreenShake));
        menu.AddItem(
            new GUIContent($"添加镜头锁定事件 (beat {beat:0.###})"),
            false,
            () => AddVfxEventAt(beat, StageVfxEventKind.CameraLock));
        menu.AddItem(
            new GUIContent($"添加镜头旋转事件 (beat {beat:0.###})"),
            false,
            () => AddVfxEventAt(beat, StageVfxEventKind.CameraRotate));
        menu.ShowAsContext();
    }

    private static string VfxKindName(StageVfxEventKind kind)
    {
        switch (kind)
        {
            case StageVfxEventKind.ScreenShake:
                return "屏幕震动";
            case StageVfxEventKind.CameraLock:
                return "镜头锁定";
            case StageVfxEventKind.CameraRotate:
                return "镜头旋转";
            default:
                return "视效";
        }
    }

    private void AddVfxEventAtPlayhead()
    {
        if (targetPlayer == null)
            return;

        float beat = Mathf.Max(0f, playheadBeat);
        if (snap > 0f)
            beat = Mathf.Round(beat / snap) * snap;

        AddVfxEventAt(beat, StageVfxEventKind.ScreenShake);
    }

    private void AddVfxEventAt(float beat, StageVfxEventKind kind)
    {
        if (targetPlayer == null)
            return;

        RecordVfxUndo("Add VFX Event");
        var e = new StageVfxEvent
        {
            beat = beat,
            kind = kind
        };
        // 镜头旋转事件不使用 durationBeats（其时间轴显示长度由 rotationDuration 决定），置 0。
        if (kind == StageVfxEventKind.CameraRotate)
            e.durationBeats = 0f;
        targetPlayer.VfxEventsEditable.Add(e);
        selectedVfxIndex = targetPlayer.VfxEventsEditable.Count - 1;
        CommitVfxEdit();
    }

    private void DeleteVfxEventAt(int index)
    {
        List<StageVfxEvent> events = GetVfxEvents();
        if (events == null || index < 0 || index >= events.Count)
            return;

        StageVfxEvent deleted = events[index];

        RecordVfxUndo("Delete VFX Event");
        events.RemoveAt(index);
        if (selectedVfxIndex == index)
            selectedVfxIndex = -1;
        else if (selectedVfxIndex > index)
            selectedVfxIndex--;

        CommitVfxEdit();

        if (deleted != null && !string.IsNullOrEmpty(deleted.segmentTemplateId))
            HandleDeletedSegmentVfx(deleted);
    }

    private void DeleteSelectedVfxEvent()
    {
        if (selectedVfxIndex >= 0)
            DeleteVfxEventAt(selectedVfxIndex);
    }

    private void TryHitVfxEvent(
        List<StageVfxEvent> events,
        Vector2 mouse,
        Rect rect,
        out int index,
        out VfxHitPart part)
    {
        index = -1;
        part = VfxHitPart.None;
        if (events == null)
            return;

        Rect content = VfxContentRect(rect);

        // 条身优先命中（拖条身 = 改拍点）。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (!p.IsSpan || !IsVfxEventVisible(p, content))
                continue;

            Rect bar = new Rect(
                Mathf.Min(p.X, p.EndX),
                p.CenterY - VfxBarThickness * 0.5f - 2f,
                Mathf.Abs(p.EndX - p.X),
                VfxBarThickness + 4f);
            if (bar.Contains(mouse))
            {
                index = p.Index;
                part = VfxHitPart.Start;
                return;
            }
        }

        // 圆点：末端优先（改时长），起点其次（改拍点）。
        PositionedVfxEvent best = null;
        float bestDistance = VfxHitThreshold;
        VfxHitPart bestPart = VfxHitPart.None;
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (!IsVfxEventVisible(p, content))
                continue;

            if (p.IsSpan)
            {
                float endDistance = DistanceToRect(mouse, p.EndDotRect);
                if (endDistance < bestDistance)
                {
                    bestDistance = endDistance;
                    best = p;
                    bestPart = VfxHitPart.End;
                }
            }

            float startDistance = DistanceToRect(mouse, p.DotRect);
            if (startDistance <= bestDistance)
            {
                bestDistance = startDistance;
                best = p;
                bestPart = VfxHitPart.Start;
            }
        }

        if (best != null)
        {
            index = best.Index;
            part = bestPart;
        }
    }

    private float ScreenXToBeatVfx(float screenX, Rect rect) =>
        scrollBeat + (screenX - rect.x) / pixelsPerBeat;

    private void BeginVfxDrag(
        Event e,
        Rect rect,
        List<StageVfxEvent> events,
        VfxHitPart part)
    {
        if (selectedVfxIndex < 0 ||
            events == null ||
            selectedVfxIndex >= events.Count)
        {
            return;
        }

        StageVfxEvent evt = events[selectedVfxIndex];
        vfxDragging = true;
        vfxDragChanged = false;
        vfxDragRecorded = false;
        vfxDragIndex = selectedVfxIndex;
        vfxDragResize = part == VfxHitPart.End;
        vfxDragResizeIsRotate = evt.kind == StageVfxEventKind.CameraRotate;
        vfxDragStartBeat = evt.beat;
        vfxDragStartDurationBeats = evt.durationBeats;
        vfxDragStartEndBeat = VfxEndBeat(evt);
        vfxDragMouseStartBeat = ScreenXToBeatVfx(e.mousePosition.x, rect);
    }

    private void UpdateVfxDrag(Event e, Rect rect, List<StageVfxEvent> events)
    {
        if (!vfxDragging ||
            events == null ||
            vfxDragIndex < 0 ||
            vfxDragIndex >= events.Count)
        {
            return;
        }

        StageVfxEvent evt = events[vfxDragIndex];
        float mouseBeat = ScreenXToBeatVfx(e.mousePosition.x, rect);
        float delta = mouseBeat - vfxDragMouseStartBeat;

        float newBeat = evt.beat;
        float newDurationBeats = evt.durationBeats;
        float newRotationDuration = evt.rotationDuration;

        if (vfxDragResize)
        {
            if (!(e.control || e.command) && snap > 0f)
                delta = Mathf.Round(delta / snap) * snap;

            if (vfxDragResizeIsRotate)
            {
                // 旋转事件按「结束拍」反推 rotationDuration（秒）。
                float newEndBeat = Mathf.Max(vfxDragStartBeat, vfxDragStartEndBeat + delta);
                float startSeconds = targetPlayer.BpmTimeline.BeatToSeconds(vfxDragStartBeat);
                newRotationDuration = Mathf.Max(
                    0f,
                    targetPlayer.BpmTimeline.BeatToSeconds(newEndBeat) - startSeconds);
            }
            else
            {
                newDurationBeats = Mathf.Max(0f, vfxDragStartDurationBeats + delta);
            }
        }
        else
        {
            newBeat = vfxDragStartBeat + delta;
            if (!(e.control || e.command) && snap > 0f)
                newBeat = Mathf.Round(newBeat / snap) * snap;
            newBeat = Mathf.Max(0f, newBeat);
        }

        bool changed =
            !Mathf.Approximately(evt.beat, newBeat) ||
            !Mathf.Approximately(evt.durationBeats, newDurationBeats) ||
            !Mathf.Approximately(evt.rotationDuration, newRotationDuration);
        if (!changed)
            return;

        if (!vfxDragRecorded)
        {
            RecordVfxUndo(vfxDragResize ? "Resize VFX Event" : "Move VFX Event");
            vfxDragRecorded = true;
        }

        evt.beat = newBeat;
        evt.durationBeats = newDurationBeats;
        evt.rotationDuration = newRotationDuration;
        vfxDragChanged = true;
    }

    private void EndVfxDrag()
    {
        vfxDragging = false;

        StageVfxEvent edited = null;
        if (vfxDragChanged && vfxDragIndex >= 0)
        {
            List<StageVfxEvent> events = GetVfxEvents();
            if (events != null && vfxDragIndex < events.Count)
                edited = events[vfxDragIndex];
        }

        vfxDragIndex = -1;

        if (vfxDragChanged)
        {
            CommitVfxEdit();
            if (edited != null)
                SyncVfxToTemplate(edited);
        }
        else
        {
            RequestRepaint();
        }
    }
}
