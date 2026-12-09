using UnityEngine;

/// <summary>
/// 让 ClockShadow 围绕 Clock 做椭圆环绕：只改变位置，不改变自身旋转。
/// 水平 / 垂直幅度按 Clock 的本地坐标计算，因此轨道会跟随 Clock 的旋转。
/// 运行时与编辑模式（可选）都会转动，方便直接在 Inspector 里调参。
/// </summary>
[DisallowMultipleComponent]
public sealed class ClockShadowController : MonoBehaviour
{
    private const float FullTurn = 360f;
    private const float MaxEditorDeltaTime = 0.1f;

    [Header("References")]
    [Tooltip("圆心，通常指向 Clock。留空时自动使用父物体的 RectTransform。")]
    [SerializeField] private RectTransform center;

    [Header("Orbit")]
    [Tooltip("转速，单位 度/秒。360 = 1 秒一圈，60 = 6 秒一圈。")]
    [SerializeField] private float speed = 60f;

    [Tooltip("左右幅度（Clock 本地单位）。")]
    [SerializeField, Min(0f)] private float radiusX = 40f;

    [Tooltip("上下幅度（Clock 本地单位）。")]
    [SerializeField, Min(0f)] private float radiusY = 40f;

    [Tooltip("起始角度（度）。0 = 正右，90 = 正上。")]
    [SerializeField] private float startAngle = 0f;

    [Tooltip("勾选 = 顺时针。")]
    [SerializeField] private bool clockwise = true;

    [Tooltip("圆心相对 Clock 中心的偏移（Clock 本地单位）。")]
    [SerializeField] private Vector2 centerOffset = Vector2.zero;

    [Header("Preview")]
    [Tooltip("编辑模式（不进入 Play）也持续转动，方便调参数。")]
    [SerializeField] private bool previewInEditMode = true;

    private RectTransform selfRect;
    private float angle;
    private float lastEditorTime = -1f;

    /// <summary>转速（度/秒）。</summary>
    public float Speed
    {
        get => speed;
        set => speed = value;
    }

    /// <summary>左右幅度（Clock 本地单位）。</summary>
    public float RadiusX
    {
        get => radiusX;
        set => radiusX = value;
    }

    /// <summary>上下幅度（Clock 本地单位）。</summary>
    public float RadiusY
    {
        get => radiusY;
        set => radiusY = value;
    }

    /// <summary>当前角度（度，0 = 正右）。</summary>
    public float Angle => angle;

    private float Direction => clockwise ? -1f : 1f;

    private void OnEnable()
    {
        angle = Mathf.Repeat(startAngle, FullTurn);
        lastEditorTime = -1f;
        Apply();
    }

    private void Update()
    {
        if (!Application.isPlaying && !previewInEditMode)
            return;

        angle = Mathf.Repeat(angle + Direction * speed * DeltaTime(), FullTurn);
        Apply();
    }

    /// <summary>立刻把 ClockShadow 摆到当前角度对应的位置。</summary>
    public void Apply()
    {
        if (selfRect == null)
            selfRect = transform as RectTransform;

        RectTransform rect = selfRect;
        RectTransform origin = center != null ? center : transform.parent as RectTransform;
        if (rect == null || origin == null)
            return;

        float rad = angle * Mathf.Deg2Rad;
        Vector2 offset = centerOffset + new Vector2(Mathf.Cos(rad) * radiusX, Mathf.Sin(rad) * radiusY);

        // 用 Clock 的本地空间换算成世界坐标：幅度按 Local 单位算，且只改位置不动旋转。
        Vector3 world = origin.TransformPoint(offset.x, offset.y, 0f);
        Vector3 position = rect.position;
        rect.position = new Vector3(world.x, world.y, position.z);
    }

    private float DeltaTime()
    {
        if (Application.isPlaying)
            return Time.deltaTime;

        // 编辑模式里 Time.deltaTime 不可靠，用真实时间差驱动预览。
        float now = Time.realtimeSinceStartup;
        float delta = lastEditorTime < 0f ? 0f : now - lastEditorTime;
        lastEditorTime = now;
        return Mathf.Clamp(delta, 0f, MaxEditorDeltaTime);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        // 改参数时回到起始角度，方便对照调整幅度。
        if (Application.isPlaying || !isActiveAndEnabled)
            return;

        angle = Mathf.Repeat(startAngle, FullTurn);
        Apply();
    }
#endif
}
