using UnityEngine;

/// <summary>
/// 只驱动 Player/VisualRoot 的表现，不改变 Player 根节点或碰撞体。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerVisualFeedback : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Player player;
    [SerializeField] private SpriteRenderer targetRenderer;

    [Header("Input Acknowledgement")]
    [SerializeField, Min(0.01f)] private float inputPulseDuration = 0.075f;
    [SerializeField, Min(0f)] private float inputPopScale = 0.055f;
    [SerializeField, Min(0f)] private float inputLift = 0.018f;

    [Header("Perfect Lock")]
    [SerializeField, Min(0.01f)] private float exactPulseDuration = 0.11f;
    [SerializeField, Min(0f)] private float exactPopScale = 0.1f;
    [SerializeField, Range(0f, 0.01f)] private float exactWindowSeconds = 0.006f;

    [Header("Early / Late Reaction")]
    [SerializeField, Min(0.01f)] private float timingPulseDuration = 0.12f;
    [SerializeField, Min(0f)] private float timingNudgeDistance = 0.055f;
    [SerializeField, Min(0f)] private float timingTiltDegrees = 2f;
    [SerializeField, Min(0f)] private float timingSquash = 0.035f;

    [Header("Reattach Glide")]
    [Tooltip("判定命中后，表现从落点滑回轨道的时长（秒）。")]
    [SerializeField, Min(0.01f)] private float reattachGlideSeconds = 0.12f;
    [Tooltip("滑动起点的最大距离；超出时从该距离开始滑，避免极端情况飞天。")]
    [SerializeField, Min(0f)] private float reattachMaxGlideDistance = 4f;
    [Tooltip("水平分量立即对齐轨道，只平滑垂直与旋转，保证表现与拍点不脱节。")]
    [SerializeField] private bool reattachSnapHorizontal = true;
    [Tooltip("滑动过程中的拉伸强度（力量感），0 为关闭。")]
    [SerializeField, Min(0f)] private float reattachStretch = 0.14f;
    [Tooltip("小于该距离不回轨滑动，避免把输入脉冲当成脱轨。")]
    [SerializeField, Min(0f)] private float reattachMinGlideDistance = 0.1f;
    [SerializeField, Min(0.01f)] private float reattachLandingPunchDuration = 0.07f;
    [SerializeField, Min(0f)] private float reattachLandingPunchScale = 0.07f;

    private BasicJudgement judgement;
    private Transform physicalRoot;
    private Vector3 baseLocalPosition;
    private Quaternion baseLocalRotation;
    private Vector3 baseLocalScale;
    private float inputPulseElapsed = -1f;
    private float exactPulseElapsed = -1f;
    private float timingPulseElapsed = -1f;
    private int timingDirection;
    private float timingIntensity;
    private Vector3 glideCapturePosition;
    private Quaternion glideCaptureRotation;
    private Vector3 glideOffset;
    private Quaternion glideRotationOffset;
    private float glideElapsed = -1f;
    private float glideDistance;
    private float landingPunchElapsed = -1f;
    private bool glidePending;
    private bool subscribed;

    /// <summary>表现层正在滑回轨道（尚未对齐）。供拖尾等表现系统避让。</summary>
    public bool IsReattaching => glideElapsed >= 0f;

    private void Awake()
    {
        baseLocalPosition = transform.localPosition;
        baseLocalRotation = transform.localRotation;
        baseLocalScale = transform.localScale;

        if (player == null)
            player = GetComponentInParent<Player>();
        physicalRoot = player != null ? player.transform : transform.parent;
        if (targetRenderer == null)
            targetRenderer = GetComponent<SpriteRenderer>();
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
        transform.localPosition = baseLocalPosition;
        transform.localRotation = baseLocalRotation;
        transform.localScale = baseLocalScale;
        ClearReattachGlide();
        landingPunchElapsed = -1f;
    }

    private void Subscribe()
    {
        if (subscribed || player == null)
            return;

        judgement = player.GetComponent<BasicJudgement>();
        if (judgement == null)
            return;

        judgement.InputPressed += TriggerInputAcknowledgment;
        judgement.JudgementResolved += HandleJudgement;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || judgement == null)
            return;

        judgement.InputPressed -= TriggerInputAcknowledgment;
        judgement.JudgementResolved -= HandleJudgement;
        subscribed = false;
    }

    public void TriggerInputAcknowledgment()
    {
        inputPulseElapsed = 0f;
    }

    private void HandleJudgement(JudgementResult result)
    {
        // 长按提前松开的 Bad 是脱轨而非命中，不回轨滑动、也不播早晚回声。
        if (!result.HasNote ||
            result.Grade == JudgementGrade.Miss ||
            result.Derail)
        {
            return;
        }

        // 判定命中的同一帧里，根节点随后才会对齐轨道，因此此刻的可见位姿
        // 就是"落点"。回归滑动只改表现，不改变判定与死亡。
        ArmReattachGlide();

        float timeDelta = (float)result.TimeDelta;
        float absoluteDelta = Mathf.Abs(timeDelta);
        if (absoluteDelta <= exactWindowSeconds)
        {
            exactPulseElapsed = 0f;
            return;
        }

        timingDirection = timeDelta < 0f ? 1 : -1;
        timingIntensity = Mathf.InverseLerp(
            exactWindowSeconds,
            Mathf.Max(
                exactWindowSeconds + 0.0001f,
                player != null
                    ? player.GameSettings.GreatWindowSeconds
                    : 0.12f),
            absoluteDelta);
        timingPulseElapsed = 0f;
    }

    private void ArmReattachGlide()
    {
        if (physicalRoot == null)
            return;

        glideCapturePosition = transform.position;
        glideCaptureRotation = transform.rotation;
        glidePending = true;
    }

    private void LateUpdate()
    {
        if (player != null && player.IsControlLocked)
        {
            ClearReattachGlide();
            landingPunchElapsed = -1f;
        }

        float deltaTime = Time.unscaledDeltaTime;
        UpdateReattachGlide(
            deltaTime,
            out float glideWeight,
            out float stretch);

        float inputWeight = ConsumePulse(
            ref inputPulseElapsed,
            inputPulseDuration);
        float exactWeight = ConsumePulse(
            ref exactPulseElapsed,
            exactPulseDuration);
        float timingWeight = ConsumePulse(
            ref timingPulseElapsed,
            timingPulseDuration);
        float punchWeight = ConsumeLandingPunch(deltaTime);

        float scaleAmount =
            inputPopScale * inputWeight +
            exactPopScale * exactWeight;
        float timingScale = timingSquash *
            timingIntensity *
            timingWeight;

        Vector3 visualLocalPosition =
            baseLocalPosition +
            Vector3.up * (inputLift * inputWeight) +
            Vector3.right * (
                timingDirection *
                timingNudgeDistance *
                timingIntensity *
                timingWeight);
        Quaternion visualLocalRotation =
            baseLocalRotation *
            Quaternion.Euler(
                0f,
                0f,
                -timingDirection *
                timingTiltDegrees *
                timingIntensity *
                timingWeight);

        Vector3 worldPosition = physicalRoot != null
            ? physicalRoot.TransformPoint(visualLocalPosition)
            : visualLocalPosition;
        Quaternion worldRotation = physicalRoot != null
            ? physicalRoot.rotation * visualLocalRotation
            : visualLocalRotation;

        if (glideWeight > 0f)
        {
            Vector3 glideTranslation = glideOffset * glideWeight;
            if (reattachSnapHorizontal)
                glideTranslation.x = 0f;

            worldPosition += glideTranslation;
            worldRotation =
                Quaternion.Slerp(
                    Quaternion.identity,
                    glideRotationOffset,
                    glideWeight) *
                worldRotation;
        }

        Vector3 scale = Vector3.Scale(
            baseLocalScale,
            new Vector3(
                1f + scaleAmount - timingDirection * timingScale,
                1f - scaleAmount * 0.45f + timingDirection * timingScale * 0.5f,
                1f));

        if (stretch > 0f)
        {
            scale.x *= 1f - stretch * 0.45f;
            scale.y *= 1f + stretch;
        }

        if (punchWeight > 0f)
        {
            scale.x *= 1f + punchWeight * reattachLandingPunchScale;
            scale.y *= 1f - punchWeight * reattachLandingPunchScale;
        }

        transform.SetPositionAndRotation(worldPosition, worldRotation);
        transform.localScale = scale;
    }

    /// <summary>
    /// 推进回轨滑动，输出剩余偏移权重（1 = 仍在落点，0 = 已对齐轨道）
    /// 与按滑动进度推导的拉伸量。
    /// </summary>
    private void UpdateReattachGlide(
        float deltaTime,
        out float weight,
        out float stretch)
    {
        weight = 0f;
        stretch = 0f;

        if (glidePending)
        {
            BeginReattachGlide();
            if (glideElapsed < 0f)
                return;

            // 起滑的这一帧保持落点不前进，避免首帧吃掉一段距离。
            weight = 1f;
            stretch = reattachStretch *
                Mathf.Clamp01(glideDistance);
            return;
        }

        if (glideElapsed < 0f)
            return;

        glideElapsed += Mathf.Max(0f, deltaTime);
        float progress = Mathf.Clamp01(
            glideElapsed /
            Mathf.Max(0.01f, reattachGlideSeconds));
        if (progress >= 1f)
        {
            bool hadDistance =
                glideDistance >= reattachMinGlideDistance;
            glideElapsed = -1f;
            glideDistance = 0f;
            glideOffset = Vector3.zero;
            glideRotationOffset = Quaternion.identity;
            if (hadDistance)
                landingPunchElapsed = 0f;
            return;
        }

        // 先快后慢：起手像被"拽"回，末段收力，避免匀速的机械感。
        float remaining = 1f - progress;
        weight = remaining * remaining;
        stretch = reattachStretch *
            weight *
            Mathf.Clamp01(glideDistance);
    }

    private void BeginReattachGlide()
    {
        glidePending = false;
        glideElapsed = -1f;
        glideDistance = 0f;

        Vector3 targetPosition = physicalRoot != null
            ? physicalRoot.TransformPoint(baseLocalPosition)
            : baseLocalPosition;
        Quaternion targetRotation = physicalRoot != null
            ? physicalRoot.rotation * baseLocalRotation
            : baseLocalRotation;

        Vector3 offset = glideCapturePosition - targetPosition;
        float distance = offset.magnitude;
        if (reattachMaxGlideDistance > 0f &&
            distance > reattachMaxGlideDistance)
        {
            offset *= reattachMaxGlideDistance / distance;
            distance = reattachMaxGlideDistance;
        }

        if (distance < reattachMinGlideDistance)
            return;

        glideOffset = offset;
        glideRotationOffset =
            glideCaptureRotation * Quaternion.Inverse(targetRotation);
        glideDistance = distance;
        glideElapsed = 0f;
    }

    private float ConsumeLandingPunch(float deltaTime)
    {
        if (landingPunchElapsed < 0f)
            return 0f;

        landingPunchElapsed += Mathf.Max(0f, deltaTime);
        float progress = Mathf.Clamp01(
            landingPunchElapsed /
            Mathf.Max(0.01f, reattachLandingPunchDuration));
        if (progress >= 1f)
        {
            landingPunchElapsed = -1f;
            return 0f;
        }

        return 1f - progress;
    }

    private void ClearReattachGlide()
    {
        glidePending = false;
        glideElapsed = -1f;
        glideOffset = Vector3.zero;
        glideRotationOffset = Quaternion.identity;
        glideDistance = 0f;
    }

    private static float ConsumePulse(
        ref float elapsed,
        float duration)
    {
        if (elapsed < 0f)
            return 0f;

        elapsed += Time.unscaledDeltaTime;
        float progress = Mathf.Clamp01(elapsed / duration);
        if (progress >= 1f)
        {
            elapsed = -1f;
            return 0f;
        }

        float smooth = progress * progress * (3f - 2f * progress);
        return 1f - smooth;
    }
}
