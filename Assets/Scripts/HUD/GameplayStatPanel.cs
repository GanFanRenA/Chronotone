using TMPro;
using UnityEngine;

/// <summary>
/// 游玩时的状态面板：复用 StatPanel 现有排版，显示复活次数与当前歌曲时间。
/// 不显示 "Revive" / "Time" 字段名文字，只写数值。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayStatPanel : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Player player;
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField] private RectTransform container;

    [Header("Fallback Text")]
    [SerializeField, Min(4f)] private float fontSize = 24f;
    [SerializeField] private Color fallbackColor = Color.white;

    private TextMeshProUGUI reviveText;
    private TextMeshProUGUI timeText;
    private bool active;

    private void Awake()
    {
        if (container == null)
            container = transform as RectTransform;
    }

    private void Start()
    {
        if (container == null)
        {
            Debug.LogError(
                "GameplayStatPanel 需要挂在 UI 节点（RectTransform）上",
                this);
            return;
        }

        if (!GameSettingsSO.LoadDefault().ShowTimeDeath)
        {
            enabled = false;
            return;
        }

        if (player == null)
            player = FindFirstObjectByType<Player>();

        // 同一面板上误挂的日志 Console 会与状态文本重叠，自动禁用。
        GameplayConsole console = GetComponent<GameplayConsole>();
        if (console != null && console.enabled)
        {
            Debug.LogWarning(
                "GameplayStatPanel: 同一物体上还挂着 GameplayConsole，" +
                "已禁用以免与状态文本重叠。",
                this);
            console.enabled = false;
        }

        if (player == null)
        {
            Debug.LogWarning(
                "GameplayStatPanel 未找到 Player，状态不会更新",
                this);
            return;
        }

        reviveText = EnsureText("Revive", TextAlignmentOptions.Left);
        timeText = EnsureText("Time", TextAlignmentOptions.Right);
        if (reviveText == null || timeText == null)
            return;

        active = true;
        Refresh();
    }

    private void Update()
    {
        if (active)
            Refresh();
    }

    private void Refresh()
    {
        if (player == null)
            return;

        // 只写数值，不写 Revive / Time 标签。
        if (reviveText != null)
            reviveText.text = player.ReviveCount.ToString();
        if (timeText != null)
            timeText.text = FormatSongTime(player.SongTime);
    }

    /// <summary>
    /// 优先复用 StatPanel 下已有的 Revive/Time 文本（保留其字体、字号、位置、对齐）；
    /// 只有在缺失时才按兜底样式创建。
    /// </summary>
    private TextMeshProUGUI EnsureText(
        string objectName,
        TextAlignmentOptions alignment)
    {
        Transform existing = container.Find(objectName);
        if (existing != null)
        {
            TextMeshProUGUI found = existing.GetComponent<TextMeshProUGUI>();
            if (found == null)
            {
                Debug.LogError(
                    $"GameplayStatPanel: {objectName} 上没有 TextMeshProUGUI。",
                    this);
            }

            return found;
        }

        TMP_FontAsset font = ResolveFont();
        if (font == null)
        {
            Debug.LogError(
                "GameplayStatPanel: 找不到可用的 TMP 字体，无法创建文本。",
                this);
            return null;
        }

        var textObject = new GameObject(
            objectName,
            typeof(RectTransform));
        textObject.layer = gameObject.layer;
        RectTransform rectTransform = textObject.transform as RectTransform;
        rectTransform.SetParent(container, false);
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.one;
        rectTransform.offsetMin = Vector2.zero;
        rectTransform.offsetMax = Vector2.zero;

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (text == null)
        {
            Debug.LogError(
                $"GameplayStatPanel: 创建 {objectName} 文本失败。",
                this);
            return null;
        }

        text.font = font;
        text.fontSize = fontSize;
        text.color = fallbackColor;
        text.alignment = alignment;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
    }

    /// <summary>把歌曲时间格式化为 mm:ss.ff（分钟:秒.百分秒），与 00:00.00 对齐。</summary>
    private static string FormatSongTime(double songTime)
    {
        if (songTime < 0d)
            songTime = 0d;

        int totalCentiseconds = Mathf.RoundToInt(
            (float)(songTime * 100d));
        int minutes = totalCentiseconds / 6000;
        int seconds = totalCentiseconds / 100 % 60;
        int centiseconds = totalCentiseconds % 100;
        return $"{minutes:00}:{seconds:00}.{centiseconds:00}";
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

        if (TMP_Settings.instance == null)
            return null;

        return TMP_Settings.defaultFontAsset;
    }
}
