using TMPro;
using UnityEngine;

/// <summary>
/// 开局倒数：进入 MusicScene 后先显示 3 → 2 → 1，再开始播放。
/// 按 wall-clock 秒倒数（Time.unscaledDeltaTime），与 BPM/beat 无关。
/// 组件挂在 Canvas 下的 Countdown 节点上（同一物体带 TextMeshProUGUI）；
/// 若文本缺失，则运行时按兜底样式创建一个，避免强依赖场景手配。
///
/// 倒数期间玩家无法操作：由 <see cref="Player"/> 在倒数结束前不启动播放保证，
/// 本组件只负责「显示」，真正开播时机由 Player 的倒数协程掌握。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayCountdown : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private TextMeshProUGUI label;

    [Header("Fallback（文本缺失时自动创建）")]
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField, Min(24f)] private float fallbackFontSize = 120f;
    [SerializeField] private Color fallbackColor = Color.white;

    private float remaining;
    private bool active;

    /// <summary>倒数是否仍在进行。</summary>
    public bool IsActive => active;

    /// <summary>剩余秒数（调试 / 状态面板用）。</summary>
    public float Remaining => remaining;

    private void Awake()
    {
        if (label == null)
            label = GetComponent<TextMeshProUGUI>();

        if (label == null)
            label = EnsureLabel();

        if (label != null)
            label.text = string.Empty;
    }

    /// <summary>开始倒数：从 seconds 秒开始显示 3/2/1，归零后自动隐藏。</summary>
    public void Begin(float seconds)
    {
        remaining = Mathf.Max(0f, seconds);
        active = remaining > 0f;
        Refresh();
    }

    private void Update()
    {
        if (!active)
            return;

        remaining -= Time.unscaledDeltaTime;
        if (remaining <= 0f)
        {
            remaining = 0f;
            active = false;
            Refresh();
            return;
        }

        Refresh();
    }

    private void Refresh()
    {
        if (label == null)
            return;

        label.text = active
            ? Mathf.CeilToInt(remaining).ToString()
            : string.Empty;
    }

    private TextMeshProUGUI EnsureLabel()
    {
        TMP_FontAsset font = ResolveFont();
        if (font == null)
        {
            Debug.LogError(
                "GameplayCountdown: 找不到可用的 TMP 字体，无法创建倒数文本。",
                this);
            return null;
        }

        var textObject = new GameObject(
            "CountdownText",
            typeof(RectTransform));
        textObject.layer = gameObject.layer;
        RectTransform rect = textObject.transform as RectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(400f, 200f);
        rect.anchoredPosition = Vector2.zero;

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (text == null)
        {
            Debug.LogError(
                "GameplayCountdown: 创建倒数文本失败。",
                this);
            Destroy(textObject);
            return null;
        }

        text.font = font;
        text.fontSize = fallbackFontSize;
        text.color = fallbackColor;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private TMP_FontAsset ResolveFont()
    {
        if (fontAsset != null)
            return fontAsset;

        // 直接从 Resources 读取默认字体，绕开 TMP_Settings 的懒加载。
        TMP_FontAsset loaded = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        if (loaded != null)
            return loaded;

        TMP_FontAsset[] fonts =
            Resources.LoadAll<TMP_FontAsset>("Fonts & Materials");
        if (fonts != null)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null)
                    return fonts[i];
            }
        }

        if (TMP_Settings.instance != null)
            return TMP_Settings.defaultFontAsset;

        return null;
    }
}
