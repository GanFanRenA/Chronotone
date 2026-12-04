using TMPro;
using UnityEngine;

/// <summary>
/// 游玩时的状态面板：显示复活次数（Revive）与当前歌曲时间（Time，mm:ss.ff）。
/// 挂在 Canvas 的 StatPanel 上即可；运行时会自动创建（或复用）两个文本子物体。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayStatPanel : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Player player;
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField] private RectTransform container;

    [Header("Text")]
    [SerializeField, Min(4f)] private float fontSize = 14f;
    [SerializeField] private Color labelColor = Color.white;
    [SerializeField] private Color valueColor = new Color(1f, 0.9f, 0.5f, 1f);
    [SerializeField] private string reviveLabel = "Revive";
    [SerializeField] private string timeLabel = "Time";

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

        if (player == null)
            player = FindFirstObjectByType<Player>();

        // 同一个面板上如果误挂了日志 Console，会与状态文本重叠，这里自动禁用。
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

        // 主动加载 TMP Settings，避免首个 TMP 文本在 Awake 中提前返回。
        TMP_Settings.LoadDefaultSettings();
        TMP_FontAsset font = ResolveFont();
        if (font == null)
        {
            Debug.LogError(
                "GameplayStatPanel: 找不到可用的 TMP 字体。",
                this);
            return;
        }

        reviveText = EnsureText(
            "Revive", font, TextAlignmentOptions.Left);
        timeText = EnsureText(
            "Time", font, TextAlignmentOptions.Right);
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

        reviveText.text =
            $"{reviveLabel}: {ToColorTag(valueColor)}" +
            $"{player.ReviveCount}</color>";
        timeText.text =
            $"{timeLabel}: {ToColorTag(valueColor)}" +
            $"{FormatSongTime(player.SongTime)}</color>";
    }

    private TextMeshProUGUI EnsureText(
        string objectName,
        TMP_FontAsset font,
        TextAlignmentOptions alignment)
    {
        Transform existing = container.Find(objectName);
        TextMeshProUGUI text;
        if (existing != null)
        {
            text = existing.GetComponent<TextMeshProUGUI>();
        }
        else
        {
            var textObject = new GameObject(
                objectName,
                typeof(RectTransform));
            textObject.layer = gameObject.layer;
            RectTransform textRect =
                textObject.transform as RectTransform;
            textRect.SetParent(container, false);
            text = textObject.AddComponent<TextMeshProUGUI>();
        }

        if (text == null)
        {
            Debug.LogError(
                $"GameplayStatPanel: 创建 {objectName} 文本失败。",
                this);
            return null;
        }

        text.font = font;
        text.fontSize = fontSize;
        text.color = labelColor;
        text.alignment = alignment;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;

        RectTransform rectTransform = text.rectTransform;
        rectTransform.SetParent(container, false);
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.one;
        rectTransform.offsetMin = Vector2.zero;
        rectTransform.offsetMax = Vector2.zero;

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

    private static string ToColorTag(Color color)
    {
        return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>";
    }
}
