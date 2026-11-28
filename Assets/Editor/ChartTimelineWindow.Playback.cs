using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private void UpdatePlayheadIfPlaying()
    {
        if (!playing) return;
        if (targetPlayer == null ||
            targetPlayer.BpmTimeline == null)
        {
            StopPlayback();
            return;
        }

        if (playbackUsesAudio)
        {
            if (previewSource == null)
            {
                StopPlayback();
                RequestRepaint();
                return;
            }

            if (AudioSettings.dspTime < playStartDspTime)
            {
                RequestRepaint();
                return;
            }

            if (!previewSource.isPlaying)
            {
                StopPlayback();
                RequestRepaint();
                return;
            }

            previewSource.pitch = playbackSpeed;
            float chartSeconds = previewSource.time - targetPlayer.GlobalOffsetSeconds;
            playheadBeat = targetPlayer.BpmTimeline.SecondsToBeat(
                Mathf.Max(0f, chartSeconds));
        }
        else
        {
            float startSec =
                targetPlayer.BpmTimeline.BeatToSeconds(playbackAnchorBeat);
            float elapsed = (float)(AudioSettings.dspTime - playStartDspTime);
            if (elapsed < 0f) elapsed = 0f;
            playheadBeat = targetPlayer.BpmTimeline.SecondsToBeat(
                startSec + elapsed * playbackSpeed);
        }

        if (loopEnabled && loopEndBeat > playStartBeat && playheadBeat >= loopEndBeat)
        {
            LoopBackToStart();
            return;
        }

        float viewBeats = Mathf.Max(1f, position.width) / pixelsPerBeat;
        if (playheadBeat > scrollBeat + viewBeats * 0.85f)
            scrollBeat = Mathf.Max(
                MinScrollBeat,
                playheadBeat - viewBeats * 0.2f);

        ExtendClickSchedule();
        RequestRepaint();
    }

    private float GetCurrentPlaybackBeat(float speedForFallback)
    {
        if (!playing ||
            targetPlayer == null ||
            targetPlayer.BpmTimeline == null)
        {
            return playheadBeat;
        }

        BpmTimeline timeline = targetPlayer.BpmTimeline;
        if (playbackUsesAudio)
        {
            if (previewSource == null)
                return playheadBeat;

            float chartSeconds =
                previewSource.time -
                targetPlayer.GlobalOffsetSeconds;
            return timeline.SecondsToBeat(
                Mathf.Max(0f, chartSeconds));
        }

        float startSeconds =
            timeline.BeatToSeconds(playbackAnchorBeat);
        float elapsed =
            (float)(AudioSettings.dspTime - playStartDspTime);
        return timeline.SecondsToBeat(
            startSeconds +
            Mathf.Max(0f, elapsed) *
            Mathf.Max(0.1f, speedForFallback));
    }

    private void TogglePlayback()
    {
        if (playing) StopPlayback();
        else if (CanPlay()) StartPlayback();
    }

    private void StartPlayback()
    {
        if (!CanPlay()) return;

        playbackAnchorBeat = playheadBeat;

        AudioClip clip = targetPlayer.Clip;
        playbackUsesAudio = clip != null;
        if (playbackUsesAudio)
        {
            EnsurePreviewSource();
            previewSource.Stop();
            previewSource.clip = clip;
            previewSource.playOnAwake = false;
            previewSource.pitch = playbackSpeed;

            float audioSeconds =
                targetPlayer.BpmTimeline.BeatToSeconds(playbackAnchorBeat) +
                targetPlayer.GlobalOffsetSeconds;
            float clampedAudioSeconds = Mathf.Clamp(
                audioSeconds,
                0f,
                Mathf.Max(0f, clip.length - 0.001f));
            previewSource.time = clampedAudioSeconds;
            playbackAnchorBeat =
                targetPlayer.BpmTimeline.SecondsToBeat(
                    Mathf.Max(
                        0f,
                        clampedAudioSeconds -
                        targetPlayer.GlobalOffsetSeconds));
            playStartDspTime = AudioSettings.dspTime + PlaybackLeadTime;
            previewSource.PlayScheduled(playStartDspTime);
            clickAnchorPosition = clampedAudioSeconds;
        }
        else
        {
            if (previewSource != null)
            {
                previewSource.Stop();
                previewSource.clip = null;
            }
            playStartDspTime = AudioSettings.dspTime;
            clickAnchorPosition =
                targetPlayer.BpmTimeline.BeatToSeconds(playbackAnchorBeat);
        }

        clickAnchorDspTime = playStartDspTime;
        playing = true;
        scheduledClickBeat = playbackAnchorBeat;
        ExtendClickSchedule();
        RequestRepaint();
    }

    private void ReplayPlayback()
    {
        if (!CanPlay()) return;

        FocusPlayStartBeat();
        StartPlayback();
    }

    private void ReturnToPlayStart()
    {
        StopPlayback();
        FocusPlayStartBeat();
    }

    private void FocusPlayStartBeat()
    {
        playheadBeat = playStartBeat;
        scrollBeat = Mathf.Max(
            MinScrollBeat,
            playStartBeat - RedAxisLeftInsetPixels / pixelsPerBeat);
        RequestRepaint();
    }

    private void LoopBackToStart()
    {
        playheadBeat = playStartBeat;
        StartPlayback();
        scrollBeat = Mathf.Max(
            MinScrollBeat,
            playStartBeat - RedAxisLeftInsetPixels / pixelsPerBeat);
        IncrementBeatMarkLoops();
        RequestRepaint();
    }

    private void IncrementBeatMarkLoops()
    {
        if (beatMarks == null)
            return;

        if (beatMarkLoopCounts == null)
            beatMarkLoopCounts = new List<int>();

        while (beatMarkLoopCounts.Count < beatMarks.Count)
            beatMarkLoopCounts.Add(0);

        for (int i = beatMarks.Count - 1; i >= 0; i--)
        {
            int count = beatMarkLoopCounts[i] + 1;
            if (count >= BeatMarkMaxLoops)
            {
                beatMarks.RemoveAt(i);
                beatMarkLoopCounts.RemoveAt(i);
            }
            else
            {
                beatMarkLoopCounts[i] = count;
            }
        }
    }

    private void StopPlayback()
    {
        playing = false;
        playbackUsesAudio = false;
        if (previewSource != null)
            previewSource.Stop();
        StopClicks();
        ResetBeatMarkLoops();
    }

    private void ResetBeatMarkLoops()
    {
        if (beatMarkLoopCounts == null)
            return;

        for (int i = 0; i < beatMarkLoopCounts.Count; i++)
            beatMarkLoopCounts[i] = 0;
    }

    private bool CanPlay() =>
        targetPlayer != null &&
        targetPlayer.BpmTimeline != null;

    private void EnsurePreviewSource()
    {
        if (previewSource != null) return;

        var go = new GameObject("~ChartPreviewAudio") { hideFlags = HideFlags.HideAndDontSave };
        previewSource = go.AddComponent<AudioSource>();
        previewSource.playOnAwake = false;
        previewSource.spatialBlend = 0f;
    }

    private void PreparePreviewClip()
    {
        if (previewSource == null) return;

        AudioClip clip = CanPlay() ? targetPlayer.Clip : null;
        if (playing)
        {
            if (previewSource.clip != clip) StopPlayback();
            return;
        }

        if (previewSource.clip != clip)
            previewSource.clip = clip;
    }

    private void EnsureClickSource()
    {
        if (clickSource != null) return;

        var go = new GameObject("~ChartClickAudio")
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        clickSource = go.AddComponent<AudioSource>();
        clickSource.playOnAwake = false;
        clickSource.spatialBlend = 0f;
    }

    /// <summary>预热判定音效：窗口打开时就加载 Clip 并创建好 AudioSource，避免首次播放时临时创建导致无声。</summary>
    private void PrepareClickSound()
    {
        if (clickClip == null)
            clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClickSoundPath);
        if (clickClip == null)
            return;

        EnsureClickSource();
        if (clickSource.clip != clickClip)
            clickSource.clip = clickClip;

        LogClickClipInfo();
    }

    private void LogClickClipInfo()
    {
        if (clickClipInfoLogged)
            return;
        clickClipInfoLogged = true;

        float peak = 0f;
        bool readOk = false;
        if (clickClip != null &&
            clickClip.loadType == AudioClipLoadType.DecompressOnLoad &&
            clickClip.samples > 0)
        {
            try
            {
                float[] data = new float[clickClip.samples * clickClip.channels];
                if (clickClip.GetData(data, 0))
                {
                    readOk = true;
                    for (int i = 0; i < data.Length; i++)
                    {
                        float a = data[i] < 0f ? -data[i] : data[i];
                        if (a > peak)
                            peak = a;
                    }
                }
            }
            catch { }
        }

        Debug.Log(
            $"[ChartTimeline] 判定音效信息：{clickClip.name}，时长 {clickClip.length:F3}s，" +
            $"{clickClip.frequency}Hz {clickClip.channels}ch，" +
            (readOk
                ? $"峰值幅度 {peak:F4}（0~1，正常点击声约 0.5~1.0）"
                : "无法读取波形幅度。"));
    }

    private void StopClicks()
    {
        if (clickSource != null)
            clickSource.Stop();
        scheduledClickBeat = float.NegativeInfinity;
    }

    /// <summary>为即将到达的节点预排判定音效，保证音效在黄轴恰好压到节点时响起。</summary>
    private void ExtendClickSchedule()
    {
        if (!playing) return;
        if (targetPlayer == null || targetPlayer.BpmTimeline == null) return;

        if (clickClip == null)
            clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClickSoundPath);
        if (clickClip == null)
        {
            if (!clickDiagnosticsLogged)
            {
                clickDiagnosticsLogged = true;
                Debug.LogError("[ChartTimeline] 判定音效加载失败，请确认文件存在：" + ClickSoundPath);
            }
            return;
        }

        EnsureClickSource();
        if (clickSource.clip != clickClip)
            clickSource.clip = clickClip;

        NodeMarker[] markers = GetMarkers();
        if (markers == null || markers.Length == 0)
        {
            if (!clickDiagnosticsLogged)
            {
                clickDiagnosticsLogged = true;
                Debug.LogWarning("[ChartTimeline] 判定音效：当前 Chart 没有可用的节点。");
            }
            return;
        }

        double now = AudioSettings.dspTime;
        double horizon = now + ClickScheduleLookaheadSeconds;
        float fromBeat = scheduledClickBeat + ClickTriggerEpsilon;
        int scheduledCount = 0;

        for (int i = 0; i < markers.Length; i++)
        {
            NodeMarker marker = markers[i];
            if (marker == null) continue;

            if (loopEnabled && loopEndBeat > playStartBeat &&
                marker.beat >= loopEndBeat - ClickTriggerEpsilon)
                break;

            if (marker.beat < fromBeat)
                continue;

            double dsp = ComputeClickDspTime(marker.beat);
            if (dsp > horizon)
                break;

            if (dsp >= now - ClickPastGraceSeconds)
            {
                clickSource.PlayScheduled(dsp);
                scheduledCount++;
            }

            if (marker.beat > scheduledClickBeat)
                scheduledClickBeat = marker.beat;
        }

        if (scheduledCount > 0 && !clickDiagnosticsLogged)
        {
            clickDiagnosticsLogged = true;
            Debug.Log(
                $"[ChartTimeline] 判定音效就绪：{clickClip.name} ({clickClip.length:F3}s, " +
                $"{clickClip.frequency}Hz, {clickClip.channels}ch)，节点总数 {markers.Length}，本次预排 {scheduledCount} 个。");
        }
    }

    private double ComputeClickDspTime(float beat)
    {
        BpmTimeline timeline = targetPlayer.BpmTimeline;
        float speed = Mathf.Max(0.1f, playbackSpeed);

        float position = timeline.BeatToSeconds(beat);
        if (playbackUsesAudio)
            position += targetPlayer.GlobalOffsetSeconds;

        return clickAnchorDspTime + (position - clickAnchorPosition) / speed;
    }

    private void RescheduleClicks()
    {
        if (clickSource != null)
            clickSource.Stop();

        if (playbackUsesAudio && previewSource != null)
        {
            clickAnchorDspTime = AudioSettings.dspTime;
            clickAnchorPosition = previewSource.time;
        }
        else
        {
            clickAnchorDspTime = playStartDspTime;
            clickAnchorPosition =
                targetPlayer.BpmTimeline.BeatToSeconds(playbackAnchorBeat);
        }

        float currentBeat = GetCurrentPlaybackBeat(playbackSpeed);
        scheduledClickBeat = currentBeat;
        ExtendClickSchedule();
    }
}
