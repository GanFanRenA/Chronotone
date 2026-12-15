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
    private static readonly Color CameraZoomColor =
        new Color(1f, 0.75f, 0.3f);

    private sealed class PositionedVfxEvent
    {
        public StageVfxEvent Event;
        public int Index;
        public bool IsSpan;
        public float StartBeat;
        public float EndBeat;
        public float EnterStartBeat;
        public float LeaveEndBeat;
        public int Row;
        public float X;
        public float EndX;
        public float EnterX;
        public float LeaveEndX;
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

    private readonly List<StageVfxEvent> vfxSelection =
        new List<StageVfxEvent>();
    private readonly HashSet<StageVfxEvent> vfxSelectionLookup =
        new HashSet<StageVfxEvent>();
    private readonly List<StageVfxEvent> vfxBoxBase =
        new List<StageVfxEvent>();

    private bool vfxBoxPending;
    private bool vfxBoxSelecting;
    private Vector2 vfxBoxStart;
    private Vector2 vfxBoxCurrent;

    private bool vfxDragging;
    private StageVfxEvent vfxDragEvent;
    private float vfxDragStartBeat;
    private float vfxDragStartDurationBeats;
    private float vfxDragStartEndBeat;
    private bool vfxDragResizeIsRotate;
    private float vfxDragMouseStartBeat;
    private float vfxDragMinBeat;
    private bool vfxDragResize;
    private bool vfxDragChanged;
    private bool vfxDragRecorded;
    private readonly List<VfxDragTarget> vfxDragTargets =
        new List<VfxDragTarget>();

    private sealed class VfxDragTarget
    {
        public StageVfxEvent Event;
        public float StartBeat;
    }

    private Rect vfxLaneRect;
    private readonly List<PositionedVfxEvent> positionedVfxEvents =
        new List<PositionedVfxEvent>();
    private float vfxContentHeight;
    private float vfxMaxScrollY;
    [SerializeField] private float vfxScrollY;
    [SerializeField] private List<VfxClipboardEntry> clipboardVfx =
        new List<VfxClipboardEntry>();
    [SerializeField] private bool clipboardHoldsVfx;

    // ---- 数据 ----

    private List<StageVfxEvent> GetVfxEvents()
    {
        return targetPlayer != null ? targetPlayer.VfxEventsEditable : null;
    }

    private void ValidateVfxSelection()
    {
        List<StageVfxEvent> events = GetVfxEvents();
        int removed = 0;
        for (int i = vfxSelection.Count - 1; i >= 0; i--)
        {
            StageVfxEvent selected = vfxSelection[i];
            if (selected == null || events == null || !events.Contains(selected))
            {
                vfxSelection.RemoveAt(i);
                removed++;
            }
        }

        if (removed > 0)
            RebuildVfxSelectionLookup();
    }

    private bool HasSelectedVfx => vfxSelection.Count > 0;

    private bool IsVfxSelected(StageVfxEvent e) =>
        e != null && vfxSelectionLookup.Contains(e);

    private void AddVfxSelection(StageVfxEvent e)
    {
        if (e == null || !vfxSelectionLookup.Add(e))
            return;

        vfxSelection.Add(e);
    }

    private void RemoveVfxSelection(StageVfxEvent e)
    {
        if (e == null || !vfxSelectionLookup.Remove(e))
            return;

        vfxSelection.Remove(e);
    }

    private void ToggleVfxSelection(StageVfxEvent e)
    {
        if (IsVfxSelected(e))
            RemoveVfxSelection(e);
        else
            AddVfxSelection(e);
    }

    private void ClearVfxSelection()
    {
        vfxSelection.Clear();
        vfxSelectionLookup.Clear();
    }

    private void ReplaceVfxSelection(IEnumerable<StageVfxEvent> events)
    {
        ClearVfxSelection();
        if (events == null)
            return;

        foreach (StageVfxEvent e in events)
            AddVfxSelection(e);
    }

    private void RebuildVfxSelectionLookup()
    {
        vfxSelectionLookup.Clear();
        foreach (StageVfxEvent e in vfxSelection)
            if (e != null) vfxSelectionLookup.Add(e);
    }

    /// <summary>选中视效事件后清空节点选中，避免 Delete / Ctrl+C 优先级误判。</summary>
    private void ClearNodeSelectionForVfx()
    {
        if (selection.Count == 0)
            return;

        ClearSelection();
        SyncSelectionToUnity();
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

        // 镜头锁定的时长条只表示「实际锁定（保持）」，缓入缓出另画延伸段。
        if (e.kind == StageVfxEventKind.CameraLock)
            return CameraLockHoldEndBeat(e);

        return e.beat + Mathf.Max(0f, e.durationBeats);
    }

    /// <summary>镜头锁定「实际锁定（保持）」开始的拍点：触发 beat + 缓入时长。</summary>
    private float CameraLockHoldStartBeat(StageVfxEvent e)
    {
        if (targetPlayer == null || targetPlayer.BpmTimeline == null)
            return e.beat;
        float start = targetPlayer.BpmTimeline.BeatToSeconds(e.beat);
        return targetPlayer.BpmTimeline.SecondsToBeat(
            start + Mathf.Max(0f, e.enterSeconds));
    }

    /// <summary>镜头锁定「实际锁定（保持）」结束的拍点。</summary>
    private float CameraLockHoldEndBeat(StageVfxEvent e)
    {
        return CameraLockHoldStartBeat(e) + Mathf.Max(0f, e.durationBeats);
    }

    /// <summary>镜头锁定「缓出」结束的拍点（用于时间轴延伸段显示）。</summary>
    private float CameraLockLeaveEndBeat(StageVfxEvent e)
    {
        if (targetPlayer == null || targetPlayer.BpmTimeline == null)
            return CameraLockHoldEndBeat(e);
        float holdEnd = targetPlayer.BpmTimeline.BeatToSeconds(
            CameraLockHoldEndBeat(e));
        return targetPlayer.BpmTimeline.SecondsToBeat(
            holdEnd + Mathf.Max(0f, e.leaveSeconds));
    }

    // ---- 绘制 ----

    private void DrawVfxLane(Rect rect, List<StageVfxEvent> events)
    {
        vfxLaneRect = rect;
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

        // 镜头锁定的缓入/缓出延伸段（浅色，表示不占 duration 的部分）。
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (!IsVfxEventVisible(p, content))
                continue;

            Color c = ColorForVfxKind(p.Event.kind);
            Color ext = new Color(c.r, c.g, c.b, 0.16f);
            float barY = p.CenterY - VfxBarThickness * 0.5f;

            if (p.EnterX < p.X - 0.5f)
            {
                EditorGUI.DrawRect(
                    new Rect(p.EnterX, barY, p.X - p.EnterX, VfxBarThickness),
                    ext);
            }

            if (p.LeaveEndX > p.EndX + 0.5f)
            {
                EditorGUI.DrawRect(
                    new Rect(p.EndX, barY, p.LeaveEndX - p.EndX, VfxBarThickness),
                    ext);
            }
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
            if (!IsVfxSelected(p.Event) || !IsVfxEventVisible(p, content))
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
        DrawVfxBoxSelection();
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

            bool isCameraLock = e.kind == StageVfxEventKind.CameraLock;
            var p = new PositionedVfxEvent
            {
                Event = e,
                Index = i,
                StartBeat = isCameraLock ? CameraLockHoldStartBeat(e) : e.beat,
                EndBeat = VfxEndBeat(e),
                EnterStartBeat = e.beat,
                LeaveEndBeat = isCameraLock
                    ? CameraLockLeaveEndBeat(e)
                    : VfxEndBeat(e)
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
            p.EnterX = content.x + (p.EnterStartBeat - scrollBeat) * pixelsPerBeat;
            p.LeaveEndX = content.x + (p.LeaveEndBeat - scrollBeat) * pixelsPerBeat;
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
        DrawLegendItem(232f, header.y + 2f, CameraZoomColor, "镜头缩放", 72f);
        GUI.Label(
            new Rect(308f, header.y + 2f, header.width - 312f, 14f),
            "右键添加事件 · S 播放头加震动 · 拖起点改拍点 / 拖末端改时长 · 空白处拖拽框选(可多选) · Ctrl+C/V 复制粘贴 · Del 删除",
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

        ValidateVfxSelection();
        if (!HasSelectedVfx)
            return;

        StageVfxEvent e = vfxSelection[0];
        if (e == null)
            return;

        bool multiple = vfxSelection.Count > 1;
        if (multiple)
        {
            GUI.Label(
                new Rect(rect.xMax - 244f, rect.y + 6f, 236f, 18f),
                $"已选 {vfxSelection.Count} 个事件（字段不可编辑）",
                EditorStyles.boldLabel);
        }

        const float fieldWidth = 90f;
        const float gap = 8f;
        const float left = 8f;
        const float row1Y = 6f;
        const float row2Y = row1Y + 18f + 4f;

        float previousLabelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 42f;

        EditorGUI.BeginChangeCheck();
        EditorGUI.BeginDisabledGroup(multiple);

        float newBeat = e.beat;
        float newDuration = e.durationBeats;
        float newValueA = 0f;
        float newValueB = 0f;
        float newValueC = 0f;
        float newValueD = 0f;
        bool newCounterClockwise = e.counterClockwise;

        // 第一行：拍点 + 随类型而变的字段。
        float x = rect.x + left;
        newBeat = EditorGUI.DelayedFloatField(
            new Rect(x, rect.y + row1Y, fieldWidth, 18f), "拍点", e.beat);
        x += fieldWidth + gap;

        switch (e.kind)
        {
            case StageVfxEventKind.ScreenShake:
                newDuration = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "时长拍", e.durationBeats);
                x += fieldWidth + gap;
                newValueA = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "强度", e.strength);
                x += fieldWidth + gap;
                newValueB = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "频率", e.frequency);
                break;

            case StageVfxEventKind.CameraLock:
                newDuration = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "保持拍", e.durationBeats);
                x += fieldWidth + gap;
                newValueA = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "X", e.positionX);
                x += fieldWidth + gap;
                newValueB = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "Y", e.positionY);

                // 第二行：进入/离开时间（秒）。
                x = rect.x + left;
                newValueC = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row2Y, fieldWidth, 18f), "进入", e.enterSeconds);
                x += fieldWidth + gap;
                newValueD = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row2Y, fieldWidth, 18f), "离开", e.leaveSeconds);
                break;

            case StageVfxEventKind.CameraRotate:
                newValueA = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "旋转到", e.rotationAngle);
                x += fieldWidth + gap;
                newCounterClockwise = EditorGUI.Toggle(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f),
                    new GUIContent("逆时针", "勾选为逆时针旋转，取消勾选为顺时针旋转"),
                    e.counterClockwise);
                x += fieldWidth + gap;
                newValueB = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f), "时长秒", e.rotationDuration);
                break;

            case StageVfxEventKind.CameraZoom:
                newValueA = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f),
                    new GUIContent("尺寸", "正交相机尺寸 orthographicSize，数值越大视野越大"),
                    e.orthographicSize);
                x += fieldWidth + gap;
                newDuration = EditorGUI.DelayedFloatField(
                    new Rect(x, rect.y + row1Y, fieldWidth, 18f),
                    new GUIContent("时长拍", "从当前尺寸过渡到目标尺寸所用的拍数"),
                    e.durationBeats);
                break;
        }

        EditorGUIUtility.labelWidth = previousLabelWidth;
        EditorGUI.EndDisabledGroup();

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

                case StageVfxEventKind.CameraZoom:
                    e.orthographicSize = Mathf.Max(0.01f, newValueA);
                    e.durationBeats = Mathf.Max(0f, newDuration);
                    break;
            }
            CommitVfxEdit();
            // 修改完成后自动关闭详情面板，不再占用空间。
            ClearVfxSelection();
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
            case StageVfxEventKind.CameraZoom:
                return CameraZoomColor;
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
            return $"镜头锁定 · beat {e.beat:0.###} · 保持 {e.durationBeats:0.###} 拍 · " +
                   $"X {e.positionX:0.##} · Y {e.positionY:0.##} · " +
                   $"进入 {e.enterSeconds:0.##}s · 离开 {e.leaveSeconds:0.##}s";
        }

        if (e.kind == StageVfxEventKind.CameraRotate)
        {
            return $"镜头旋转 · beat {e.beat:0.###} · 旋转到 {e.rotationAngle:0.##}° · " +
                   $"{(e.counterClockwise ? "逆时针" : "顺时针")} · 时长 {e.rotationDuration:0.##}s";
        }

        if (e.kind == StageVfxEventKind.CameraZoom)
        {
            return $"镜头缩放 · beat {e.beat:0.###} → {e.beat + e.durationBeats:0.###} · " +
                   $"orthographicSize {e.orthographicSize:0.##} · 时长 {e.durationBeats:0.##} 拍";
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
            bool ctrl = e.control || e.command;
            TryHitVfxEvent(
                events,
                e.mousePosition,
                rect,
                out int hit,
                out VfxHitPart part);
            StageVfxEvent hitEvent =
                events != null && hit >= 0 && hit < events.Count
                    ? events[hit]
                    : null;

            // Ctrl+左键：切换时间轴多选。
            if (ctrl)
            {
                if (hitEvent != null)
                    ToggleVfxSelection(hitEvent);
                e.Use();
                RequestRepaint();
                return;
            }

            ClearNodeSelectionForVfx();
            selectedBpmSegmentIndex = -1;

            if (hitEvent != null)
            {
                // 抓末端圆点 = 改时长，只对单个事件生效；
                // 抓条身 / 起点 = 改拍点，已选中则整组一起移动，否则改选该事件。
                if (part == VfxHitPart.End)
                {
                    ReplaceVfxSelection(new[] { hitEvent });
                }
                else if (e.shift)
                {
                    AddVfxSelection(hitEvent);
                }
                else if (!IsVfxSelected(hitEvent))
                {
                    ReplaceVfxSelection(new[] { hitEvent });
                }

                BeginVfxDrag(e, rect, hitEvent, part);
                e.Use();
                RequestRepaint();
                return;
            }

            // 空白处：准备框选（Shift 保留原选中并追加）。
            vfxBoxPending = true;
            vfxBoxSelecting = false;
            vfxBoxStart = e.mousePosition;
            vfxBoxCurrent = e.mousePosition;
            vfxBoxBase.Clear();
            if (e.shift)
            {
                vfxBoxBase.AddRange(vfxSelection);
            }
            else
            {
                ClearVfxSelection();
            }
            lastEdgeScrollTime = EditorApplication.timeSinceStartup;
            e.Use();
            RequestRepaint();
            return;
        }

        if (e.type == EventType.MouseDrag && e.button == 0)
        {
            if (vfxDragging)
            {
                UpdateVfxDrag(e, rect);
                e.Use();
                RequestRepaint();
                return;
            }

            if (vfxBoxPending)
            {
                if ((e.mousePosition - vfxBoxStart).sqrMagnitude > 16f)
                {
                    if (!vfxBoxSelecting)
                        lastEdgeScrollTime = EditorApplication.timeSinceStartup;
                    vfxBoxSelecting = true;
                }

                if (vfxBoxSelecting)
                {
                    vfxBoxCurrent = e.mousePosition;
                    ApplyVfxBoxSelection();
                    e.Use();
                    RequestRepaint();
                    return;
                }
            }
        }

        if (e.type == EventType.MouseUp && e.button == 0)
        {
            if (vfxDragging)
            {
                EndVfxDrag();
                e.Use();
                RequestRepaint();
                return;
            }

            if (vfxBoxPending)
            {
                if ((e.mousePosition - vfxBoxStart).sqrMagnitude > 16f)
                {
                    vfxBoxSelecting = true;
                    vfxBoxCurrent = e.mousePosition;
                }

                if (vfxBoxSelecting)
                    ApplyVfxBoxSelection();

                vfxBoxPending = false;
                vfxBoxSelecting = false;
                vfxBoxBase.Clear();
                e.Use();
                RequestRepaint();
                return;
            }
        }
    }

    private void ApplyVfxBoxSelection()
    {
        ReplaceVfxSelection(vfxBoxBase);

        Rect box = RectFromCorners(vfxBoxStart, vfxBoxCurrent);
        foreach (PositionedVfxEvent p in positionedVfxEvents)
        {
            if (p.Event == null || !VfxEventIntersectsBox(p, box))
                continue;

            AddVfxSelection(p.Event);
        }
    }

    /// <summary>框选判定：起点圆点 / 末端圆点 / 时长条身 与选框相交即算命中。</summary>
    private static bool VfxEventIntersectsBox(PositionedVfxEvent p, Rect box)
    {
        if (InflateRect(p.DotRect, 2f).Overlaps(box))
            return true;

        if (!p.IsSpan)
            return false;

        if (InflateRect(p.EndDotRect, 2f).Overlaps(box))
            return true;

        float left = Mathf.Min(p.X, p.EndX);
        float right = Mathf.Max(p.X, p.EndX);
        Rect bar = new Rect(
            left,
            p.CenterY - VfxBarThickness * 0.5f - 2f,
            right - left,
            VfxBarThickness + 4f);
        return bar.Overlaps(box);
    }

    private static Rect RectFromCorners(Vector2 a, Vector2 b) =>
        new Rect(
            Mathf.Min(a.x, b.x),
            Mathf.Min(a.y, b.y),
            Mathf.Abs(a.x - b.x),
            Mathf.Abs(a.y - b.y));

    private static Rect InflateRect(Rect rect, float amount) =>
        new Rect(
            rect.x - amount,
            rect.y - amount,
            rect.width + amount * 2f,
            rect.height + amount * 2f);

    private void DrawVfxBoxSelection()
    {
        if (!vfxBoxSelecting)
            return;

        DrawSelectionBox(RectFromCorners(vfxBoxStart, vfxBoxCurrent));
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
            if (IsVfxSelected(hitEvent) && vfxSelection.Count > 1)
            {
                menu.AddItem(
                    new GUIContent($"删除选中的 {vfxSelection.Count} 个事件"),
                    false,
                    DeleteSelectedVfxEvents);
            }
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
        menu.AddItem(
            new GUIContent($"添加镜头缩放事件 (beat {beat:0.###})"),
            false,
            () => AddVfxEventAt(beat, StageVfxEventKind.CameraZoom));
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
            case StageVfxEventKind.CameraZoom:
                return "镜头缩放";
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
        // 缩放事件默认取当前相机尺寸，避免刚添加就改变画面。
        if (kind == StageVfxEventKind.CameraZoom)
            e.orthographicSize = ResolveDefaultZoomSize();
        // 镜头锁定默认坐标 = 该拍上相机的跟随取景中心（标准路径）。
        if (kind == StageVfxEventKind.CameraLock)
        {
            Vector2 followCenter = ResolveCameraFollowCenterAt(beat);
            e.positionX = followCenter.x;
            e.positionY = followCenter.y;
        }
        targetPlayer.VfxEventsEditable.Add(e);
        ClearNodeSelectionForVfx();
        ReplaceVfxSelection(new[] { e });
        selectedBpmSegmentIndex = -1;
        CommitVfxEdit();
    }

    private static float ResolveDefaultZoomSize()
    {
        Unity.Cinemachine.CinemachineCamera camera =
            Object.FindFirstObjectByType<Unity.Cinemachine.CinemachineCamera>();
        if (camera != null && camera.Lens.OrthographicSize > 0.01f)
            return camera.Lens.OrthographicSize;

        return 5f;
    }

    private void DeleteVfxEventAt(int index)
    {
        List<StageVfxEvent> events = GetVfxEvents();
        if (events == null || index < 0 || index >= events.Count)
            return;

        StageVfxEvent deleted = events[index];
        RecordVfxUndo("Delete VFX Event");
        events.RemoveAt(index);
        RemoveVfxSelection(deleted);
        CommitVfxEdit();
    }

    /// <summary>删除全部选中的视效事件（Delete 键 / 右键菜单）。</summary>
    private void DeleteSelectedVfxEvents()
    {
        List<StageVfxEvent> events = GetVfxEvents();
        if (events == null || vfxSelection.Count == 0)
            return;

        int count = vfxSelection.Count;
        RecordVfxUndo($"Delete {count} VFX Events");
        foreach (StageVfxEvent selected in vfxSelection)
            events.Remove(selected);

        ClearVfxSelection();
        CommitVfxEdit();
        ShowNotification(new GUIContent($"已删除 {count} 个视效事件"));
    }

    // ---- 复制 / 粘贴 ----

    private void CopyVfxSelection()
    {
        if (vfxSelection.Count == 0)
            return;

        if (clipboardVfx == null)
            clipboardVfx = new List<VfxClipboardEntry>();
        clipboardVfx.Clear();

        foreach (StageVfxEvent e in vfxSelection)
        {
            if (e == null)
                continue;

            clipboardVfx.Add(new VfxClipboardEntry
            {
                beat = e.beat,
                kind = e.kind,
                durationBeats = e.durationBeats,
                strength = e.strength,
                frequency = e.frequency,
                positionX = e.positionX,
                positionY = e.positionY,
                enterSeconds = e.enterSeconds,
                leaveSeconds = e.leaveSeconds,
                rotationAngle = e.rotationAngle,
                counterClockwise = e.counterClockwise,
                rotationDuration = e.rotationDuration,
                orthographicSize = e.orthographicSize
            });
        }

        if (clipboardVfx.Count == 0)
            return;

        clipboardVfx.Sort((a, b) => a.beat.CompareTo(b.beat));
        clipboardHoldsVfx = true;
        ShowNotification(new GUIContent($"已复制 {clipboardVfx.Count} 个视效事件"));
    }

    private void PasteVfxSelection()
    {
        if (targetPlayer == null ||
            clipboardVfx == null ||
            clipboardVfx.Count == 0)
        {
            return;
        }

        List<StageVfxEvent> events = GetVfxEvents();
        if (events == null)
            return;

        float anchorBeat = Mathf.Max(0f, playheadBeat);
        float offset = anchorBeat - clipboardVfx[0].beat;

        RecordVfxUndo($"Paste {clipboardVfx.Count} VFX Events");
        var created = new List<StageVfxEvent>(clipboardVfx.Count);
        foreach (VfxClipboardEntry entry in clipboardVfx)
        {
            var e = new StageVfxEvent
            {
                beat = Mathf.Max(0f, entry.beat + offset),
                kind = entry.kind,
                durationBeats = entry.durationBeats,
                strength = entry.strength,
                frequency = entry.frequency,
                positionX = entry.positionX,
                positionY = entry.positionY,
                enterSeconds = entry.enterSeconds,
                leaveSeconds = entry.leaveSeconds,
                rotationAngle = entry.rotationAngle,
                counterClockwise = entry.counterClockwise,
                rotationDuration = entry.rotationDuration,
                orthographicSize = entry.orthographicSize
            };
            events.Add(e);
            created.Add(e);
        }

        ClearNodeSelectionForVfx();
        ReplaceVfxSelection(created);
        selectedBpmSegmentIndex = -1;
        CommitVfxEdit();
        ShowNotification(new GUIContent($"已粘贴 {created.Count} 个视效事件"));
        SceneView.RepaintAll();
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
        StageVfxEvent evt,
        VfxHitPart part)
    {
        if (evt == null)
            return;

        vfxDragging = true;
        vfxDragChanged = false;
        vfxDragRecorded = false;
        vfxDragEvent = evt;
        vfxDragResize = part == VfxHitPart.End;
        vfxDragResizeIsRotate = evt.kind == StageVfxEventKind.CameraRotate;
        vfxDragStartBeat = evt.beat;
        vfxDragStartDurationBeats = evt.durationBeats;
        vfxDragStartEndBeat = VfxEndBeat(evt);
        vfxDragMouseStartBeat = ScreenXToBeatVfx(e.mousePosition.x, rect);

        vfxDragTargets.Clear();
        vfxDragMinBeat = evt.beat;

        // 改时长只对单个事件生效；改拍点则整组选中一起移动。
        if (vfxDragResize)
        {
            vfxDragTargets.Add(new VfxDragTarget
            {
                Event = evt,
                StartBeat = evt.beat
            });
            return;
        }

        foreach (StageVfxEvent selected in vfxSelection)
        {
            if (selected == null)
                continue;

            vfxDragTargets.Add(new VfxDragTarget
            {
                Event = selected,
                StartBeat = selected.beat
            });
            vfxDragMinBeat = Mathf.Min(vfxDragMinBeat, selected.beat);
        }
    }

    private void UpdateVfxDrag(Event e, Rect rect)
    {
        if (!vfxDragging || vfxDragEvent == null)
            return;

        float mouseBeat = ScreenXToBeatVfx(e.mousePosition.x, rect);
        float delta = mouseBeat - vfxDragMouseStartBeat;
        bool snapEnabled = !(e.control || e.command) && snap > 0f;

        if (vfxDragResize)
        {
            if (snapEnabled)
                delta = Mathf.Round(delta / snap) * snap;

            float newDurationBeats = vfxDragStartDurationBeats;
            float newRotationDuration = vfxDragEvent.rotationDuration;

            if (vfxDragResizeIsRotate)
            {
                // 旋转事件按「结束拍」反推 rotationDuration（秒）。
                if (targetPlayer != null && targetPlayer.BpmTimeline != null)
                {
                    float newEndBeat = Mathf.Max(
                        vfxDragStartBeat, vfxDragStartEndBeat + delta);
                    float startSeconds =
                        targetPlayer.BpmTimeline.BeatToSeconds(vfxDragStartBeat);
                    newRotationDuration = Mathf.Max(
                        0f,
                        targetPlayer.BpmTimeline.BeatToSeconds(newEndBeat) - startSeconds);
                }
            }
            else
            {
                newDurationBeats = Mathf.Max(0f, vfxDragStartDurationBeats + delta);
            }

            if (Mathf.Approximately(vfxDragEvent.durationBeats, newDurationBeats) &&
                Mathf.Approximately(vfxDragEvent.rotationDuration, newRotationDuration))
            {
                return;
            }

            if (!vfxDragRecorded)
            {
                RecordVfxUndo("Resize VFX Event");
                vfxDragRecorded = true;
            }

            vfxDragEvent.durationBeats = newDurationBeats;
            vfxDragEvent.rotationDuration = newRotationDuration;
            vfxDragChanged = true;
            return;
        }

        delta = Mathf.Max(delta, -vfxDragMinBeat);

        // 吸附作用在「被抓住的事件」上，整组共用同一 delta，保持相对拍距。
        if (snapEnabled)
        {
            delta = Mathf.Round((vfxDragStartBeat + delta) / snap) * snap -
                    vfxDragStartBeat;
            delta = Mathf.Max(delta, -vfxDragMinBeat);
        }

        bool changed = false;
        foreach (VfxDragTarget target in vfxDragTargets)
        {
            if (target.Event == null)
                continue;

            float newBeat = Mathf.Max(0f, target.StartBeat + delta);
            if (!Mathf.Approximately(target.Event.beat, newBeat))
                changed = true;
        }

        if (!changed)
            return;

        if (!vfxDragRecorded)
        {
            RecordVfxUndo("Move VFX Events");
            vfxDragRecorded = true;
        }

        foreach (VfxDragTarget target in vfxDragTargets)
        {
            if (target.Event == null)
                continue;

            target.Event.beat = Mathf.Max(0f, target.StartBeat + delta);
        }

        vfxDragChanged = true;
    }

    private void EndVfxDrag()
    {
        vfxDragging = false;
        vfxDragEvent = null;
        vfxDragTargets.Clear();

        if (vfxDragChanged)
        {
            CommitVfxEdit();
        }
        else
        {
            RequestRepaint();
        }
    }
}
