using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

public class BasicJudgement : MonoBehaviour
{
    [System.NonSerialized] private float perfectWindowSeconds;
    [System.NonSerialized] private float greatWindowSeconds;
    [System.NonSerialized] private float badWindowSeconds;
    [System.NonSerialized] private bool settingsApplied;
    private readonly struct PressEvent
    {
        public PressEvent(
            double songTime,
            KeyControl key,
            bool isTouch,
            bool isAuto)
        {
            SongTime = songTime;
            Key = key;
            IsTouch = isTouch;
            IsAuto = isAuto;
        }

        public double SongTime { get; }
        public KeyControl Key { get; }
        public bool IsTouch { get; }
        public bool IsAuto { get; }
    }

    private Player player;
    private BasicJudgementFeedback feedback;
    private IReadOnlyList<NodeData> nodes;
    private double[] noteTimes;
    private bool[] judged;
    private int nextPendingNodeIndex;
    private bool blocked;
    private readonly Queue<PressEvent> pendingPresses =
        new Queue<PressEvent>();
    private readonly Queue<double> pendingReleaseTimes =
        new Queue<double>();
    private bool holdActive;
    private int holdNodeIndex = -1;
    private KeyControl holdKey;
    private bool holdIsTouch;
    private int consecutiveEmptyPresses;
    private int consecutiveBads;
    private int combo;
    private int perfectCombo;
    private int maxCombo;
    private int maxPerfectCombo;
    private const int ConsecutiveFailureLimit = 3;
    public float GreatWindowSeconds
    {
        get
        {
            EnsureSettings();
            return greatWindowSeconds;
        }
    }

    public event Action<JudgementResult> JudgementResolved;
    public event Action InputPressed;
    public event Action<int> EmptyPressed;

    /// <summary>最后一个可判定节点以非 Miss 判定结算（歌曲结束）时触发；Miss 走死亡回溯、不会结束。</summary>
    public event Action AllNotesResolved;

    /// <summary>下一个待判定节点的索引；没有待判节点（已全部消费）时为 -1。</summary>
    public int NextPendingNodeIndex => nextPendingNodeIndex;

    /// <summary>连续判定成功（Perfect / Great）次数。</summary>
    public int Combo => combo;

    /// <summary>连续 Perfect 次数。</summary>
    public int PerfectCombo => perfectCombo;

    /// <summary>本次游玩达到的最高连击（跨死亡回溯累计，不会被回溯重置）。</summary>
    public int MaxCombo => maxCombo;

    /// <summary>本次游玩达到的最高 Perfect 连击（跨死亡回溯累计）。</summary>
    public int MaxPerfectCombo => maxPerfectCombo;

    void Awake()
    {
        player = GetComponent<Player>();
        EnsureSettings();
        feedback = GetComponentInChildren<BasicJudgementFeedback>(true);

        if (feedback == null)
        {
            Debug.LogError("BasicJudgement 缺少 BasicJudgementFeedback 子对象", this);
            enabled = false;
        }
    }

    private void EnsureSettings()
    {
        if (settingsApplied)
            return;

        GameSettingsSO settings = player != null
            ? player.GameSettings
            : GameSettingsSO.LoadDefault();
        perfectWindowSeconds = settings.PerfectWindowSeconds;
        greatWindowSeconds = settings.GreatWindowSeconds;
        badWindowSeconds = settings.BadWindowSeconds;
        settingsApplied = true;
    }

    void Start()
    {
        if (player == null ||
            player.chartPlayer == null ||
            player.chartPlayer.BpmTimeline == null)
        {
            enabled = false;
            return;
        }

        nodes = player.chartPlayer.Nodes;
        if (nodes == null ||
            nodes.Count == 0)
        {
            enabled = false;
            return;
        }

        BpmTimeline timeline = player.chartPlayer.BpmTimeline;
        noteTimes = new double[nodes.Count];
        judged = new bool[nodes.Count];

        for (int i = 0; i < nodes.Count; i++)
        {
            noteTimes[i] = nodes[i] != null
                ? timeline.BeatToSeconds(
                    nodes[i].beat)
                : double.PositiveInfinity;
        }

        nextPendingNodeIndex = Mathf.Clamp(
            player.PlaybackStartNodeIndex + 1,
            0,
            nodes.Count);
        for (int i = 0; i < judged.Length; i++)
            judged[i] = i < nextPendingNodeIndex;

        AdvanceToNextPendingNode();
    }

    public void CaptureInput()
    {
        if (!isActiveAndEnabled ||
            blocked ||
            player == null ||
            player.AutoModeEnabled ||
            !player.AudioHasStarted)
        {
            return;
        }

        double songTime = player.SongTime;
        bool pressedAny = false;

        // 长按期间只监听“触发长按的那个按键”的松开；其它按键的按下会被忽略。
        if (holdActive)
        {
            bool released = false;
            if (holdIsTouch)
            {
                Touchscreen holdTouchscreen = Touchscreen.current;
                TouchControl primary = holdTouchscreen != null
                    ? holdTouchscreen.primaryTouch
                    : null;
                released = primary != null &&
                    primary.press.wasReleasedThisFrame;
            }
            else if (holdKey != null)
            {
                released = holdKey.wasReleasedThisFrame;
            }

            if (released)
                pendingReleaseTimes.Enqueue(songTime);
        }

        if (Keyboard.current != null)
        {
            foreach (KeyControl key in Keyboard.current.allKeys)
            {
                // Esc 是暂停键，不参与判定，避免暂停瞬间被当成一次空按。
                if (!key.wasPressedThisFrame || key.keyCode == Key.Escape)
                    continue;

                if (holdActive)
                    continue;

                pendingPresses.Enqueue(new PressEvent(
                    songTime, key, false, false));
                pressedAny = true;
            }
        }

        Touchscreen touchscreen = Touchscreen.current;
        if (touchscreen != null)
        {
            var touches = touchscreen.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl touch = touches[i];
                if (touch == null || !touch.press.wasPressedThisFrame)
                    continue;

                if (holdActive)
                    continue;

                pendingPresses.Enqueue(new PressEvent(
                    songTime, null, true, false));
                pressedAny = true;
            }
        }

        if (pressedAny)
            InputPressed?.Invoke();
    }

    public void Tick(double songTime)
    {
        if (!isActiveAndEnabled || blocked ||
            nodes == null || judged == null || player == null ||
            !player.IsRunning || !player.AudioHasStarted)
            return;

        // 长按后接 Auto 节点时：越过该 Auto 节点即自动完成长按，无需松开按键，
        // 否则玩家一直按住会卡住、无法再判定后续手动节点。
        if (holdActive)
        {
            int autoTailIndex = holdNodeIndex + 1;
            if (autoTailIndex >= 0 && autoTailIndex < nodes.Count &&
                nodes[autoTailIndex] != null &&
                !nodes[autoTailIndex].IsManuallyTriggered &&
                songTime >= noteTimes[autoTailIndex])
            {
                EndHold();
            }
        }

        if (player.AutoModeEnabled)
        {
            if (holdActive)
            {
                double autoReleaseTime = GetHoldAutoReleaseTime();
                if (songTime >= autoReleaseTime)
                    pendingReleaseTimes.Enqueue(autoReleaseTime);
            }
            else if (pendingPresses.Count == 0 &&
                     TryGetAutoPlayInput(
                         songTime,
                         out double autoInputSongTime))
            {
                pendingPresses.Enqueue(new PressEvent(
                    autoInputSongTime, null, false, true));
            }
        }

        while (pendingPresses.Count > 0 && !blocked)
        {
            PressEvent press = pendingPresses.Dequeue();
            HandlePress(press);
        }

        while (pendingReleaseTimes.Count > 0 && !blocked)
        {
            double releaseSongTime = pendingReleaseTimes.Dequeue();
            HandleRelease(releaseSongTime);
        }

        if (blocked)
            return;

        ExpireMissedNotes(songTime);
    }

    /// <summary>
    /// 当前待判定节点已越过正拍但尚未被消费时返回 true。
    /// 用于在节点正拍后取消轨道跟踪，等待玩家在后续判定窗内输入。
    /// </summary>
    public bool TryGetUnresolvedPendingNoteAtOrBefore(
        double songTime,
        out int nodeIndex,
        out double noteSongTime)
    {
        nodeIndex = -1;
        noteSongTime = 0d;

        if (!isActiveAndEnabled || blocked ||
            nodes == null || judged == null || noteTimes == null ||
            nextPendingNodeIndex < 0 ||
            nextPendingNodeIndex >= nodes.Count)
        {
            return false;
        }

        int pendingNodeIndex = nextPendingNodeIndex;
        if (judged[pendingNodeIndex] ||
            !IsJudgeable(pendingNodeIndex))
        {
            return false;
        }

        // 长按的尾判节点由“松开”消费，不等同于普通“越拍未消费”，不触发脱轨。
        if (holdActive && pendingNodeIndex == holdNodeIndex + 1)
            return false;

        double pendingNoteSongTime = noteTimes[pendingNodeIndex];
        if (songTime < pendingNoteSongTime)
            return false;

        nodeIndex = pendingNodeIndex;
        noteSongTime = pendingNoteSongTime;
        return true;
    }

    private bool TryGetAutoPlayInput(
        double songTime,
        out double inputSongTime)
    {
        inputSongTime = 0d;
        if (nextPendingNodeIndex < 0 ||
            nextPendingNodeIndex >= noteTimes.Length)
            return false;

        double timeDelta = Math.Clamp(
            player.AutoPlayOffsetSeconds,
            -greatWindowSeconds,
            greatWindowSeconds);
        inputSongTime =
            noteTimes[nextPendingNodeIndex] + timeDelta;
        return songTime >= inputSongTime;
    }

    private void HandlePress(PressEvent press)
    {
        if (holdActive)
            return;

        double songTime = press.SongTime;
        int noteIndex = nextPendingNodeIndex;
        if (noteIndex < 0 || noteIndex >= nodes.Count)
        {
            RegisterEmptyPress();
            return;
        }

        NodeData pending = nodes[noteIndex];
        if (pending == null)
        {
            RegisterEmptyPress();
            return;
        }

        double timeDelta = songTime - noteTimes[noteIndex];
        if (timeDelta < -badWindowSeconds ||
            timeDelta > badWindowSeconds)
        {
            RegisterEmptyPress();
            return;
        }

        bool isHold = pending.IsHold && noteIndex + 1 < nodes.Count;
        if (isHold)
            ResolveHoldHead(noteIndex, press, timeDelta);
        else
            ResolveNote(noteIndex, songTime, timeDelta);
    }

    private void ResolveNote(
        int noteIndex,
        double songTime,
        double timeDelta,
        JudgementGrade? forcedGrade = null)
    {
        if (!IsValidPendingNode(noteIndex) ||
            noteIndex != nextPendingNodeIndex)
            return;

        ClearHoldForTail(noteIndex);

        judged[noteIndex] = true;
        AdvanceToNextPendingNode();

        JudgementGrade grade = forcedGrade ?? GradeFor(timeDelta);

        feedback.ShowJudgement(
            grade,
            GetFeedbackWorldPosition(noteIndex));
        ResolveJudgement(new JudgementResult(
            noteIndex,
            grade,
            timeDelta,
            songTime,
            true));

        ApplyGradeToFailureCounters(grade);
        TryNotifyCompletion(grade);
    }

    /// <summary>长按头部的判定（按下即判，随后进入长按状态）。</summary>
    private void ResolveHoldHead(
        int noteIndex,
        PressEvent press,
        double timeDelta)
    {
        judged[noteIndex] = true;
        AdvanceToNextPendingNode();

        JudgementGrade grade = GradeFor(timeDelta);
        feedback.ShowJudgement(
            grade,
            GetFeedbackWorldPosition(noteIndex));
        ResolveJudgement(new JudgementResult(
            noteIndex,
            grade,
            timeDelta,
            press.SongTime,
            true));

        holdActive = true;
        holdNodeIndex = noteIndex;
        holdKey = press.IsTouch ? null : press.Key;
        holdIsTouch = press.IsTouch;

        ApplyGradeToFailureCounters(grade);
        TryNotifyCompletion(grade);
    }

    /// <summary>长按期间松开按键的处理（提前松开 / 尾判 / 自动节点完成）。</summary>
    private void HandleRelease(double songTime)
    {
        if (!holdActive)
            return;

        int nextIndex = holdNodeIndex + 1;
        if (nextIndex < 0 || nextIndex >= nodes.Count ||
            nodes[nextIndex] == null)
        {
            EndHold();
            return;
        }

        double tailTime = noteTimes[nextIndex];
        NodeData next = nodes[nextIndex];

        if (!next.IsManuallyTriggered)
        {
            // 下一个节点是 Auto：无尾判，长按维持到该节点即完成。
            if (songTime < tailTime - 0.000001d)
                ApplyEarlyRelease(songTime);
            else
                EndHold();
            return;
        }

        double timeDelta = songTime - tailTime;
        if (timeDelta < -badWindowSeconds)
        {
            ApplyEarlyRelease(songTime);
            return;
        }

        if (timeDelta > badWindowSeconds)
        {
            // 尾判窗已过仍未松开：下一节点由 ExpireMissedNotes 判 Miss。
            EndHold();
            return;
        }

        // 尾判：松开即对下一个节点判定（判定窗与正常判定一致）。
        EndHold();
        ResolveNote(nextIndex, songTime, timeDelta);
    }

    /// <summary>长按提前松开：判 Bad 且脱轨；下一个节点保持待判定，可在其窗口内交互恢复。</summary>
    private void ApplyEarlyRelease(double songTime)
    {
        int holdHeadIndex = holdNodeIndex;
        EndHold();

        double timeDelta = 0d;
        int nextIndex = holdHeadIndex + 1;
        if (holdHeadIndex >= 0 && nextIndex < noteTimes.Length)
            timeDelta = songTime - noteTimes[nextIndex];

        feedback.ShowJudgement(
            JudgementGrade.Bad,
            GetFeedbackWorldPosition(holdHeadIndex));
        ResolveJudgement(new JudgementResult(
            holdHeadIndex,
            JudgementGrade.Bad,
            timeDelta,
            songTime,
            false,
            derail: true));
        ApplyGradeToFailureCounters(JudgementGrade.Bad);
    }

    private JudgementGrade GradeFor(double timeDelta)
    {
        double absoluteDelta = Math.Abs(timeDelta);
        if (absoluteDelta <= perfectWindowSeconds)
            return JudgementGrade.Perfect;
        if (absoluteDelta <= greatWindowSeconds)
            return JudgementGrade.Great;
        return JudgementGrade.Bad;
    }

    private void ClearHoldForTail(int noteIndex)
    {
        if (holdActive && noteIndex == holdNodeIndex + 1)
            EndHold();
    }

    private void EndHold()
    {
        holdActive = false;
        holdNodeIndex = -1;
        holdKey = null;
        holdIsTouch = false;
    }

    private double GetHoldAutoReleaseTime()
    {
        int nextIndex = holdNodeIndex + 1;
        if (holdNodeIndex < 0 ||
            nextIndex < 0 ||
            nextIndex >= noteTimes.Length)
        {
            return double.PositiveInfinity;
        }

        double tailTime = noteTimes[nextIndex];
        if (nodes[nextIndex] != null &&
            nodes[nextIndex].IsManuallyTriggered)
        {
            double offset = Math.Clamp(
                player.AutoPlayOffsetSeconds,
                -greatWindowSeconds,
                greatWindowSeconds);
            return tailTime + offset;
        }

        return tailTime;
    }

    private void RegisterEmptyPress()
    {
        // 空按不打断 Bad 连击，只累计空按次数。
        consecutiveEmptyPresses++;
        EmptyPressed?.Invoke(consecutiveEmptyPresses);
        if (consecutiveEmptyPresses >= ConsecutiveFailureLimit)
        {
            ResetFailureCounters();
            player.ReportJudgementDeath(DeathReason.ClickTooFast);
        }
    }

    private void ApplyGradeToFailureCounters(JudgementGrade grade)
    {
        switch (grade)
        {
            case JudgementGrade.Perfect:
                combo++;
                perfectCombo++;
                ResetFailureCounters();
                break;

            case JudgementGrade.Great:
                combo++;
                perfectCombo = 0;
                ResetFailureCounters();
                break;

            case JudgementGrade.Bad:
                // Bad 有效果，会打断空按连击；同时累计 Bad 连击。
                combo = 0;
                perfectCombo = 0;
                consecutiveEmptyPresses = 0;
                consecutiveBads++;
                if (consecutiveBads >= ConsecutiveFailureLimit)
                {
                    ResetFailureCounters();
                    player.ReportJudgementDeath(DeathReason.ContinuousBad);
                }
                break;

            case JudgementGrade.Miss:
                // Miss 由 Player 走死亡流程；这里清空连击即可。
                combo = 0;
                perfectCombo = 0;
                break;
        }

        if (combo > maxCombo)
            maxCombo = combo;
        if (perfectCombo > maxPerfectCombo)
            maxPerfectCombo = perfectCombo;
    }

    /// <summary>
    /// 判定结算后检查是否消费掉最后一个可判定节点；
    /// 只有 Perfect/Great/Bad 才触发（Miss 走死亡回溯，不会结束歌曲）。
    /// </summary>
    private void TryNotifyCompletion(JudgementGrade grade)
    {
        if (grade == JudgementGrade.Miss || nextPendingNodeIndex != -1)
            return;

        AllNotesResolved?.Invoke();
    }

    private void ResetFailureCounters()
    {
        consecutiveEmptyPresses = 0;
        consecutiveBads = 0;
    }

    private void ExpireMissedNotes(double songTime)
    {
        while (!blocked && nextPendingNodeIndex >= 0)
        {
            int noteIndex = nextPendingNodeIndex;
            if (songTime <= noteTimes[noteIndex] + badWindowSeconds)
                return;

            ResolveNote(
                noteIndex,
                songTime,
                songTime - noteTimes[noteIndex],
                JudgementGrade.Miss);
        }
    }

    public void Pause()
    {
        blocked = true;
        pendingPresses.Clear();
        pendingReleaseTimes.Clear();
        EndHold();
    }

    /// <summary>
    /// 丢弃本帧已入队、尚未结算的按下/松开。暂停时调用，
    /// 避免点击暂停键或按 Esc 被当成一次判定输入，在恢复后补算。
    /// </summary>
    public void ClearPendingInput()
    {
        pendingPresses.Clear();
        pendingReleaseTimes.Clear();
    }

    /// <summary>
    /// 暂停恢复时调用：暂停期间松开的按键不会被 CaptureInput 捕获，
    /// 若仍处于长按状态就按暂停那一刻的歌曲时间补一条松开，避免长按卡死。
    /// </summary>
    public void ResumeInput(double pauseSongTime)
    {
        if (!holdActive)
            return;

        bool released;
        if (holdIsTouch)
        {
            Touchscreen touchscreen = Touchscreen.current;
            TouchControl primary = touchscreen != null
                ? touchscreen.primaryTouch
                : null;
            released = primary == null || !primary.press.isPressed;
        }
        else
        {
            released = holdKey == null || !holdKey.isPressed;
        }

        if (released)
            pendingReleaseTimes.Enqueue(pauseSongTime);
    }

    public void ResetFromCheckpoint(int checkpointNodeIndex)
    {
        if (nodes == null || judged == null)
            return;

        int nextIndex = Mathf.Clamp(checkpointNodeIndex + 1, 0, nodes.Count);
        for (int i = 0; i < judged.Length; i++)
            judged[i] = i < nextIndex;

        nextPendingNodeIndex = nextIndex;
        AdvanceToNextPendingNode();
        blocked = false;
        pendingPresses.Clear();
        pendingReleaseTimes.Clear();
        EndHold();
        ResetFailureCounters();
        combo = 0;
        perfectCombo = 0;
    }

    private bool IsValidPendingNode(int nodeIndex)
    {
        return nodes != null && judged != null &&
            nodeIndex >= 0 && nodeIndex < nodes.Count &&
            !judged[nodeIndex] &&
            IsJudgeable(nodeIndex);
    }

    private bool IsJudgeable(int nodeIndex)
    {
        if (nodes[nodeIndex] == null)
            return false;

        return nodes[nodeIndex].IsManuallyTriggered;
    }

    private void AdvanceToNextPendingNode()
    {
        if (nodes == null || judged == null)
        {
            nextPendingNodeIndex = -1;
            return;
        }

        nextPendingNodeIndex = Mathf.Clamp(
            nextPendingNodeIndex,
            0,
            nodes.Count);

        while (nextPendingNodeIndex < nodes.Count &&
               (judged[nextPendingNodeIndex] ||
                !IsJudgeable(nextPendingNodeIndex)))
        {
            nextPendingNodeIndex++;
        }

        if (nextPendingNodeIndex >= nodes.Count)
            nextPendingNodeIndex = -1;
    }

    private void ResolveJudgement(JudgementResult result)
    {
        if (!result.HasNote || nodes == null ||
            result.NoteIndex >= nodes.Count ||
            nodes[result.NoteIndex] == null)
        {
            Debug.LogError(
                $"[判定] 已拒绝无节点判定结果：{result.Grade}",
                this);
            return;
        }

        Debug.Log(
            $"[判定] 节点 {result.NoteIndex} " +
            $"(Beat {nodes[result.NoteIndex].beat:0.###}) | " +
            $"{result.Grade} | {FormatTimingDelta(result.TimeDelta)}");

        JudgementResolved?.Invoke(result);
    }

    private static string FormatTimingDelta(double timeDelta)
    {
        long milliseconds = (long)Math.Round(
            timeDelta * 1000d,
            MidpointRounding.AwayFromZero);
        string sign = milliseconds > 0L ? "+" : string.Empty;
        return $"{sign}{milliseconds}ms";
    }

    private Vector3 GetFeedbackWorldPosition(int noteIndex)
    {
        Vector3 playerPosition = player != null
            ? player.VisualPosition
            : transform.position;
        if (nodes == null || noteIndex < 0 ||
            noteIndex >= nodes.Count || nodes[noteIndex] == null)
            return playerPosition;

        Vector3 nodePosition = (Vector3)nodes[noteIndex].position;
        return (playerPosition + nodePosition) * 0.5f;
    }
}
