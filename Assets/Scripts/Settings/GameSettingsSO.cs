using UnityEngine;

[CreateAssetMenu(
    menuName = "Rhythm/Game Settings",
    fileName = "GameSettings")]
public sealed class GameSettingsSO : ScriptableObject
{
    public const string DefaultResourcesPath = "GameSettings";

    private static GameSettingsSO defaultSettings;

    [Header("Judgement")]
    [SerializeField, Range(0.02f, 0.2f)]
    private float perfectWindowSeconds = 0.06f;

    [SerializeField, Range(0.04f, 0.3f)]
    private float greatWindowSeconds = 0.14f;

    [SerializeField, Range(0.16f, 0.4f)]
    private float badWindowSeconds = 0.24f;

    [Header("Auto Play")]
    [SerializeField] private bool autoModeEnabled;

    [Tooltip("正值延后，负值提前；运行时会限制在 Great 判定窗内。")]
    [SerializeField, Range(-300, 300)]
    private int autoPlayOffsetMilliseconds;

    [Header("Difficulty")]
    [Tooltip("西西弗斯模式：所有 Respawn 节点不再保存检查点；死亡后回溯到「死亡时刻 - 4 秒」之前的最后一个节点，" +
             "该节点视为已判定、不需要重复判定。")]
    [SerializeField] private bool sisyphusMode;

    [Header("Playback")]
    [SerializeField, Min(0f)] private float scheduleLeadSeconds = 0.15f;

    [Header("Offset")]
    [Tooltip("设备偏移（音频/输入延迟补偿），单位为毫秒；对全部谱面生效。正值让谱面整体晚于音乐。")]
    [SerializeField, Range(-300, 500)]
    private int deviceOffsetMilliseconds;

    [Header("Death Rewind")]
    [SerializeField, Min(0f)] private float respawnDelaySeconds = 0.35f;
    [SerializeField, Min(0.01f)] private float rewindDurationSeconds = 0.65f;
    [SerializeField, Min(1)] private int motionSamplesPerSecond = 30;
    [SerializeField, Min(1f)] private float motionHistorySeconds = 30f;
    [SerializeField] private Color rewindTint =
        new Color(0.35f, 0.85f, 1f, 1f);
    [SerializeField, Min(0f)] private float rewindPulseFrequency = 18f;

    [Header("Physics")]
    [Tooltip("Jump 节点的默认起跳速度；节点 strength 为 0 时使用。")]
    [SerializeField, Min(0.1f)] private float jumpVelocity = 8f;
    [SerializeField, Min(0f)] private float gravityScale = 3f;
    [Tooltip("空中旋转角速度，单位为度/秒。")]
    [SerializeField] private float angularSpeed = 220f;
    [Tooltip("FastFall 节点的默认向重力方向速度脉冲；节点 strength 为 0 时使用。")]
    [SerializeField, Min(0f)]
    private float fastFallImpulse = 60f;
    [SerializeField, Min(1f)] private float fallDeathDistance = 12f;
    [SerializeField] private LayerMask groundLayers = ~0;
    [SerializeField] private LayerMask blockingLayers = 1 << 6;
    [SerializeField, Min(0.01f)] private float blockedCheckWindow = 0.12f;
    [SerializeField, Min(0.0001f)] private float minMoveDistance = 0.001f;
    [SerializeField, Min(0f)] private float collisionSkin = 0.002f;
    [SerializeField, Min(0.001f)] private float groundProbeDistance = 0.03f;

    [Header("Judgement Feedback")]
    [SerializeField, Range(0.1f, 5f)] private float sizeMultiplier = 1f;
    [SerializeField, Min(0.0001f)]
    private float worldUnitsPerReferencePixel = 0.01f;
    [SerializeField, Min(0f)] private float perfectDiamondSize = 42f;
    [SerializeField, Min(0f)] private float greatDiamondSize = 36f;
    [SerializeField, Min(0f)] private float missDiamondSize = 30f;
    [SerializeField, Min(0f)] private float shardSize = 13f;
    [SerializeField, Min(0f)] private float shardDistance = 74f;
    [SerializeField] private Vector2 crossSize = new Vector2(64f, 10f);
    [Tooltip("判定成功（Perfect / Great）时播放的音效。")]
    [SerializeField] private AudioClip judgementSuccessClip;

    [Header("Ruler（标尺模式）")]
    [Tooltip("开启后，在 Editor 与 GamePlay 中都以「曼哈顿折线」显示相邻节点之间的 Y 差与 Beat 差。" +
             "竖直虚线表示 Y 差，水平实线表示 Beat 差。")]
    [SerializeField] private bool rulerMode;

    [Tooltip("竖直虚线（表示 Y 差）的颜色。")]
    [SerializeField] private Color rulerDashColor =
        new Color(1f, 0.85f, 0.25f, 0.9f);

    [Tooltip("水平实线（表示 Beat 差）的颜色。")]
    [SerializeField] private Color rulerSolidColor =
        new Color(0.3f, 0.85f, 1f, 0.9f);

    [Tooltip("标尺标签（Y 差 / Beat 差）的颜色。")]
    [SerializeField] private Color rulerLabelColor =
        new Color(1f, 1f, 1f, 0.95f);

    [Tooltip("标尺括弧分组（横线 + 两端竖线，连续相同 Beat 间隔时）的颜色。")]
    [SerializeField] private Color rulerBracketColor =
        new Color(0.85f, 0.5f, 1f, 0.9f);

    [Header("Rhythm Mode（节奏模式）")]
    [Tooltip("开启后，在游玩时于屏幕下方居中显示滚动节奏条；仅显示，不改变原游戏流程。")]
    [SerializeField] private bool rhythmModeEnabled;

    [Tooltip("节奏条显示的未来拍数窗口：判定线（0ms）在最左，最右为当前拍 + 该拍数。")]
    [SerializeField, Min(1f)] private float rhythmModeLookaheadBeats = 5f;

    [Header("Video")]
    [Tooltip("目标帧率上限；0 表示不限帧。")]
    [SerializeField, Min(0)] private int targetFrameRate = 60;

    [Tooltip("窗口分辨率；0 表示使用系统当前（原生）分辨率。")]
    [SerializeField, Min(0)] private int resolutionWidth;
    [SerializeField, Min(0)] private int resolutionHeight;

    [Tooltip("显示模式：Windowed / FullScreenWindow（无边框全屏）/ ExclusiveFullScreen（独占全屏）。")]
    [SerializeField] private FullScreenMode displayMode = FullScreenMode.FullScreenWindow;

    [Header("Audio")]
    [SerializeField, Range(0f, 1f)] private float masterVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float musicVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;

    [Header("HUD Toggles")]
    [SerializeField] private bool showConsole = true;
    [SerializeField] private bool showTimeDeath = true;
    [SerializeField] private bool showCombo = true;
    [SerializeField] private bool showVignette = true;
    [SerializeField] private bool showComboLevelUpEffect = true;

    public float PerfectWindowSeconds => perfectWindowSeconds;
    public float GreatWindowSeconds => greatWindowSeconds;
    public float BadWindowSeconds => badWindowSeconds;

    public bool AutoModeEnabled
    {
        get => autoModeEnabled;
        set => autoModeEnabled = value;
    }

    public int AutoPlayOffsetMilliseconds
    {
        get => autoPlayOffsetMilliseconds;
        set
        {
            int limit = Mathf.FloorToInt(greatWindowSeconds * 1000f);
            autoPlayOffsetMilliseconds =
                Mathf.Clamp(value, -limit, limit);
        }
    }

    public bool SisyphusMode
    {
        get => sisyphusMode;
        set => sisyphusMode = value;
    }

    public float ScheduleLeadSeconds => scheduleLeadSeconds;

    public int DeviceOffsetMilliseconds
    {
        get => deviceOffsetMilliseconds;
        set => deviceOffsetMilliseconds = Mathf.Clamp(value, -300, 500);
    }

    public float DeviceOffsetSeconds => deviceOffsetMilliseconds / 1000f;
    public float RespawnDelaySeconds => respawnDelaySeconds;
    public float RewindDurationSeconds => rewindDurationSeconds;
    public int MotionSamplesPerSecond => motionSamplesPerSecond;
    public float MotionHistorySeconds => motionHistorySeconds;
    public Color RewindTint => rewindTint;
    public float RewindPulseFrequency => rewindPulseFrequency;

    public float JumpVelocity => jumpVelocity;
    public float GravityScale => gravityScale;
    public float AngularSpeed => angularSpeed;
    public float FastFallImpulse => fastFallImpulse;
    public float FallDeathDistance => fallDeathDistance;
    public LayerMask GroundLayers => groundLayers;
    public LayerMask BlockingLayers => blockingLayers;
    public float BlockedCheckWindow => blockedCheckWindow;
    public float MinMoveDistance => minMoveDistance;
    public float CollisionSkin => collisionSkin;
    public float GroundProbeDistance => groundProbeDistance;

    public float SizeMultiplier
    {
        get => sizeMultiplier;
        set => sizeMultiplier = value;
    }

    public float WorldUnitsPerReferencePixel =>
        worldUnitsPerReferencePixel;
    public float PerfectDiamondSize => perfectDiamondSize;
    public float GreatDiamondSize => greatDiamondSize;
    public float MissDiamondSize => missDiamondSize;
    public float ShardSize => shardSize;
    public float ShardDistance => shardDistance;
    public Vector2 CrossSize => crossSize;
    public AudioClip JudgementSuccessClip => judgementSuccessClip;

    public bool RulerMode
    {
        get => rulerMode;
        set => rulerMode = value;
    }

    public Color RulerDashColor => rulerDashColor;
    public Color RulerSolidColor => rulerSolidColor;
    public Color RulerLabelColor => rulerLabelColor;
    public Color RulerBracketColor => rulerBracketColor;

    public bool RhythmModeEnabled
    {
        get => rhythmModeEnabled;
        set => rhythmModeEnabled = value;
    }

    public float RhythmModeLookaheadBeats => rhythmModeLookaheadBeats;

    public int TargetFrameRate
    {
        get => targetFrameRate;
        set => targetFrameRate = Mathf.Max(0, value);
    }

    public int ResolutionWidth
    {
        get => resolutionWidth;
        set => resolutionWidth = Mathf.Max(0, value);
    }

    public int ResolutionHeight
    {
        get => resolutionHeight;
        set => resolutionHeight = Mathf.Max(0, value);
    }

    public FullScreenMode DisplayMode
    {
        get => displayMode;
        set => displayMode = value;
    }

    public float MasterVolume
    {
        get => masterVolume;
        set => masterVolume = Mathf.Clamp01(value);
    }

    public float MusicVolume
    {
        get => musicVolume;
        set => musicVolume = Mathf.Clamp01(value);
    }

    public float SfxVolume
    {
        get => sfxVolume;
        set => sfxVolume = Mathf.Clamp01(value);
    }

    public bool ShowConsole
    {
        get => showConsole;
        set => showConsole = value;
    }

    public bool ShowTimeDeath
    {
        get => showTimeDeath;
        set => showTimeDeath = value;
    }

    public bool ShowCombo
    {
        get => showCombo;
        set => showCombo = value;
    }

    public bool ShowVignette
    {
        get => showVignette;
        set => showVignette = value;
    }

    public bool ShowComboLevelUpEffect
    {
        get => showComboLevelUpEffect;
        set => showComboLevelUpEffect = value;
    }

    public static GameSettingsSO LoadDefault()
    {
        if (defaultSettings != null)
            return defaultSettings;

        defaultSettings =
            Resources.Load<GameSettingsSO>(DefaultResourcesPath);
        if (defaultSettings == null)
        {
            Debug.LogWarning(
                $"未找到 Resources/{DefaultResourcesPath}，GameSettings 将使用内存默认值。");
            defaultSettings = CreateInstance<GameSettingsSO>();
            defaultSettings.hideFlags =
                HideFlags.DontSave | HideFlags.HideAndDontSave;
        }

        defaultSettings.Validate();
        return defaultSettings;
    }

    private void OnValidate()
    {
        Validate();
    }

    public void Validate()
    {
        perfectWindowSeconds =
            Mathf.Clamp(perfectWindowSeconds, 0.02f, 0.2f);
        greatWindowSeconds = Mathf.Clamp(
            Mathf.Max(perfectWindowSeconds, greatWindowSeconds),
            0.04f,
            0.3f);
        badWindowSeconds = Mathf.Clamp(
            Mathf.Max(greatWindowSeconds, badWindowSeconds),
            0.16f,
            0.4f);

        int autoPlayLimit =
            Mathf.FloorToInt(greatWindowSeconds * 1000f);
        autoPlayOffsetMilliseconds = Mathf.Clamp(
            autoPlayOffsetMilliseconds,
            -autoPlayLimit,
            autoPlayLimit);

        scheduleLeadSeconds = Mathf.Max(0f, scheduleLeadSeconds);
        deviceOffsetMilliseconds = Mathf.Clamp(
            deviceOffsetMilliseconds, -300, 500);

        respawnDelaySeconds = Mathf.Max(0f, respawnDelaySeconds);
        rewindDurationSeconds =
            Mathf.Max(0.01f, rewindDurationSeconds);
        motionSamplesPerSecond = Mathf.Max(1, motionSamplesPerSecond);
        motionHistorySeconds = Mathf.Max(1f, motionHistorySeconds);
        rewindPulseFrequency =
            Mathf.Max(0f, rewindPulseFrequency);

        jumpVelocity = Mathf.Max(0.1f, jumpVelocity);
        gravityScale = Mathf.Max(0f, gravityScale);
        fastFallImpulse = Mathf.Max(0f, fastFallImpulse);
        fallDeathDistance = Mathf.Max(1f, fallDeathDistance);
        blockedCheckWindow = Mathf.Max(0.01f, blockedCheckWindow);
        minMoveDistance = Mathf.Max(0.0001f, minMoveDistance);
        collisionSkin = Mathf.Max(0f, collisionSkin);
        groundProbeDistance =
            Mathf.Max(0.001f, groundProbeDistance);

        sizeMultiplier = Mathf.Clamp(sizeMultiplier, 0.1f, 5f);
        worldUnitsPerReferencePixel =
            Mathf.Max(0.0001f, worldUnitsPerReferencePixel);
        perfectDiamondSize = Mathf.Max(0f, perfectDiamondSize);
        greatDiamondSize = Mathf.Max(0f, greatDiamondSize);
        missDiamondSize = Mathf.Max(0f, missDiamondSize);
        shardSize = Mathf.Max(0f, shardSize);
        shardDistance = Mathf.Max(0f, shardDistance);
        crossSize = Vector2.Max(Vector2.zero, crossSize);

        rhythmModeLookaheadBeats =
            Mathf.Max(1f, rhythmModeLookaheadBeats);

        targetFrameRate = Mathf.Max(0, targetFrameRate);
        resolutionWidth = Mathf.Max(0, resolutionWidth);
        resolutionHeight = Mathf.Max(0, resolutionHeight);
        masterVolume = Mathf.Clamp01(masterVolume);
        musicVolume = Mathf.Clamp01(musicVolume);
        sfxVolume = Mathf.Clamp01(sfxVolume);
    }
}
