using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Canvas 的多 Set 切换器：
/// 每个 Set 对应一组按钮 + Clock 的目标位置与缩放。
/// 切换时 Clock 平滑移动/缩放，旧 Set 按钮淡出、新 Set 按钮淡入（用 CanvasGroup）。
/// Line 的悬停目标也会跟着换成新 Set 的按钮。运行时按 Esc 自动回到第一个 Set。
/// </summary>
[DisallowMultipleComponent]
public sealed class CanvasSetSwitcher : MonoBehaviour
{
    [Header("References")]
    [Tooltip("要移动/缩放的 Clock（通常是 Background 下的 Clock 容器）。")]
    [SerializeField] private RectTransform clock;

    [Tooltip("跟随切换悬停目标的 Line（HomeLineController），可为空。")]
    [SerializeField] private HomeLineController lineController;

    [Header("Sets")]
    [SerializeField] private CanvasSet[] sets = Array.Empty<CanvasSet>();

    [Header("Transition")]
    [Tooltip("切换动画时长（秒）。")]
    [SerializeField, Min(0f)] private float duration = 0.3f;

    [Tooltip("移动/缩放与淡入淡出共用的插值曲线。")]
    [SerializeField] private AnimationCurve ease = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Input")]
    [Tooltip("按 Esc 自动回到第一个 Set（索引 0）。已经在该 Set 时不做任何事。")]
    [SerializeField] private bool returnToFirstOnEscape = true;

    private int currentIndex = -1;
    private Coroutine transition;

    /// <summary>当前 Set 索引（-1 = 尚未初始化）。</summary>
    public int CurrentIndex => currentIndex;

    /// <summary>Set 数量。</summary>
    public int Count => sets != null ? sets.Length : 0;

    /// <summary>Clock 容器（供编辑器工具读取）。</summary>
    public RectTransform Clock => clock;

    /// <summary>所有 Set（供编辑器工具读取）。</summary>
    public CanvasSet[] Sets => sets;

    private void Awake()
    {
        for (int i = 0; i < sets.Length; i++)
            sets[i].Cache();
    }

    private void Start()
    {
        if (clock == null)
        {
            Debug.LogWarning("CanvasSetSwitcher 未配置 Clock。", this);
            return;
        }

        if (sets.Length > 0)
            ApplyImmediate(0);
    }

    private void Update()
    {
        if (!returnToFirstOnEscape)
            return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame)
            return;

        ReturnToFirst();
    }

    /// <summary>回到第一个 Set（索引 0）；已经在该 Set 时不做任何事。</summary>
    public void ReturnToFirst()
    {
        if (currentIndex <= 0)
            return;

        SwitchTo(0);
    }

    /// <summary>切换到指定索引的 Set。</summary>
    public void SwitchTo(int index)
    {
        if (clock == null)
        {
            Debug.LogWarning("CanvasSetSwitcher 未配置 Clock，无法切换。", this);
            return;
        }

        if (!IsValidIndex(index))
        {
            Debug.LogWarning($"CanvasSetSwitcher: 无效的 Set 索引 {index}。", this);
            return;
        }

        if (index == currentIndex)
            return;

        if (transition != null)
            StopCoroutine(transition);

        transition = StartCoroutine(TransitionRoutine(index));
    }

    /// <summary>切到下一个 Set（循环）。</summary>
    public void Next()
    {
        if (Count == 0)
            return;

        SwitchTo((currentIndex + 1) % Count);
    }

    /// <summary>切到上一个 Set（循环）。</summary>
    public void Previous()
    {
        if (Count == 0)
            return;

        SwitchTo((currentIndex - 1 + Count) % Count);
    }

    /// <summary>
    /// 编辑器用：把 Clock 立刻摆到指定 Set 的位置与缩放（不播动画、不改按钮与 Line）。
    /// </summary>
    public void ToSet(int index)
    {
        if (clock == null || !IsValidIndex(index))
            return;

        CanvasSet set = sets[index];
        clock.anchoredPosition = set.clockPosition;
        clock.localScale = new Vector3(set.clockScale.x, set.clockScale.y, 1f);
    }

    private bool IsValidIndex(int index)
    {
        return index >= 0 && index < sets.Length;
    }

    private void ApplyImmediate(int index)
    {
        CanvasSet target = sets[index];

        clock.anchoredPosition = target.clockPosition;
        clock.localScale = new Vector3(target.clockScale.x, target.clockScale.y, 1f);

        for (int i = 0; i < sets.Length; i++)
        {
            bool active = i == index;
            CanvasGroup group = sets[i].Group;
            if (group == null)
                continue;

            group.alpha = active ? 1f : 0f;
            group.interactable = active;
            group.blocksRaycasts = active;
        }

        currentIndex = index;
        ApplyLineTargets(target);
    }

    private IEnumerator TransitionRoutine(int targetIndex)
    {
        CanvasSet from = currentIndex >= 0 ? sets[currentIndex] : null;
        CanvasSet to = sets[targetIndex];

        Vector2 startPosition = clock.anchoredPosition;
        Vector2 startScale = new Vector2(clock.localScale.x, clock.localScale.y);

        float fromAlpha = from != null && from.Group != null ? from.Group.alpha : 0f;
        float toAlpha = to.Group != null ? to.Group.alpha : 0f;

        // 先取消 Line 渲染，避免切换过程中线跟着正在动画的 Clock 摆动而穿帮。
        SetLineVisible(false);

        // 交互与 Line 目标立即切换，淡入淡出只负责视觉。
        SetInteractable(from, false);
        SetInteractable(to, true);
        currentIndex = targetIndex;
        ApplyLineTargets(to);

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float p = duration <= 0f ? 1f : Mathf.Clamp01(elapsed / duration);
            float t = ease != null ? ease.Evaluate(p) : p;

            clock.anchoredPosition = Vector2.Lerp(startPosition, to.clockPosition, t);
            clock.localScale = new Vector3(
                Mathf.Lerp(startScale.x, to.clockScale.x, t),
                Mathf.Lerp(startScale.y, to.clockScale.y, t),
                1f);

            if (from != null && from.Group != null)
                from.Group.alpha = Mathf.Lerp(fromAlpha, 0f, t);

            if (to.Group != null)
                to.Group.alpha = Mathf.Lerp(toAlpha, 1f, t);

            yield return null;
        }

        clock.anchoredPosition = to.clockPosition;
        clock.localScale = new Vector3(to.clockScale.x, to.clockScale.y, 1f);
        if (from != null && from.Group != null)
            from.Group.alpha = 0f;
        if (to.Group != null)
            to.Group.alpha = 1f;

        // 动画结束（Clock 已就位）再恢复 Line（enabled=true）。
        // 此时 Line 仍处于「等待首个悬停」状态，不会立即渲染，玩家悬停第一个按钮后才画线。
        SetLineVisible(true);

        transition = null;
    }

    private void SetLineVisible(bool visible)
    {
        if (lineController != null)
            lineController.enabled = visible;
    }

    private void SetInteractable(CanvasSet set, bool active)
    {
        if (set == null || set.Group == null)
            return;

        set.Group.interactable = active;
        set.Group.blocksRaycasts = active;
    }

    private void ApplyLineTargets(CanvasSet set)
    {
        if (lineController == null)
            return;

        lineController.SetTargets(set.hoverTargets);
    }
}

/// <summary>一个菜单 Set：一组按钮 + Clock 的目标位置与缩放。</summary>
[Serializable]
public sealed class CanvasSet
{
    [Tooltip("备注/标识。")]
    public string name;

    [Tooltip("该 Set 的按钮容器（如 Set-Home）。淡入淡出用 CanvasGroup，缺了会自动补一个。")]
    public RectTransform buttonsRoot;

    [Tooltip("Clock 移动到的目标位置（Clock 父物体下的 anchoredPosition）。")]
    public Vector2 clockPosition;

    [Tooltip("Clock 的目标缩放（1 = 原始大小）。")]
    public Vector2 clockScale = Vector2.one;

    [Tooltip("该 Set 的悬停目标：每个按钮对应一个时钟小时编号（I~XII）。")]
    public HomeLineTarget[] hoverTargets = Array.Empty<HomeLineTarget>();

    [NonSerialized] private CanvasGroup group;

    public CanvasGroup Group => group;

    /// <summary>缓存 CanvasGroup（Awake 时调用）。</summary>
    public void Cache()
    {
        group = null;
        if (buttonsRoot == null)
            return;

        group = buttonsRoot.GetComponent<CanvasGroup>();
        if (group == null)
            group = buttonsRoot.gameObject.AddComponent<CanvasGroup>();
    }
}
