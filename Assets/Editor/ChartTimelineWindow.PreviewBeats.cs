using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[System.Serializable]
public struct PreviewBeatEntry
{
    public float beat;
    public int flag; // 1 = 黄色，0 = 蓝色
}

public partial class ChartTimelineWindow
{
    private const float PreviewLaneHeaderHeight = 18f;
    private const float PreviewLaneMarkerHeight = 16f;
    private const float PreviewLaneHeight =
        PreviewLaneHeaderHeight + PreviewLaneMarkerHeight;

    /// <summary>预览参考节拍颜色：flag=1 黄色，flag=0 蓝色。</summary>
    private static readonly Color PreviewYellowColor =
        new Color(1f, 0.84f, 0.25f, 0.95f);
    private static readonly Color PreviewBlueColor =
        new Color(0.35f, 0.62f, 1f, 0.95f);

    [SerializeField] private List<PreviewBeatEntry> previewBeats = new List<PreviewBeatEntry>();
    [SerializeField] private float previewBeatOffset;
    [SerializeField] private bool previewPlayJudgementSound = true;

    /// <summary>已为预览参考节拍预排判定音到的最晚有效拍（与 scheduledClickBeat 同域）。</summary>
    private float scheduledPreviewClickBeat = float.NegativeInfinity;

    private List<PreviewBeatEntry> cachedSortedPreviewBeats;

    private static Color PreviewColorForFlag(int flag) =>
        flag == 1 ? PreviewYellowColor : PreviewBlueColor;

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
            previewBeats = new List<PreviewBeatEntry>();
        else
            previewBeats.Clear();

        InvalidatePreviewBeatCache();
        scheduledPreviewClickBeat = float.NegativeInfinity;
        RequestRepaint();
    }

    private List<PreviewBeatEntry> GetSortedPreviewBeats()
    {
        if (cachedSortedPreviewBeats != null)
            return cachedSortedPreviewBeats;

        cachedSortedPreviewBeats = previewBeats != null
            ? new List<PreviewBeatEntry>(previewBeats)
            : new List<PreviewBeatEntry>();
        cachedSortedPreviewBeats.Sort((a, b) => a.beat.CompareTo(b.beat));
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
        if (GUILayout.Button(
                new GUIContent("导入CSV", "每行两个数字：beat 和 0/1（1=黄，0=蓝）"),
                EditorStyles.toolbarButton,
                GUILayout.Width(60)))
            ImportBeatsFromCsv();
        if (GUILayout.Button(
                new GUIContent("覆盖铺面", "把预览节拍写入铺面（仅当原铺面没有任何 Node 时可用）"),
                EditorStyles.toolbarButton,
                GUILayout.Width(70)))
            OverwriteChartFromPreview();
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

        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawPreviewMarkers(Rect content)
    {
        if (!HasPreviewBeats)
            return;

        foreach (PreviewBeatEntry entry in previewBeats)
        {
            float beat = entry.beat + previewBeatOffset;
            float x = content.x + (beat - scrollBeat) * pixelsPerBeat;
            if (x < -6f || x > content.x + content.width + 6f)
                continue;

            EditorGUI.DrawRect(
                new Rect(x - 1.5f, content.y + 2f, 3f, content.height - 4f),
                PreviewColorForFlag(entry.flag));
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
        if (!previewClickDiagnosticLogged)
        {
            previewClickDiagnosticLogged = true;
            int beatCount = previewBeats != null ? previewBeats.Count : -1;
            float firstBeat = beatCount > 0 ? previewBeats[0].beat : float.NaN;
            Debug.Log(
                $"[ChartTimeline] 预览判定音诊断：playing={playing}，" +
                $"targetPlayer={(targetPlayer != null ? "有" : "无")}，" +
                $"BpmTimeline={(targetPlayer != null && targetPlayer.BpmTimeline != null ? "有" : "无")}，" +
                $"判定声开关={previewPlayJudgementSound}，" +
                $"clickClip={(clickClip != null ? clickClip.name : "null")}，" +
                $"previewBeats数量={beatCount}（首拍={firstBeat}），" +
                $"延迟拍子={previewBeatOffset}，" +
                $"循环={loopEnabled}（蓝线={loopEndBeat}），红轴={playStartBeat}");
        }

        if (!playing) return;
        if (targetPlayer == null || targetPlayer.BpmTimeline == null) return;
        if (!previewPlayJudgementSound) return;
        if (clickClip == null) return;
        if (!HasPreviewBeats) return;

        EnsureClickSources();

        double now = AudioSettings.dspTime;
        double horizon = now + ClickScheduleLookaheadSeconds;
        float fromBeat = scheduledPreviewClickBeat + ClickTriggerEpsilon;

        List<PreviewBeatEntry> sorted = GetSortedPreviewBeats();

        for (int i = 0; i < sorted.Count; i++)
        {
            float beat = sorted[i].beat + previewBeatOffset;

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
            {
                AcquireClickSource(dsp).PlayScheduled(dsp);
                if (!previewClickScheduledLogged)
                {
                    previewClickScheduledLogged = true;
                    Debug.Log(
                        $"[ChartTimeline] 预览判定音：首次调度成功 beat={beat}，" +
                        $"dsp={dsp:0.###}，now={now:0.###}，fromBeat={fromBeat:0.###}");
                }
            }

            if (beat > scheduledPreviewClickBeat)
                scheduledPreviewClickBeat = beat;
        }
    }
}
