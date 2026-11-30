using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float PreviewLaneHeaderHeight = 18f;
    private const float PreviewLaneMarkerHeight = 16f;
    private const float PreviewLaneHeight =
        PreviewLaneHeaderHeight + PreviewLaneMarkerHeight;

    /// <summary>预览参考节拍的颜色：只作节拍参考，用统一的浅青色区分正式节点。</summary>
    private static readonly Color PreviewTickColor =
        new Color(0.40f, 0.85f, 0.95f, 0.95f);

    [SerializeField] private List<float> previewBeats = new List<float>();
    [SerializeField] private float previewBeatOffset;
    [SerializeField] private bool previewPlayJudgementSound = true;

    /// <summary>已为预览参考节拍预排判定音到的最晚有效拍（与 scheduledClickBeat 同域）。</summary>
    private float scheduledPreviewClickBeat = float.NegativeInfinity;

    private List<float> cachedSortedPreviewBeats;

    private bool HasPreviewBeats =>
        previewBeats != null && previewBeats.Count > 0;

    /// <summary>预览栏仅在导入 CSV 后出现；无数据时高度为 0。</summary>
    private float PreviewLaneVisibleHeight =>
        HasPreviewBeats ? PreviewLaneHeight : 0f;

    // ---- 数据 ----

    private void InvalidatePreviewBeatCache()
    {
        cachedSortedPreviewBeats = null;
    }

    private void ClearPreviewBeats()
    {
        if (previewBeats == null)
            previewBeats = new List<float>();
        else
            previewBeats.Clear();

        InvalidatePreviewBeatCache();
        scheduledPreviewClickBeat = float.NegativeInfinity;
        RequestRepaint();
    }

    private List<float> GetSortedPreviewBeats()
    {
        if (cachedSortedPreviewBeats != null)
            return cachedSortedPreviewBeats;

        cachedSortedPreviewBeats = previewBeats != null
            ? new List<float>(previewBeats)
            : new List<float>();
        cachedSortedPreviewBeats.Sort();
        return cachedSortedPreviewBeats;
    }

    // ---- 绘制 ----

    private void DrawPreviewLane(Rect rect)
    {
        if (rect.height <= 0f)
            return;

        EditorGUI.DrawRect(rect, new Color(0.14f, 0.14f, 0.14f));
        DrawPreviewHeader(
            new Rect(rect.x, rect.y, rect.width, PreviewLaneHeaderHeight));
        EditorGUI.DrawRect(
            new Rect(rect.x, rect.y + PreviewLaneHeaderHeight - 1, rect.width, 1),
            new Color(0.3f, 0.3f, 0.3f));
        DrawPreviewMarkers(
            new Rect(
                rect.x,
                rect.y + PreviewLaneHeaderHeight,
                rect.width,
                rect.height - PreviewLaneHeaderHeight));
    }

    private void DrawPreviewHeader(Rect header)
    {
        GUILayout.BeginArea(
            new Rect(
                header.x + 4f,
                header.y + 2f,
                header.width - 8f,
                header.height - 2f));
        GUILayout.BeginHorizontal(EditorStyles.toolbar);

        GUILayout.Label("预览节点", EditorStyles.miniLabel, GUILayout.Width(56));
        if (GUILayout.Button("导入CSV", EditorStyles.toolbarButton, GUILayout.Width(60)))
            ImportBeatsFromCsv();
        if (GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(40)))
            ClearPreviewBeats();

        GUILayout.Label("延迟拍子", EditorStyles.miniLabel, GUILayout.Width(52));
        float newOffset = EditorGUILayout.DelayedFloatField(
            previewBeatOffset,
            GUILayout.Width(46));
        if (!Mathf.Approximately(newOffset, previewBeatOffset))
        {
            previewBeatOffset = newOffset;
            if (playing)
                RescheduleClicks();
            RequestRepaint();
        }

        bool newSound = GUILayout.Toggle(
            previewPlayJudgementSound,
            "判定声",
            EditorStyles.toolbarButton,
            GUILayout.Width(56));
        if (newSound != previewPlayJudgementSound)
        {
            previewPlayJudgementSound = newSound;
            RequestRepaint();
        }

        GUILayout.FlexibleSpace();
        GUILayout.Label("仅作节拍参考", EditorStyles.miniLabel);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawPreviewMarkers(Rect content)
    {
        if (!HasPreviewBeats)
            return;

        foreach (float rawBeat in previewBeats)
        {
            float beat = rawBeat + previewBeatOffset;
            float x = content.x + (beat - scrollBeat) * pixelsPerBeat;
            if (x < -6f || x > content.x + content.width + 6f)
                continue;

            EditorGUI.DrawRect(
                new Rect(x - 1.5f, content.y + 2f, 3f, content.height - 4f),
                PreviewTickColor);
        }
    }

    // ---- 输入 ----

    private void HandlePreviewLaneInput(Rect rect)
    {
        if (rect.height <= 0f)
            return;

        HandleTimelineWheel(Event.current, rect);
    }

    // ---- 判定声 ----

    /// <summary>为即将到达的预览参考节拍预排判定音；使用与正式节点相同的铺面偏移（拍域对齐）。</summary>
    private void ExtendPreviewClickSchedule()
    {
        if (!playing) return;
        if (targetPlayer == null || targetPlayer.BpmTimeline == null) return;
        if (!previewPlayJudgementSound) return;
        if (clickClip == null) return;
        if (!HasPreviewBeats) return;

        EnsureClickSources();

        double now = AudioSettings.dspTime;
        double horizon = now + ClickScheduleLookaheadSeconds;
        float fromBeat = scheduledPreviewClickBeat + ClickTriggerEpsilon;

        List<float> sorted = GetSortedPreviewBeats();

        for (int i = 0; i < sorted.Count; i++)
        {
            float beat = sorted[i] + previewBeatOffset;

            if (loopEnabled && loopEndBeat > playStartBeat &&
                beat >= loopEndBeat - ClickTriggerEpsilon)
            {
                break;
            }

            if (beat < fromBeat)
                continue;

            double dsp = ComputeClickDspTime(beat);
            if (dsp > horizon)
                break;

            if (dsp >= now - ClickPastGraceSeconds)
                AcquireClickSource(dsp).PlayScheduled(dsp);

            if (beat > scheduledPreviewClickBeat)
                scheduledPreviewClickBeat = beat;
        }
    }
}
