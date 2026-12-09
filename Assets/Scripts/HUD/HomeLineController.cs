using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Home 主菜单的指针指示线：
/// 在 LineCenter 与 LineEndpoint 之间画一条白线；
/// 悬停某个按钮时，把 LineEndpoint 移到该按钮对应的时钟小时点（I~XII）位置。
/// 小时点定义在 Clock 的本地坐标里，会随 Clock 的位置/缩放自动适应。
/// 只负责画线与改 LineEndpoint，不创建任何临时物体。
/// </summary>
[DisallowMultipleComponent]
public sealed class HomeLineController : MaskableGraphic
{
    [Header("References")]
    [Tooltip("线的一端（起点），通常是 Line 下的 LineCenter。")]
    [SerializeField] private RectTransform lineCenter;

    [Tooltip("线的另一端（终点），通常是 Line 下的 LineEndPoint。")]
    [SerializeField] private RectTransform lineEndPoint;

    [Tooltip("Clock，用于把 12 个小时点从 Clock 本地空间换算到 Line 本地空间。")]
    [SerializeField] private RectTransform clock;

    [Header("Line")]
    [SerializeField] private Color lineColor = Color.white;

    [SerializeField, Min(0f)] private float lineThickness = 2f;

    [Header("Clock Hour Points")]
    [Tooltip("I~XII 共 12 个端点（Clock 本地坐标）。索引 0 = XII（12 点方向），1 = I，… 11 = XI。")]
    [SerializeField] private Vector2[] clockEndPoints = Array.Empty<Vector2>();

    [Tooltip("生成正圆 12 点时使用的半径（Clock 本地单位）。")]
    [SerializeField, Min(0f)] private float hourRadius = 180f;

    [Header("Hover Targets")]
    [Tooltip("每个按钮对应一个时钟小时编号（I~XII）。")]
    [SerializeField] private HomeLineTarget[] targets = Array.Empty<HomeLineTarget>();

    /// <summary>Line 实际指向的按钮发生变化时触发（含第一次悬停；移出后仍指向最后一个按钮，不触发）。</summary>
    public event Action<Button> HoveredButtonChanged;

    private Button lastHoveredButton;

    protected override void Awake()
    {
        base.Awake();
        // 只负责画线，不拦截鼠标，否则会挡住按钮的悬停/点击。
        raycastTarget = false;
    }

    private void Reset()
    {
        GenerateHourPoints();
    }

    private void Update()
    {
        if (lineEndPoint == null)
            return;

        HomeLineTarget hovered = FindHoveredTarget();
        Button hoveredButton = hovered != null ? hovered.Button : null;

        // 只在 Line 实际指向的按钮发生变化时触发一次（移出按钮后仍指向最后一个按钮，不会触发）。
        if (hoveredButton != null && hoveredButton != lastHoveredButton)
        {
            lastHoveredButton = hoveredButton;
            HoveredButtonChanged?.Invoke(hoveredButton);
        }

        if (hovered == null)
            return; // 没有悬停任何按钮：停在最后位置。

        if (clock == null)
            return;

        Vector2 targetPos = HourPointInLineLocal(hovered.Hour);
        if (lineEndPoint.anchoredPosition != targetPos)
        {
            lineEndPoint.anchoredPosition = targetPos;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (lineCenter == null || lineEndPoint == null)
            return;

        Vector2 a = rectTransform.InverseTransformPoint(lineCenter.position);
        Vector2 b = rectTransform.InverseTransformPoint(lineEndPoint.position);

        Vector2 dir = b - a;
        float length = dir.magnitude;
        if (length < 0.0001f)
            return;

        Vector2 perp = new Vector2(-dir.y, dir.x) / length * (lineThickness * 0.5f);

        UIVertex vertex = UIVertex.simpleVert;
        vertex.color = lineColor;

        int index = vh.currentVertCount;

        vertex.position = new Vector3(a.x - perp.x, a.y - perp.y, 0f);
        vertex.uv0 = new Vector2(0f, 0f);
        vh.AddVert(vertex);

        vertex.position = new Vector3(a.x + perp.x, a.y + perp.y, 0f);
        vertex.uv0 = new Vector2(1f, 0f);
        vh.AddVert(vertex);

        vertex.position = new Vector3(b.x + perp.x, b.y + perp.y, 0f);
        vertex.uv0 = new Vector2(1f, 1f);
        vh.AddVert(vertex);

        vertex.position = new Vector3(b.x - perp.x, b.y - perp.y, 0f);
        vertex.uv0 = new Vector2(0f, 1f);
        vh.AddVert(vertex);

        vh.AddTriangle(index, index + 1, index + 2);
        vh.AddTriangle(index, index + 2, index + 3);
    }

    private HomeLineTarget FindHoveredTarget()
    {
        if (targets == null)
            return null;

        Pointer pointer = Pointer.current;
        if (pointer == null)
            return null;

        Vector2 screenPos = pointer.position.ReadValue();
        Camera cam = GetCanvasCamera();

        for (int i = 0; i < targets.Length; i++)
        {
            HomeLineTarget target = targets[i];
            if (target == null || target.Button == null)
                continue;

            RectTransform rect = target.Button.transform as RectTransform;
            if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, cam))
                return target;
        }

        return null;
    }

    private Camera GetCanvasCamera()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
            return null;

        return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    /// <summary>
    /// 换成一组新的悬停目标（button + 小时编号），供 Set 切换时使用。
    /// </summary>
    public void SetTargets(IReadOnlyList<HomeLineTarget> newTargets)
    {
        lastHoveredButton = null;

        if (newTargets == null || newTargets.Count == 0)
        {
            targets = Array.Empty<HomeLineTarget>();
            SetVerticesDirty();
            return;
        }

        targets = new HomeLineTarget[newTargets.Count];
        for (int i = 0; i < newTargets.Count; i++)
            targets[i] = newTargets[i];

        SetVerticesDirty();
    }

    /// <summary>把 I~XII 的 12 个小时点按正圆生成到 clockEndPoints（使用 hourRadius）。</summary>
    [ContextMenu("Generate Hour Points (Circle)")]
    private void GenerateHourPoints()
    {
        clockEndPoints = new Vector2[12];
        for (int i = 0; i < 12; i++)
        {
            float angle = (90f - i * 30f) * Mathf.Deg2Rad;
            clockEndPoints[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * hourRadius;
        }

        SetVerticesDirty();
    }

    private Vector2 HourPointInLineLocal(int hour)
    {
        Vector2 local = GetHourLocalPoint(hour);
        Vector3 world = clock.TransformPoint(local.x, local.y, 0f);
        return rectTransform.InverseTransformPoint(world);
    }

    private Vector2 GetHourLocalPoint(int hour)
    {
        int index = Mathf.Clamp(hour, 1, 12) % 12; // 12 -> 0（XII），1..11 不变。
        if (clockEndPoints != null && clockEndPoints.Length > index)
            return clockEndPoints[index];

        // 兜底：按 hourRadius 画正圆。
        float angle = (90f - index * 30f) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * hourRadius;
    }
}

/// <summary>某个按钮与其对应的时钟小时编号（I~XII）。</summary>
[Serializable]
public sealed class HomeLineTarget
{
    [Tooltip("悬停这个按钮时生效。")]
    [SerializeField] private Button button;

    [Tooltip("该按钮对应的时钟小时编号：1 = I，… 12 = XII。")]
    [SerializeField, Range(1, 12)] private int hour = 12;

    public Button Button
    {
        get => button;
        set => button = value;
    }

    public int Hour
    {
        get => hour;
        set => hour = Mathf.Clamp(value, 1, 12);
    }

    /// <summary>把 1~12 转成罗马数字 I~XII。</summary>
    public static string HourLabel(int hour)
    {
        string[] labels = { "XII", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI" };
        int index = Mathf.Clamp(hour, 1, 12) % 12;
        return labels[index];
    }
}
