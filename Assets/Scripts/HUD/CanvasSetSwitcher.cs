using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Canvas 的多 Set 切换器：
/// 每个 Set 对应一组按钮 + Clock 的目标位置与缩放。
/// 切换时 Clock 平滑移动/缩放，旧 Set 按钮淡出、新 Set 按钮淡入（用 CanvasGroup）。
/// Line 的悬停目标也会跟着换成新 Set 的按钮。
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

    private int currentIndex = -1;
    private Coroutine transition;

    /// <summary>当前 Set 索引（-1 = 尚未初始化）。</summary>
    public int CurrentIndex => currentIndex;

    /// <summary>Set 数量。</summary>
    public int Count => sets != null ? sets.Length : 0;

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
            CanvasGroup group = sets[i].group;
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

        float fromAlpha = from != null && from.group != null ? from.group.alpha : 0f;
        float toAlpha = to.group != null ? to.group.alpha : 0f;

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

            if (from != null && from.group != null)
                from.group.alpha = Mathf.Lerp(fromAlpha, 0f, t);

            if (to.group != null)
                to.group.alpha = Mathf.Lerp(toAlpha, 1f, t);

            yield return null;
        }

        clock.anchoredPosition = to.clockPosition;
        clock.localScale = new Vector3(to.clockScale.x, to.clockScale.y, 1f);
        if (from != null && from.group != null)
            from.group.alpha = 0f;
        if (to.group != null)
            to.group.alpha = 1f;

        transition = null;
    }

    private void SetInteractable(CanvasSet set, bool active)
    {
        if (set == null || set.group == null)
            return;

        set.group.interactable = active;
        set.group.blocksRaycasts = active;
    }

    private void ApplyLineTargets(CanvasSet set)
    {
        if (lineController == null)
            return;

        lineController.SetTargetButtons(set.Buttons);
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

    [NonSerialized] private CanvasGroup group;
    [NonSerialized] private Button[] buttons;

    public CanvasGroup Group => group;
    public Button[] Buttons => buttons;

    /// <summary>缓存 CanvasGroup 与按钮列表（Awake 时调用）。</summary>
    public void Cache()
    {
        if (buttonsRoot == null)
        {
            group = null;
            buttons = Array.Empty<Button>();
            return;
        }

        group = buttonsRoot.GetComponent<CanvasGroup>();
        if (group == null)
            group = buttonsRoot.gameObject.AddComponent<CanvasGroup>();

        buttons = buttonsRoot.GetComponentsInChildren<Button>(true);
    }
}
