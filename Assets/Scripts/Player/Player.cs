using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Player : MonoBehaviour
{
    public ChartPlayer chartPlayer;

    [Header("行动模式")]
    [SerializeField] private PlayerActionMode defaultActionMode = null;

    private enum RewindState
    {
        None,
        Waiting,
        Playing
    }

    private readonly struct MotionSample
    {
        public MotionSample(
            double songTime,
            Vector2 position,
            Quaternion rotation)
        {
            SongTime = songTime;
            Position = position;
            Rotation = rotation;
        }

        public double SongTime { get; }
        public Vector2 Position { get; }
        public Quaternion Rotation { get; }
    }

    private IReadOnlyList<NodeData> nodes;
    private AudioSource audioSource;
    private AudioSource sfxSource;
    private BasicJudgement basicJudgement;
    private BasicJudgementFeedback basicJudgementFeedback;
    private SpriteRenderer playerRenderer;
    private Color playerRendererColor;
    private readonly SongClock songClock = new SongClock();
    private readonly List<MotionSample> recordedMotion = new List<MotionSample>();
    private readonly List<MotionSample> rewindPath = new List<MotionSample>();
    private PlayerActionMode[] actionModes = Array.Empty<PlayerActionMode>();
    private PlayerActionMode currentActionMode;
    private bool modesInitialized;
    private bool playbackStarted;
    private bool trackEnabled;
    private int trackReleaseNodeIndex = -1;
    private double trackReleaseSongTime;
    private float playbackStartBeat;
    private int playbackStartNodeIndex = -1;
    private Vector2 playbackStartPosition;
    private double playbackStartSongTime;
    private int latestRespawnNodeIndex = -1;
    private int nextDueNodeIndex;
    private RewindState rewindState;
    private float respawnDelayRemaining;
    private float rewindElapsed;
    private double rewindStartSongTime;
    private int rewindCheckpointNodeIndex;
    private Vector2 rewindCheckpointPosition;
    private Quaternion rewindCheckpointRotation;
    private double rewindCheckpointSongTime;
    private double lastRecordedSongTime;
    [System.NonSerialized] private GameSettingsSO gameSettings;
    [System.NonSerialized] private bool judgementClipMissingReported;

    /// <summary>西西弗斯模式：死亡后回溯到「死亡时刻 - 4 秒」之前的最后一个节点。</summary>
    private const float SisyphusRewindSeconds = 4f;

    /// <summary>开局倒数时长：wall-clock 秒（与 BPM/beat 无关）。期间加载音频、预热引擎并锁输入，归零后开始播放。</summary>
    private const float CountdownSeconds = 3f;

    public bool IsRunning => songClock.IsRunning;
    public bool AudioHasStarted => songClock.AudioHasStarted;
    public double SongTime => songClock.SongTime;

    /// <summary>暂停中：歌曲时钟与音频都冻结，Update / FixedUpdate 不再推进玩法。</summary>
    public bool IsPaused { get; private set; }

    /// <summary>死亡回溯期间由回溯流程接管时间，不接受暂停。</summary>
    public bool CanPause => playbackStarted && !IsRewinding && !IsPaused;

    /// <summary>死亡回溯后复活的次数（每次重生 +1）。</summary>
    public int ReviveCount { get; private set; }
    public Vector2 OriginalPosition { get; private set; }
    public Quaternion OriginalRotation { get; private set; }
    public int PlaybackStartNodeIndex => playbackStartNodeIndex;
    public Vector2 PlaybackStartPosition => playbackStartPosition;
    public double PlaybackStartSongTime => playbackStartSongTime;

    /// <summary>
    /// 下一个尚未到达的节点索引（按 beat 升序，含 auto 节点）；
    /// 全部到达时为 nodes.Count。用于标尺等需要知道「角色正赶往哪个节点」的表现层。
    /// </summary>
    public int NextDueNodeIndex => nextDueNodeIndex;
    public IReadOnlyList<NodeData> Nodes => nodes;
    public IReadOnlyList<PlayerActionMode> ActionModes => actionModes;
    public PlayerActionMode CurrentActionMode => currentActionMode;
    public bool IsRewinding => rewindState != RewindState.None;
    public bool IsControlLocked => IsRewinding;
    public bool IsTrackEnabled => trackEnabled;
    public int TrackReleaseNodeIndex => trackReleaseNodeIndex;
    public double TrackReleaseSongTime => trackReleaseSongTime;

    /// <summary>表现层角色当前可见的世界位置（含回轨滑动偏移），供反馈特效做锚点。</summary>
    public Vector3 VisualPosition =>
        playerRenderer != null
            ? playerRenderer.transform.position
            : transform.position;
    public bool AutoModeEnabled
    {
        get => GameSettings.AutoModeEnabled;
        set => GameSettings.AutoModeEnabled = value;
    }
    public int AutoPlayOffsetMilliseconds
    {
        get => GameSettings.AutoPlayOffsetMilliseconds;
        set => GameSettings.AutoPlayOffsetMilliseconds = value;
    }
    public double AutoPlayOffsetSeconds =>
        AutoPlayOffsetMilliseconds / 1000d;

    public GameSettingsSO GameSettings
    {
        get
        {
            if (gameSettings == null)
                gameSettings = GameSettingsSO.LoadDefault();
            return gameSettings;
        }
    }

    public double ScheduleLead => GameSettings.ScheduleLeadSeconds;
    private float RespawnDelaySeconds =>
        GameSettings.RespawnDelaySeconds;
    private float RewindDurationSeconds =>
        GameSettings.RewindDurationSeconds;
    private int MotionSamplesPerSecond =>
        GameSettings.MotionSamplesPerSecond;
    private float MotionHistorySeconds =>
        GameSettings.MotionHistorySeconds;
    private Color RewindTint => GameSettings.RewindTint;
    private float RewindPulseFrequency =>
        GameSettings.RewindPulseFrequency;

    public event Action<PlayerActionMode, PlayerActionMode> ActionModeChanged;

    /// <summary>角色死亡时触发，参数为死亡原因。</summary>
    public event Action<DeathReason> DeathOccurred;

    private SpriteRenderer ResolveVisualRenderer()
    {
        Transform visualRoot = transform.Find("VisualRoot");
        if (visualRoot != null &&
            visualRoot.TryGetComponent(out SpriteRenderer visualRenderer))
        {
            return visualRenderer;
        }

        return GetComponent<SpriteRenderer>();
    }

    private void OnValidate()
    {
        GameSettings.Validate();
    }

    void Awake()
    {
        OriginalPosition = transform.position;
        OriginalRotation = transform.localRotation;

        if (!TryGetComponent(out basicJudgement))
        {
            Debug.LogError("Player 缺少 BasicJudgement 组件", this);
            enabled = false;
            return;
        }

        GameSettings.Validate();

        basicJudgement.JudgementResolved += HandleJudgement;
        basicJudgementFeedback =
            GetComponentInChildren<BasicJudgementFeedback>(true);
        playerRenderer = ResolveVisualRenderer();
        if (playerRenderer != null)
            playerRendererColor = playerRenderer.color;

        InitializeActionModes();
        ResolvePlaybackStartBeat();
    }

    private void Start()
    {
        if (chartPlayer == null ||
            chartPlayer.Clip == null ||
            chartPlayer.BpmTimeline == null ||
            !chartPlayer.HasBakedTrack)
        {
            Debug.LogError(
                "Player 没有绑定 ChartPlayer，或关卡未配置 / 未烘焙" +
                "（需要 Clip、BpmTimeline，并先对 ChartPlayer 执行 Bake Stage）",
                this);
            enabled = false;
            return;
        }

        AudioClip clip = chartPlayer.Clip;
        nodes = chartPlayer.Nodes;
        InitializeNodeQueues();
        rewindState = RewindState.None;
        respawnDelayRemaining = 0f;
        rewindElapsed = 0f;
        recordedMotion.Clear();
        rewindPath.Clear();
        lastRecordedSongTime = double.NegativeInfinity;

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            Debug.LogError("Player 缺少 AudioSource 组件", this);
            enabled = false;
            return;
        }

        audioSource.playOnAwake = false;
        audioSource.Stop();
        audioSource.clip = clip;
        audioSource.time = 0f;

        ConfigureAudioRouting();

        // 先倒数 3 秒（期间加载音频、预热引擎并锁输入），再正式播放。
        StartCoroutine(CountdownThenBeginPlayback(clip));
    }

    /// <summary>
    /// 开局流程：并行地（1）加载音频数据、（2）显示 3 秒倒数（wall-clock 秒，非 beat）并锁定输入；
    /// 倒数归零且音频就绪后再正式调度播放。3 秒窗口给音频加载与引擎预热留足时间，
    /// 保证本会话首个 PlayScheduled 不受冷启动影响，音乐与谱面在任意设备上都能对齐。
    /// </summary>
    private IEnumerator CountdownThenBeginPlayback(AudioClip clip)
    {
        // 1. 立刻开始预热引擎 + 加载音频数据（与倒数并行）。
        AudioEngineWarmer.WarmUpOnce();
        if (clip.loadState == AudioDataLoadState.Unloaded)
            clip.LoadAudioData();

        // 2. 启动倒数显示；找不到 UI 时静默倒数（仍锁输入）。
        GameplayCountdown countdown =
            FindFirstObjectByType<GameplayCountdown>();
        if (countdown != null)
            countdown.Begin(CountdownSeconds);

        // 3. 倒数期间玩家无法操作：playbackStarted 仍为 false，
        //    Update / FixedUpdate 全部提前返回，判定与移动都不会推进。
        float remaining = CountdownSeconds;
        while (remaining > 0f)
        {
            remaining -= Time.unscaledDeltaTime;
            yield return null;
        }

        // 4. 确保音频数据已加载完成（3 秒窗口内通常早已完成）。
        while (clip.loadState == AudioDataLoadState.Loading)
            yield return null;

        if (clip.loadState != AudioDataLoadState.Loaded)
        {
            Debug.LogError("歌曲音频数据加载失败，无法开始播放", this);
            enabled = false;
            yield break;
        }

        // 5. 正式调度播放：此时引擎已预热、音频已就绪，PlayScheduled 采样级准时。
        BeginPlayback();
    }

    private void BeginPlayback()
    {
        playbackStarted = true;
        trackEnabled = true;
        trackReleaseNodeIndex = -1;

        float startSongTime =
            chartPlayer.BpmTimeline.BeatToSeconds(playbackStartBeat);
        double audioSeconds;
        if (playbackStartNodeIndex < 0 && playbackStartBeat <= 0f)
        {
            playbackStartPosition = OriginalPosition;
            playbackStartSongTime = -chartPlayer.TotalOffsetSeconds;
            audioSeconds = 0d;
        }
        else
        {
            playbackStartSongTime = startSongTime;
            playbackStartPosition = ResolvePlaybackStartPosition();

            audioSeconds = startSongTime + chartPlayer.TotalOffsetSeconds;
            double maxAudioSeconds =
                Math.Max(0d, audioSource.clip.length - 0.001d);
            if (audioSeconds < 0d || audioSeconds > maxAudioSeconds)
            {
                Debug.LogWarning(
                    $"开局拍点 {playbackStartBeat:0.###} 超出了音频可播放范围，已限制音频位置。",
                    this);
            }

        }

        // 轨道模拟必须在音频调度前完成，避免同步构建吞掉调度前置时间。
        currentActionMode?.PrepareForPlayback();
        double scheduledDspTime = playbackStartNodeIndex < 0 &&
            playbackStartBeat <= 0f
                ? songClock.Schedule(
                    ScheduleLead,
                    chartPlayer.TotalOffsetSeconds)
                : songClock.Seek(
                    ScheduleLead,
                    playbackStartSongTime);

        // dspTime 和 PlayScheduled 共用同一时钟；音频数据必须已加载，
        // 否则首次播放会比计划晚，而重生时因缓存已就绪反而能对齐。
        audioSource.Stop();
        audioSource.time = ClampAudioSeconds(
            audioSeconds,
            Math.Max(0d, audioSource.clip.length - 0.001d));
        audioSource.PlayScheduled(scheduledDspTime);

        currentActionMode?.Enter();
    }

    /// <summary>
    /// 暂停歌曲时钟与音频。调用方负责同时停住 Time.timeScale 与判定输入。
    /// 音频数据尚未开始播放（调度前置期）时也可以暂停。
    /// </summary>
    public bool PausePlayback()
    {
        if (!CanPause)
            return false;

        IsPaused = true;
        songClock.Pause();
        if (audioSource != null)
            audioSource.Pause();
        return true;
    }

    /// <summary>
    /// 用暂停时刻的歌曲时间重新调度音频与时钟：dspTime 在暂停期间仍在前进，
    /// 直接 UnPause 会让音频与谱面时间错位。调用方恢复 Time.timeScale 后再调用。
    /// </summary>
    public bool ResumePlayback()
    {
        if (!IsPaused)
            return false;

        IsPaused = false;
        double targetSongTime = songClock.SongTime;
        double scheduledDspTime = songClock.Resume(ScheduleLead);

        if (audioSource == null ||
            chartPlayer == null ||
            audioSource.clip == null)
            return true;

        double offsetSeconds = chartPlayer.TotalOffsetSeconds;
        double audioSeconds = targetSongTime + offsetSeconds;
        audioSource.Stop();
        if (audioSeconds < 0d)
        {
            // 暂停发生在开局负时间：音频从 0 秒起播，等歌曲时间追上 -Offset 后再出声。
            audioSource.time = 0f;
            audioSource.PlayScheduled(scheduledDspTime - audioSeconds);
        }
        else
        {
            audioSource.time = ClampAudioSeconds(
                audioSeconds,
                Math.Max(0d, audioSource.clip.length - 0.001d));
            audioSource.PlayScheduled(scheduledDspTime);
        }

        return true;
    }

    private static float ClampAudioSeconds(
        double audioSeconds,
        double maxAudioSeconds)
    {
        return (float)Math.Max(
            0d,
            Math.Min(audioSeconds, maxAudioSeconds));
    }

    void Update()
    {
        if (!playbackStarted || IsPaused)
            return;

        if (!songClock.AudioHasStarted)
            return;

        double songTime = SongTime;
        if (rewindState == RewindState.Waiting)
        {
            respawnDelayRemaining -= Time.unscaledDeltaTime;
            if (respawnDelayRemaining <= 0f)
                BeginRewindAnimation();
            return;
        }

        if (rewindState == RewindState.Playing)
        {
            UpdateRewindAnimation(Time.unscaledDeltaTime);
            return;
        }

        RecordMotion(songTime);
        basicJudgement.CaptureInput();
    }

    void FixedUpdate()
    {
        if (!playbackStarted ||
            IsPaused ||
            IsControlLocked ||
            !songClock.AudioHasStarted)
        {
            return;
        }

        double fixedSongTime = SongTime;
        ProcessDueNodes(fixedSongTime);
        if (IsControlLocked)
            return;

        basicJudgement.Tick(fixedSongTime);
        if (IsControlLocked)
            return;

        ReleaseTrackForUnconsumedDueNode(fixedSongTime);
        currentActionMode?.FixedTick(
            fixedSongTime,
            Time.fixedDeltaTime);
    }

    void OnEnable()
    {
        if (playbackStarted)
        {
            currentActionMode?.Enter();
            if (IsControlLocked)
                currentActionMode?.SetControlLocked(true);
        }
    }

    void OnDisable()
    {
        currentActionMode?.Exit();
    }

    void OnDestroy()
    {
        if (basicJudgement != null)
        {
            basicJudgement.JudgementResolved -= HandleJudgement;
        }
    }

    public bool SwitchActionMode(PlayerActionMode mode)
    {
        if (IsControlLocked)
            return false;

        if (!modesInitialized)
        {
            Debug.LogWarning("行动模式尚未初始化", this);
            return false;
        }

        if (mode == null || Array.IndexOf(actionModes, mode) < 0)
        {
            Debug.LogWarning("目标行动模式未注册到当前 Player", this);
            return false;
        }

        SwitchActionModeInternal(mode);
        return true;
    }

    public bool SwitchActionMode<T>() where T : PlayerActionMode
    {
        if (IsControlLocked)
            return false;

        foreach (PlayerActionMode mode in actionModes)
        {
            if (mode is T)
            {
                SwitchActionModeInternal(mode);
                return true;
            }
        }

        Debug.LogWarning($"当前 Player 没有 {typeof(T).Name} 行动模式", this);
        return false;
    }

    public void ReportBlockedDeath()
    {
        TriggerDeath(DeathReason.OutOfTrack, "脱轨后持续受阻");
    }

    /// <summary>由判定系统触发的死亡（连续空按 / 连续 Bad）。</summary>
    public void ReportJudgementDeath(DeathReason reason)
    {
        TriggerDeath(reason, DescribeDeath(reason));
    }

    private void TriggerDeath(DeathReason reason, string logMessage)
    {
        if (!playbackStarted || IsControlLocked || !songClock.AudioHasStarted)
            return;

        Debug.Log($"[死亡] {logMessage}");
        DeathOccurred?.Invoke(reason);
        BeginDeathRewind();
    }

    private static string DescribeDeath(DeathReason reason)
    {
        return reason switch
        {
            DeathReason.Miss => "Miss",
            DeathReason.ClickTooFast => "连续空按三次",
            DeathReason.ContinuousBad => "连续 Bad 三次",
            DeathReason.OutOfTrack => "脱轨后持续受阻",
            _ => reason.ToString(),
        };
    }

    private void HandleJudgement(JudgementResult result)
    {
        if (!playbackStarted ||
            !result.HasNote ||
            nodes == null ||
            result.NoteIndex < 0 ||
            result.NoteIndex >= nodes.Count ||
            nodes[result.NoteIndex] == null)
            return;

        if (result.Grade != JudgementGrade.Perfect &&
            result.Grade != JudgementGrade.Great &&
            result.Grade != JudgementGrade.Bad &&
            result.Grade != JudgementGrade.Miss)
        {
            Debug.LogError(
                $"[判定] 已忽略未知判定结果：{result.Grade}",
                this);
            return;
        }

        if (result.IsSuccessfulHit)
        {
            basicJudgementFeedback?.ShowTimingSuccess(result);
            PlayJudgementSuccessSound();
            AttachTrack();
            if (!GameSettings.SisyphusMode &&
                nodes[result.NoteIndex].action == NodeAction.Respawn)
            {
                latestRespawnNodeIndex = result.NoteIndex;
            }
            return;
        }

        if (result.Grade == JudgementGrade.Miss)
        {
            // 最后一个可判定节点 Miss：不再回溯，交给结算按时间收尾（该节点仍计为 Miss）。
            if (basicJudgement.NextPendingNodeIndex == -1)
                return;
            TriggerDeath(DeathReason.Miss, "Miss，启动回溯");
            return;
        }

        // Bad：回到轨道继续跟轨，但不算判定成功
        //（不播成功音效、不刷新重生点），连续 Bad 的死亡仍由 BasicJudgement 计数。
        // 长按提前松开（Derail）则相反：判 Bad 并脱轨，等待在下一节点窗口内交互恢复。
        if (result.Derail)
            ReleaseTrackNow(result.SongTime);
        else
            AttachTrack();
    }

    /// <summary>在当前歌曲时间脱轨（长按提前松开）。不关联具体节点，自由落体从当前轨道位置开始。</summary>
    private void ReleaseTrackNow(double songTime)
    {
        trackEnabled = false;
        trackReleaseNodeIndex = -1;
        trackReleaseSongTime = songTime;
    }

    private void AttachTrack()
    {
        trackEnabled = true;
        trackReleaseNodeIndex = -1;
    }

    /// <summary>
    /// 把音乐与判定音效路由到 AudioMixer 的 Music / SFX 分组，并准备好独立的 SFX 音源。
    /// 若 mixer 未配置（Resources 里没有 MainMixer），则静默降级为默认输出，不影响播放。
    /// </summary>
    private void ConfigureAudioRouting()
    {
        if (GameAudio.MusicGroup != null)
            audioSource.outputAudioMixerGroup = GameAudio.MusicGroup;

        sfxSource = ResolveSfxSource();
        if (sfxSource != null)
        {
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            if (GameAudio.SfxGroup != null)
                sfxSource.outputAudioMixerGroup = GameAudio.SfxGroup;
        }
    }

    /// <summary>复用 Player 下已有的 SFX 音源，否则创建一个持久音源（判定等短音效专用）。</summary>
    private AudioSource ResolveSfxSource()
    {
        Transform child = transform.Find("SFX");
        if (child != null)
        {
            AudioSource existing = child.GetComponent<AudioSource>();
            if (existing != null)
                return existing;
        }

        var sfxObject = new GameObject("SFX");
        sfxObject.transform.SetParent(transform, false);
        return sfxObject.AddComponent<AudioSource>();
    }

    private void PlayJudgementSuccessSound()
    {
        AudioClip clip = GameSettings.JudgementSuccessClip;
        if (clip == null)
        {
            if (!judgementClipMissingReported)
            {
                judgementClipMissingReported = true;
                Debug.LogWarning(
                    "[判定] 判定成功音效未配置：请在 GameSettings 的 Judgement Success Clip 字段赋值。",
                    this);
            }
            return;
        }

        if (sfxSource != null)
            sfxSource.PlayOneShot(clip);
    }

    private void ReleaseTrack(int nodeIndex, double songTime)
    {
        trackEnabled = false;
        trackReleaseNodeIndex = nodeIndex;
        trackReleaseSongTime = songTime;
    }

    private void ReleaseTrackForUnconsumedDueNode(double songTime)
    {
        if (!trackEnabled ||
            !basicJudgement.TryGetUnresolvedPendingNoteAtOrBefore(
                songTime,
                out int nodeIndex,
                out double noteSongTime))
        {
            return;
        }

        ReleaseTrack(nodeIndex, noteSongTime);
    }

    private void BeginDeathRewind()
    {
        double deathSongTime = SongTime;
        if (!TryBuildCheckpoint(
            deathSongTime,
            out int checkpointNodeIndex,
            out Vector2 checkpointPosition,
            out double checkpointSongTime))
            return;

        rewindCheckpointNodeIndex = checkpointNodeIndex;
        rewindCheckpointPosition = checkpointPosition;
        rewindCheckpointRotation = OriginalRotation;
        rewindCheckpointSongTime = checkpointSongTime;
        rewindStartSongTime = deathSongTime;
        respawnDelayRemaining = Mathf.Max(0f, RespawnDelaySeconds);
        rewindElapsed = 0f;
        rewindState = RewindState.Waiting;
        trackEnabled = false;

        basicJudgement.Pause();
        currentActionMode?.SetControlLocked(true);

        if (audioSource != null && audioSource.isPlaying)
            audioSource.Pause();

        if (playerRenderer != null)
            playerRendererColor = playerRenderer.color;
    }

    private void BeginRewindAnimation()
    {
        BuildRewindPath();
        rewindElapsed = 0f;

        if (rewindPath.Count == 0 ||
            RewindDurationSeconds <= 0.001f)
        {
            CompleteDeathRewind();
            return;
        }

        rewindState = RewindState.Playing;
        ApplyRewindVisual(0f);
    }

    private void UpdateRewindAnimation(float unscaledDeltaTime)
    {
        rewindElapsed += Mathf.Max(0f, unscaledDeltaTime);
        float progress = Mathf.Clamp01(
            rewindElapsed / Mathf.Max(0.01f, RewindDurationSeconds));

        ApplyRewindVisual(progress);
        if (progress >= 1f)
            CompleteDeathRewind();
    }

    private void CompleteDeathRewind()
    {
        if (rewindState == RewindState.None)
            return;

        ReviveCount++;
        RestoreRendererColor();
        RespawnToLatestCheckpoint();
        currentActionMode?.SetControlLocked(false);
        rewindState = RewindState.None;
        respawnDelayRemaining = 0f;
        rewindElapsed = 0f;
        rewindPath.Clear();
    }

    private void RecordMotion(double songTime)
    {
        double interval = 1d / Mathf.Max(1, MotionSamplesPerSecond);
        if (songTime - lastRecordedSongTime < interval)
            return;

        recordedMotion.Add(new MotionSample(
            songTime,
            transform.position,
            transform.localRotation));
        lastRecordedSongTime = songTime;

        double historyStart = songTime - Mathf.Max(1f, MotionHistorySeconds);
        int removeCount = 0;
        while (removeCount < recordedMotion.Count &&
               recordedMotion[removeCount].SongTime < historyStart)
            removeCount++;

        if (removeCount > 0)
            recordedMotion.RemoveRange(0, removeCount);
    }

    private void BuildRewindPath()
    {
        rewindPath.Clear();
        rewindPath.Add(new MotionSample(
            rewindCheckpointSongTime,
            rewindCheckpointPosition,
            rewindCheckpointRotation));

        foreach (MotionSample sample in recordedMotion)
        {
            if (sample.SongTime <= rewindCheckpointSongTime ||
                sample.SongTime >= rewindStartSongTime)
                continue;

            rewindPath.Add(sample);
        }

        rewindPath.Add(new MotionSample(
            rewindStartSongTime,
            transform.position,
            transform.localRotation));
    }

    private void ApplyRewindVisual(float progress)
    {
        MotionSample sample = SampleRewindPath(progress);
        if (currentActionMode != null)
            currentActionMode.SetRewindPose(sample.Position, sample.Rotation);
        else
            transform.SetPositionAndRotation(
                new Vector3(
                    sample.Position.x,
                    sample.Position.y,
                    transform.position.z),
                sample.Rotation);

        if (playerRenderer == null)
            return;

        float pulse = Mathf.PingPong(
            rewindElapsed * Mathf.Max(0f, RewindPulseFrequency),
            1f);
        Color color = Color.Lerp(playerRendererColor, RewindTint, 0.65f);
        color.a = playerRendererColor.a * Mathf.Lerp(0.35f, 1f, pulse);
        playerRenderer.color = color;
    }

    private MotionSample SampleRewindPath(float progress)
    {
        double targetSongTime = rewindStartSongTime +
            (rewindCheckpointSongTime - rewindStartSongTime) * progress;

        for (int i = 0; i < rewindPath.Count - 1; i++)
        {
            MotionSample from = rewindPath[i];
            MotionSample to = rewindPath[i + 1];
            if (targetSongTime > to.SongTime)
                continue;

            double span = to.SongTime - from.SongTime;
            float localProgress = span <= 0d
                ? 1f
                : (float)((targetSongTime - from.SongTime) / span);
            localProgress = Mathf.Clamp01(localProgress);

            return new MotionSample(
                targetSongTime,
                Vector2.Lerp(from.Position, to.Position, localProgress),
                Quaternion.Slerp(from.Rotation, to.Rotation, localProgress));
        }

        return rewindPath[rewindPath.Count - 1];
    }

    private void RestoreRendererColor()
    {
        if (playerRenderer != null)
            playerRenderer.color = playerRendererColor;
    }

    private bool TryBuildCheckpoint(
        double deathSongTime,
        out int checkpointNodeIndex,
        out Vector2 checkpointPosition,
        out double checkpointSongTime)
    {
        if (GameSettings.SisyphusMode)
        {
            return TryBuildSisyphusCheckpoint(
                deathSongTime,
                out checkpointNodeIndex,
                out checkpointPosition,
                out checkpointSongTime);
        }

        bool hasCheckpoint =
            nodes != null &&
            latestRespawnNodeIndex >= 0 &&
            latestRespawnNodeIndex < nodes.Count &&
            chartPlayer != null &&
            chartPlayer.BpmTimeline != null;

        checkpointNodeIndex = hasCheckpoint ? latestRespawnNodeIndex : -1;
        checkpointPosition = hasCheckpoint
            ? nodes[checkpointNodeIndex].position
            : playbackStartPosition;
        checkpointSongTime =
            hasCheckpoint &&
            chartPlayer != null &&
            chartPlayer.BpmTimeline != null
                ? chartPlayer.BpmTimeline.BeatToSeconds(
                    nodes[checkpointNodeIndex].beat)
                : playbackStartSongTime;
        return playbackStarted;
    }

    /// <summary>
    /// 西西弗斯模式：忽略所有 Respawn 节点，回溯到「死亡时刻 - 4 秒」之前的最后一个节点。
    /// 该节点视为已判定（由 <see cref="BasicJudgement.ResetFromCheckpoint"/> 保证不重复判定）；
    /// 位置优先取完美轨道采样，避免节点 Y 与轨道不一致导致重生偏离。
    /// 若死亡时还不足 4 秒，则回退到本次播放起点。
    /// </summary>
    private bool TryBuildSisyphusCheckpoint(
        double deathSongTime,
        out int checkpointNodeIndex,
        out Vector2 checkpointPosition,
        out double checkpointSongTime)
    {
        checkpointNodeIndex = -1;
        checkpointPosition = playbackStartPosition;
        checkpointSongTime = playbackStartSongTime;

        if (!playbackStarted ||
            nodes == null ||
            nodes.Count == 0 ||
            chartPlayer == null ||
            chartPlayer.BpmTimeline == null)
        {
            return playbackStarted;
        }

        BpmTimeline timeline = chartPlayer.BpmTimeline;
        double cutoff = deathSongTime - SisyphusRewindSeconds;

        // 取「不晚于 4 秒前」的最后一个节点（节点按 beat 升序）。
        int index = -1;
        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null)
                continue;

            double nodeSongTime = timeline.BeatToSeconds(node.beat);
            if (nodeSongTime > cutoff)
                break;

            index = i;
        }

        // 不要回退到本次播放起点之前。
        if (index < playbackStartNodeIndex)
            index = playbackStartNodeIndex;

        // 不要越过「下一个未判定节点」：否则脱轨后拖很久再死，
        // 会把漏掉的音符直接标成已判（白送判定）。
        int pendingIndex = basicJudgement != null
            ? basicJudgement.NextPendingNodeIndex
            : -1;
        if (pendingIndex >= 0)
            index = Mathf.Min(index, pendingIndex - 1);

        if (index < playbackStartNodeIndex)
            index = playbackStartNodeIndex;

        if (index < 0 || index >= nodes.Count || nodes[index] == null)
            return playbackStarted;

        // 不要停在长按头上：否则尾判会退化成普通点击；往前退一个节点，让长按完整重来。
        int minIndex = Mathf.Max(0, playbackStartNodeIndex);
        while (index > minIndex)
        {
            NodeData candidate = nodes[index];
            if (candidate != null && !candidate.IsHold)
                break;
            index--;
        }

        NodeData checkpointNode = nodes[index];
        if (checkpointNode == null)
            return playbackStarted;

        checkpointNodeIndex = index;
        checkpointSongTime = timeline.BeatToSeconds(checkpointNode.beat);
        checkpointPosition = checkpointNode.position;

        PerfectRoute route = chartPlayer.CreateBakedRoute();
        if (route != null &&
            route.TrySampleAt(
                checkpointSongTime,
                out PerfectRouteSample sample))
        {
            checkpointPosition = sample.Position;
        }

        return true;
    }

    private void ResolvePlaybackStartBeat()
    {
        playbackStartBeat = 0f;
        playbackStartPosition = OriginalPosition;
        playbackStartNodeIndex = -1;

        if (chartPlayer == null ||
            chartPlayer.BpmTimeline == null)
            return;

#if UNITY_EDITOR
        ChartPlayer.TryConsumeEditorPlayStartBeat(
            chartPlayer,
            out playbackStartBeat);
#endif

        AudioClip clip = chartPlayer.Clip;
        if (clip == null)
            return;

        float maxAudioSeconds = Mathf.Max(
            0f,
            clip.length - 0.001f - chartPlayer.TotalOffsetSeconds);
        float maxBeat = chartPlayer.BpmTimeline.SecondsToBeat(maxAudioSeconds);
        float clampedBeat = Mathf.Clamp(
            playbackStartBeat,
            0f,
            Mathf.Max(0f, maxBeat));
        if (!Mathf.Approximately(clampedBeat, playbackStartBeat))
        {
            Debug.LogWarning(
                $"红轴 {playbackStartBeat:0.###} 超出谱面可播放范围，已限制到 {clampedBeat:0.###}。",
                this);
            playbackStartBeat = clampedBeat;
        }

        if (chartPlayer.Nodes == null)
            return;

        for (int i = chartPlayer.Nodes.Count - 1; i >= 0; i--)
        {
            NodeData node = chartPlayer.Nodes[i];
            if (node == null || node.beat >= playbackStartBeat)
                continue;

            playbackStartNodeIndex = i;
            playbackStartBeat = node.beat;
            break;
        }
    }

    private void InitializeNodeQueues()
    {
        nextDueNodeIndex = Mathf.Clamp(
            playbackStartNodeIndex + 1,
            0,
            nodes?.Count ?? 0);
        latestRespawnNodeIndex = -1;

        if (nodes == null)
            return;

        for (int i = 0; i < nextDueNodeIndex; i++)
        {
            if (!GameSettings.SisyphusMode &&
                nodes[i] != null &&
                nodes[i].action == NodeAction.Respawn)
            {
                latestRespawnNodeIndex = i;
            }
        }
    }

    private Vector2 ResolvePlaybackStartPosition()
    {
        if (nodes != null &&
            playbackStartNodeIndex >= 0 &&
            playbackStartNodeIndex < nodes.Count &&
            nodes[playbackStartNodeIndex] != null)
            return nodes[playbackStartNodeIndex].position;

        if (playbackStartBeat <= 0f ||
            nodes == null ||
            nodes.Count == 0)
            return OriginalPosition;

        var baseline = new ChartMotionTimeline(
            OriginalPosition,
            -chartPlayer.TotalOffsetSeconds,
            nodes,
            chartPlayer.BpmTimeline);
        return baseline.Sample(
            chartPlayer.BpmTimeline.BeatToSeconds(playbackStartBeat));
    }

    private void ProcessDueNodes(double songTime)
    {
        if (nodes == null || nodes.Count == 0 ||
            chartPlayer == null || chartPlayer.BpmTimeline == null ||
            !songClock.AudioHasStarted)
            return;

        while (nextDueNodeIndex < nodes.Count)
        {
            NodeData node = nodes[nextDueNodeIndex];
            if (node == null)
            {
                nextDueNodeIndex++;
                continue;
            }

            double nodeSongTime =
                chartPlayer.BpmTimeline.BeatToSeconds(node.beat);
            if (songTime < nodeSongTime)
                break;

            int nodeIndex = nextDueNodeIndex;

            if (!GameSettings.SisyphusMode &&
                node.action == NodeAction.Respawn &&
                node.auto)
            {
                latestRespawnNodeIndex = nodeIndex;
            }

            nextDueNodeIndex++;
            if (IsControlLocked)
                return;
        }
    }

    private void RespawnToLatestCheckpoint()
    {
        if (!playbackStarted || audioSource == null ||
            chartPlayer == null)
            return;

        int checkpointNodeIndex = rewindCheckpointNodeIndex;
        Vector2 checkpointPosition = rewindCheckpointPosition;
        double checkpointSongTime = rewindCheckpointSongTime;

        double audioSeconds =
            checkpointSongTime + chartPlayer.TotalOffsetSeconds;
        double maxAudioSeconds = Math.Max(0d, audioSource.clip.length - 0.001d);
        audioSeconds = Math.Max(0d, Math.Min(audioSeconds, maxAudioSeconds));

        audioSource.Stop();
        audioSource.time = (float)audioSeconds;

        int resetNodeIndex = checkpointNodeIndex >= 0
            ? checkpointNodeIndex
            : playbackStartNodeIndex;
        basicJudgement.ResetFromCheckpoint(resetNodeIndex);

        currentActionMode?.RespawnTo(
            checkpointPosition,
            checkpointSongTime,
            checkpointNodeIndex);

        trackEnabled = true;
        trackReleaseNodeIndex = -1;
        nextDueNodeIndex = resetNodeIndex + 1;
        respawnDelayRemaining = 0f;
        recordedMotion.Clear();
        lastRecordedSongTime = double.NegativeInfinity;
        double scheduledDspTime =
            songClock.Seek(ScheduleLead, checkpointSongTime);
        audioSource.PlayScheduled(scheduledDspTime);
    }

    private void InitializeActionModes()
    {
        actionModes = GetComponents<PlayerActionMode>();
        if (actionModes.Length == 0)
        {
            Debug.LogError("Player 没有配置任何行动模式", this);
            modesInitialized = true;
            return;
        }

        foreach (PlayerActionMode mode in actionModes)
            mode.Bind(this);

        PlayerActionMode initialMode = defaultActionMode;
        if (initialMode == null || Array.IndexOf(actionModes, initialMode) < 0)
        {
            if (defaultActionMode != null)
                Debug.LogWarning("默认行动模式不在当前 Player 的模式列表中，已使用第一个可用模式", this);

            foreach (PlayerActionMode mode in actionModes)
            {
                if (mode is PhysicsActionMode)
                {
                    initialMode = mode;
                    break;
                }
            }

            if (initialMode == null || Array.IndexOf(actionModes, initialMode) < 0)
                initialMode = actionModes[0];
        }

        currentActionMode = initialMode;
        modesInitialized = true;
    }

    private void SwitchActionModeInternal(PlayerActionMode nextMode)
    {
        if (nextMode == null || nextMode == currentActionMode)
            return;

        PlayerActionMode previousMode = currentActionMode;
        if (playbackStarted)
            previousMode?.Exit();

        currentActionMode = nextMode;

        if (playbackStarted)
            currentActionMode.Enter();

        ActionModeChanged?.Invoke(previousMode, currentActionMode);
    }
}
