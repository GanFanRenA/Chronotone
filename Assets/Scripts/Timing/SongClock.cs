using UnityEngine;

/// <summary>
/// 谱面播放使用的唯一 DSP 时钟。
/// 调度后、音频真正开始前 PlaybackTime 为负数；SongTime 再应用谱面全局偏移。
/// 时钟运行后不会自行停止，歌曲结束后仍会继续计时，玩法层可据此做收尾处理。
/// 暂停时冻结当前时间；恢复时在调度前置期内保持冻结，等音频真正起播后再继续，
/// 避免恢复瞬间 SongTime 回跳（dspTime 在暂停期间仍在前进）。
/// </summary>
public sealed class SongClock
{
    private double scheduledDspTime;
    private double scheduledSongTime;
    private double pausedPlaybackTime;
    private double pausedSongTime;
    private bool resumePending;

    public bool IsRunning { get; private set; }

    /// <summary>暂停期间不再推进时间；恢复时用 <see cref="Resume"/> 重新锚定。</summary>
    public bool IsPaused { get; private set; }

    public bool AudioHasStarted =>
        IsRunning && !IsPaused && AudioSettings.dspTime >= scheduledDspTime;

    /// <summary>恢复调度已排好、但新的 DSP 时刻还没到：此时对外仍显示暂停时刻。</summary>
    private bool IsWaitingToResume =>
        resumePending && AudioSettings.dspTime < scheduledDspTime;

    /// <summary>从计划播放时刻开始计算的原始播放时间，调度等待期间为负数。</summary>
    public double PlaybackTime =>
        IsRunning
            ? (IsPaused || IsWaitingToResume
                ? pausedPlaybackTime
                : AudioSettings.dspTime - scheduledDspTime)
            : 0d;

    /// <summary>应用谱面全局偏移后的玩法时间。</summary>
    public double SongTime =>
        IsRunning
            ? (IsPaused || IsWaitingToResume
                ? pausedSongTime
                : scheduledSongTime + AudioSettings.dspTime - scheduledDspTime)
            : 0d;

    /// <summary>安排音频开始，并返回应传给 PlayScheduled 的 DSP 时刻。</summary>
    public double Schedule(double leadSeconds, double chartOffsetSeconds)
    {
        scheduledDspTime = AudioSettings.dspTime + System.Math.Max(0d, leadSeconds);
        scheduledSongTime = -chartOffsetSeconds;
        IsRunning = true;
        IsPaused = false;
        resumePending = false;
        return scheduledDspTime;
    }

    /// <summary>从指定歌曲时间重新调度，用于检查点回退。</summary>
    public double Seek(double leadSeconds, double targetSongTime)
    {
        scheduledDspTime = AudioSettings.dspTime + System.Math.Max(0d, leadSeconds);
        scheduledSongTime = targetSongTime;
        IsRunning = true;
        IsPaused = false;
        resumePending = false;
        return scheduledDspTime;
    }

    /// <summary>冻结当前时间；重复调用无副作用。</summary>
    public void Pause()
    {
        if (!IsRunning || IsPaused)
            return;

        pausedSongTime = SongTime;
        pausedPlaybackTime = PlaybackTime;
        resumePending = false;
        IsPaused = true;
    }

    /// <summary>
    /// 以暂停时刻的歌曲时间重新锚定 DSP 时钟，并返回应传给 PlayScheduled 的时刻。
    /// 调度前置期内 SongTime 保持暂停值，等 dspTime 到达后再继续，避免时间回跳。
    /// 未暂停时只返回当前 DSP 时刻，不改动调度。
    /// </summary>
    public double Resume(double leadSeconds)
    {
        if (!IsPaused)
            return AudioSettings.dspTime;

        IsPaused = false;
        scheduledDspTime = AudioSettings.dspTime + System.Math.Max(0d, leadSeconds);
        scheduledSongTime = pausedSongTime;
        resumePending = true;
        return scheduledDspTime;
    }

    public void Stop()
    {
        scheduledDspTime = 0d;
        scheduledSongTime = 0d;
        IsRunning = false;
        IsPaused = false;
        resumePending = false;
    }
}
