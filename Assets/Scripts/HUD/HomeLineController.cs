using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Home 主菜单的指针指示线：
/// 在 LineCenter 与 LineEndpoint 之间画一条白线；
/// 当鼠标悬停在 Buttons 下的某个按钮上时，把 LineEndpoint 移到该按钮配置的 LineEndPoint 位置，
/// 移出按钮后停在最后悬停的位置（不回到默认）。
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

    [Header("Line")]
    [SerializeField] private Color lineColor = Color.white;

    [SerializeField, Min(0f)] private float lineThickness = 2f;

    [Header("Hover Targets")]
    [Tooltip("每个按钮对应一个 LineEndPoint 目标位置（Line 本地坐标，即 LineEndPoint 在 Inspector 里的 anchoredPosition 坐标）。")]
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

        Vector2 targetPos = hovered.LineEndPoint;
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
    /// 用一组按钮重建悬停目标：把每个按钮当前的世界位置换算成 Line 本地坐标作为 LineEndPoint。
    /// 供 Set 切换时把悬停目标换成新一组的按钮。
    /// </summary>
    public void SetTargetButtons(IReadOnlyList<Button> buttons)
    {
        lastHoveredButton = null;

        if (buttons == null || buttons.Count == 0)
        {
            targets = Array.Empty<HomeLineTarget>();
            SetVerticesDirty();
            return;
        }

        HomeLineTarget[] next = new HomeLineTarget[buttons.Count];
        for (int i = 0; i < buttons.Count; i++)
        {
            Button button = buttons[i];
            if (button == null)
                continue;

            next[i] = new HomeLineTarget
            {
                Button = button,
                LineEndPoint = ButtonLocalPosition(button)
            };
        }

        targets = next;
        SetVerticesDirty();
    }

    private Vector2 ButtonLocalPosition(Button button)
    {
        RectTransform rect = button.transform as RectTransform;
        Vector3 world = rect != null ? rect.position : button.transform.position;
        return rectTransform.InverseTransformPoint(world);
    }

    /// <summary>把每个按钮当前的屏幕位置写入其 lineEndPoint，作为起点，之后可手工微调。</summary>
    [ContextMenu("Snap Targets To Buttons")]
    private void SnapTargetsToButtons()
    {
        if (targets == null)
            return;

        for (int i = 0; i < targets.Length; i++)
        {
            HomeLineTarget target = targets[i];
            if (target == null || target.Button == null)
                continue;

            RectTransform rect = target.Button.transform as RectTransform;
            if (rect != null)
                target.LineEndPoint = rect.localPosition;
        }

        SetVerticesDirty();
    }
}

/// <summary>某个按钮与其对应的 LineEndpoint 目标位置。</summary>
[Serializable]
public sealed class HomeLineTarget
{
    [Tooltip("悬停这个按钮时生效。")]
    [SerializeField] private Button button;

    [Tooltip("悬停该按钮时 LineEndpoint 要移动到的位置（Line 本地坐标）。")]
    [SerializeField] private Vector2 lineEndPoint;

    public Button Button
    {
        get => button;
        set => button = value;
    }

    public Vector2 LineEndPoint
    {
        get => lineEndPoint;
        set => lineEndPoint = value;
    }
}
