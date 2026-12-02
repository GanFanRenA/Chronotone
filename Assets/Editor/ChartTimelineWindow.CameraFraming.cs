using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public partial class ChartTimelineWindow
{
    private static readonly Color CameraFollowColor =
        new Color(0.92f, 0.94f, 1f, 0.95f);
    private static readonly Color CameraPlayerColor =
        new Color(1f, 1f, 1f, 0.9f);

    private static GUIStyle cameraFramingLabelStyle;

    private static GUIStyle CameraFramingLabelStyle
    {
        get
        {
            if (cameraFramingLabelStyle == null)
            {
                cameraFramingLabelStyle =
                    new GUIStyle(EditorStyles.boldLabel)
                    {
                        fontSize = 11
                    };
                cameraFramingLabelStyle.normal.textColor = Color.white;
            }

            return cameraFramingLabelStyle;
        }
    }

    /// <summary>
    /// 在 Scene 视图画出「当前黄轴（播放头）时刻」的镜头取景框。
    /// 位置默认按玩家完美轨道 + Cinemachine 构图偏移推算；
    /// 镜头锁定期间按锁定坐标（含进入/离开过渡），镜头旋转按累计角度。
    /// 只在编辑模式显示，不生成任何临时物体。
    /// </summary>
    private void DrawCameraFraming(SceneView sceneView)
    {
        if (Event.current == null ||
            Event.current.type != EventType.Repaint ||
            !showCameraFraming ||
            Application.isPlaying ||
            targetPlayer == null ||
            targetPlayer.BpmTimeline == null)
        {
            return;
        }

        Camera outputCamera = ResolveCameraFramingOutputCamera();
        Player player = targetPlayer.ResolvePlayer();
        CinemachineCamera virtualCamera = ResolveCameraFramingVirtualCamera(player);

        double songTime = targetPlayer.BpmTimeline.BeatToSeconds(
            Mathf.Max(0f, playheadBeat));

        float restOrthoSize =
            ResolveCameraFramingOrthoSize(outputCamera, virtualCamera);
        float orthoSize = ComputeCameraZoomSizeAt(songTime, restOrthoSize);
        bool zoomed = Mathf.Abs(orthoSize - restOrthoSize) > 0.01f;
        float aspect = ResolveCameraFramingAspect(outputCamera);
        float height = orthoSize * 2f;
        float width = height * aspect;
        float cameraZ = outputCamera != null
            ? outputCamera.transform.position.z
            : -10f;

        PerfectRoute route = BuildCameraFramingRoute(player);
        Vector2 playerPosition = ResolvePlayerPositionAt(route, songTime, player);

        Vector2 screenPosition = ResolveCameraFramingScreenPosition(virtualCamera);
        Vector2 followCenter = new Vector2(
            playerPosition.x - screenPosition.x * width,
            playerPosition.y - screenPosition.y * height);

        StageVfxEvent activeLock = FindCameraLockAt(songTime);
        bool locked = activeLock != null;
        Vector2 center = locked
            ? ResolveLockedCameraCenter(
                activeLock,
                songTime,
                followCenter,
                route,
                player,
                width,
                height,
                screenPosition)
            : followCenter;

        float restAngle = virtualCamera != null
            ? virtualCamera.transform.eulerAngles.z
            : 0f;
        float angle = ComputeCameraAngleAt(songTime, restAngle);
        bool rotated =
            Mathf.Abs(Mathf.DeltaAngle(restAngle, angle)) > 0.01f;

        DrawCameraFramingRect(
            center,
            playerPosition,
            cameraZ,
            width,
            height,
            angle,
            locked,
            rotated,
            zoomed,
            orthoSize,
            activeLock);
    }

    private static Camera ResolveCameraFramingOutputCamera()
    {
        CinemachineBrain brain =
            Object.FindFirstObjectByType<CinemachineBrain>();
        if (brain != null)
        {
            Camera brainCamera = brain.GetComponent<Camera>();
            if (brainCamera != null)
                return brainCamera;
        }

        return Camera.main;
    }

    private static CinemachineCamera ResolveCameraFramingVirtualCamera(
        Player player)
    {
        CinemachineCamera fallback = null;
        foreach (CinemachineCamera camera in
                 Object.FindObjectsByType<CinemachineCamera>(
                     FindObjectsSortMode.None))
        {
            if (camera == null || !camera.isActiveAndEnabled)
                continue;

            if (fallback == null)
                fallback = camera;

            Transform follow = camera.Follow;
            if (player != null &&
                follow != null &&
                (follow == player.transform || follow.IsChildOf(player.transform)))
            {
                return camera;
            }
        }

        return fallback;
    }

    private static float ResolveCameraFramingOrthoSize(
        Camera outputCamera,
        CinemachineCamera virtualCamera)
    {
        if (outputCamera != null &&
            outputCamera.orthographic &&
            outputCamera.orthographicSize > 0.01f)
        {
            return outputCamera.orthographicSize;
        }

        if (virtualCamera != null &&
            virtualCamera.Lens.OrthographicSize > 0.01f)
        {
            return virtualCamera.Lens.OrthographicSize;
        }

        return 5f;
    }

    private static float ResolveCameraFramingAspect(Camera outputCamera)
    {
        // 以 Game 视图的实际宽高比为准，保证取景框和玩家看到的画面一致。
        Vector2 gameViewSize = Handles.GetMainGameViewSize();
        if (gameViewSize.x > 1f && gameViewSize.y > 1f)
            return gameViewSize.x / gameViewSize.y;

        if (outputCamera != null && outputCamera.aspect > 0.01f)
            return outputCamera.aspect;

        return 16f / 9f;
    }

    private static Vector2 ResolveCameraFramingScreenPosition(
        CinemachineCamera virtualCamera)
    {
        if (virtualCamera == null)
            return Vector2.zero;

        CinemachinePositionComposer composer =
            virtualCamera.GetComponent<CinemachinePositionComposer>();
        return composer != null && composer.enabled
            ? composer.Composition.ScreenPosition
            : Vector2.zero;
    }

    private PerfectRoute BuildCameraFramingRoute(Player player)
    {
        if (player == null)
            return null;

        PhysicsActionMode physicsMode =
            player.GetComponent<PhysicsActionMode>();
        BoxCollider2D bodyCollider =
            player.GetComponent<BoxCollider2D>();
        Rigidbody2D body = player.GetComponent<Rigidbody2D>();
        if (physicsMode == null || bodyCollider == null)
            return null;

        return BuildEditorPerfectRoute(
            player,
            physicsMode,
            bodyCollider,
            body,
            GetMarkers());
    }

    private Vector2 ResolvePlayerPositionAt(
        PerfectRoute route,
        double songTime,
        Player player)
    {
        if (route != null && route.Count > 0)
        {
            IReadOnlyList<PerfectRouteSample> samples = route.Samples;
            if (songTime <= samples[0].Time)
                return samples[0].Position;

            int last = samples.Count - 1;
            if (songTime >= samples[last].Time)
                return samples[last].Position;

            if (route.TrySampleAt(songTime, out PerfectRouteSample sample))
                return sample.Position;
        }

        return player != null
            ? new Vector2(
                targetPlayer != null
                    ? targetPlayer.XAtBeat(Mathf.Max(0f, playheadBeat))
                    : player.transform.position.x,
                player.transform.position.y)
            : Vector2.zero;
    }

    private StageVfxEvent FindCameraLockAt(double songTime)
    {
        if (targetPlayer == null || targetPlayer.BpmTimeline == null)
            return null;

        IReadOnlyList<StageVfxEvent> events = targetPlayer.VfxEvents;
        if (events == null)
            return null;

        BpmTimeline timeline = targetPlayer.BpmTimeline;

        // 多个锁定重叠时，取「最后开始」的那个，与 StageVfxDriver 一致。
        StageVfxEvent best = null;
        double bestStart = double.NegativeInfinity;
        foreach (StageVfxEvent e in events)
        {
            if (e == null ||
                e.kind != StageVfxEventKind.CameraLock ||
                e.durationBeats <= 0f)
            {
                continue;
            }

            double start = timeline.BeatToSeconds(e.beat);
            if (songTime < start)
                continue;

            double end = timeline.BeatToSeconds(
                e.beat + e.durationBeats);
            double leave = Mathf.Max(0f, e.leaveSeconds);
            if (songTime >= end + leave)
                continue;

            if (start > bestStart)
            {
                bestStart = start;
                best = e;
            }
        }

        return best;
    }

    private Vector2 ResolveLockedCameraCenter(
        StageVfxEvent e,
        double songTime,
        Vector2 followCenter,
        PerfectRoute route,
        Player player,
        float width,
        float height,
        Vector2 screenPosition)
    {
        BpmTimeline timeline = targetPlayer.BpmTimeline;
        double start = timeline.BeatToSeconds(e.beat);
        double end = timeline.BeatToSeconds(e.beat + e.durationBeats);
        float enter = Mathf.Max(0f, e.enterSeconds);
        float leave = Mathf.Max(0f, e.leaveSeconds);

        Vector2 lockCenter = new Vector2(e.positionX, e.positionY);
        double enterEnd = start + enter;
        double leaveEnd = end + leave;

        if (enter > 0f && songTime < enterEnd)
        {
            // 进入过渡：从「锁定开始瞬间的跟随位置」平滑到锁定坐标。
            Vector2 startPlayer =
                ResolvePlayerPositionAt(route, start, player);
            Vector2 enterStart = new Vector2(
                startPlayer.x - screenPosition.x * width,
                startPlayer.y - screenPosition.y * height);
            float t = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01((float)((songTime - start) / enter)));
            return Vector2.Lerp(enterStart, lockCenter, t);
        }

        if (songTime < end)
            return lockCenter;

        if (leave > 0f && songTime < leaveEnd)
        {
            // 离开过渡：从锁定坐标平滑回当前时刻的跟随位置。
            float t = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01((float)((songTime - end) / leave)));
            return Vector2.Lerp(lockCenter, followCenter, t);
        }

        return lockCenter;
    }

    /// <summary>
    /// 播放头时刻的镜头缩放尺寸，与 StageVfxDriver 的算法一致：
    /// 每个缩放事件在 durationBeats 拍内从上一尺寸过渡到目标 orthographicSize，结束后保持。
    /// </summary>
    private float ComputeCameraZoomSizeAt(double songTime, float restSize)
    {
        if (targetPlayer == null || targetPlayer.BpmTimeline == null)
            return restSize;

        IReadOnlyList<StageVfxEvent> events = targetPlayer.VfxEvents;
        if (events == null)
            return restSize;

        var zooms = new List<StageVfxEvent>();
        foreach (StageVfxEvent e in events)
        {
            if (e != null && e.kind == StageVfxEventKind.CameraZoom)
                zooms.Add(e);
        }
        zooms.Sort((a, b) => a.beat.CompareTo(b.beat));

        BpmTimeline timeline = targetPlayer.BpmTimeline;
        float size = restSize;
        foreach (StageVfxEvent e in zooms)
        {
            double start = timeline.BeatToSeconds(e.beat);
            if (songTime < start)
                break;

            float target = Mathf.Max(0.01f, e.orthographicSize);
            double end = timeline.BeatToSeconds(
                e.beat + Mathf.Max(0f, e.durationBeats));

            if (songTime <= end)
            {
                double span = end - start;
                float t = span <= 0d
                    ? 1f
                    : Mathf.SmoothStep(
                        0f,
                        1f,
                        Mathf.Clamp01((float)((songTime - start) / span)));
                return Mathf.Lerp(size, target, t);
            }

            size = target;
        }

        return size;
    }

    private float ComputeCameraAngleAt(double songTime, float restAngle)
    {
        if (targetPlayer == null || targetPlayer.BpmTimeline == null)
            return restAngle;

        IReadOnlyList<StageVfxEvent> events = targetPlayer.VfxEvents;
        if (events == null)
            return restAngle;

        var rotates = new List<StageVfxEvent>();
        foreach (StageVfxEvent e in events)
        {
            if (e != null && e.kind == StageVfxEventKind.CameraRotate)
                rotates.Add(e);
        }
        rotates.Sort((a, b) => a.beat.CompareTo(b.beat));

        BpmTimeline timeline = targetPlayer.BpmTimeline;
        float angle = restAngle;
        foreach (StageVfxEvent e in rotates)
        {
            double start = timeline.BeatToSeconds(e.beat);
            if (songTime < start)
                break;

            float duration = Mathf.Max(0f, e.rotationDuration);
            float target = ResolveCameraRotationTarget(
                angle,
                e.rotationAngle,
                e.counterClockwise);
            double end = start + duration;

            if (songTime <= end)
            {
                float t = duration <= 0f
                    ? 1f
                    : Mathf.SmoothStep(
                        0f,
                        1f,
                        Mathf.Clamp01(
                            (float)((songTime - start) / duration)));
                return Mathf.Lerp(angle, target, t);
            }

            angle = target;
        }

        return angle;
    }

    private static float ResolveCameraRotationTarget(
        float current,
        float target,
        bool counterClockwise)
    {
        float shortest = Mathf.DeltaAngle(current, target);
        float delta;
        if (counterClockwise)
            delta = shortest < 0f ? shortest + 360f : shortest;
        else
            delta = shortest > 0f ? shortest - 360f : shortest;
        return current + delta;
    }

    private void DrawCameraFramingRect(
        Vector2 center,
        Vector2 playerPosition,
        float cameraZ,
        float width,
        float height,
        float angle,
        bool locked,
        bool rotated,
        bool zoomed,
        float orthoSize,
        StageVfxEvent activeLock)
    {
        Color color = locked
            ? CameraLockColor
            : (rotated
                ? CameraRotateColor
                : (zoomed ? CameraZoomColor : CameraFollowColor));

        Quaternion rotation = Quaternion.Euler(0f, 0f, angle);
        Vector3 center3 = new Vector3(center.x, center.y, cameraZ);
        Vector3 halfRight =
            rotation * new Vector3(width * 0.5f, 0f, 0f);
        Vector3 halfUp =
            rotation * new Vector3(0f, height * 0.5f, 0f);
        Vector3[] corners =
        {
            center3 - halfRight + halfUp,
            center3 + halfRight + halfUp,
            center3 + halfRight - halfUp,
            center3 - halfRight - halfUp
        };

        CompareFunction previousZTest = Handles.zTest;
        Color previousColor = Handles.color;

        // 始终盖在 Tilemap 上方，避免取景框被场景遮挡。
        Handles.zTest = CompareFunction.Always;

        Color face = new Color(
            color.r,
            color.g,
            color.b,
            locked ? 0.07f : 0.04f);
        Handles.DrawSolidRectangleWithOutline(
            corners,
            face,
            new Color(0f, 0f, 0f, 0f));

        Handles.color = color;
        Handles.DrawAAPolyLine(
            3f,
            corners[0],
            corners[1],
            corners[2],
            corners[3],
            corners[0]);

        // 取景中心与「镜头上方」方向，方便确认旋转。
        float handle = HandleUtility.GetHandleSize(center3);
        Handles.DrawSolidDisc(
            center3,
            Vector3.forward,
            handle * 0.018f);
        Handles.DrawAAPolyLine(
            2f,
            center3,
            center3 + rotation * Vector3.up * (handle * 0.09f));

        // 玩家位置：小圆点 + 十字，便于判断构图偏移。
        Vector3 player3 =
            new Vector3(playerPosition.x, playerPosition.y, cameraZ);
        Handles.color = CameraPlayerColor;
        Handles.DrawWireDisc(
            player3,
            Vector3.forward,
            handle * 0.03f);
        Handles.DrawAAPolyLine(
            1f,
            player3 + Vector3.left * handle * 0.045f,
            player3 + Vector3.right * handle * 0.045f);
        Handles.DrawAAPolyLine(
            1f,
            player3 + Vector3.down * handle * 0.045f,
            player3 + Vector3.up * handle * 0.045f);

        string state = locked
            ? "锁定"
            : (rotated ? "旋转" : (zoomed ? "缩放" : "跟随"));
        string label =
            $"镜头取景 · beat {playheadBeat:0.##} · {state}";
        if (locked && activeLock != null)
        {
            label +=
                $" ({activeLock.positionX:0.##}, " +
                $"{activeLock.positionY:0.##})";
        }
        if (rotated)
            label += $" · {Mathf.DeltaAngle(0f, angle):0.#}°";
        if (zoomed)
            label += $" · 尺寸 {orthoSize:0.##}";

        Vector3 labelPosition = center3 +
            rotation * Vector3.up *
            (height * 0.5f + handle * 0.08f);
        DrawCameraFramingLabel(labelPosition, label, color);

        Handles.color = previousColor;
        Handles.zTest = previousZTest;
    }

    private static void DrawCameraFramingLabel(
        Vector3 position,
        string text,
        Color color)
    {
        GUIStyle style = CameraFramingLabelStyle;
        var content = new GUIContent(text);
        Vector2 size = style.CalcSize(content);
        Vector2 point = HandleUtility.WorldToGUIPoint(position);

        Handles.BeginGUI();
        Color previousColor = GUI.color;
        EditorGUI.DrawRect(
            new Rect(
                point.x - 2f,
                point.y - size.y - 1f,
                size.x + 6f,
                size.y + 3f),
            new Color(0f, 0f, 0f, 0.55f));
        GUI.color = color;
        GUI.Label(
            new Rect(
                point.x + 1f,
                point.y - size.y,
                size.x + 4f,
                size.y),
            content,
            style);
        GUI.color = previousColor;
        Handles.EndGUI();
    }
}
