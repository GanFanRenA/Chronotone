using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Canvas 上的异步场景加载器：
/// 点击「进入场景」按钮（按按钮名匹配，见 <see cref="mappings"/>）后，
/// 先淡入全屏加载遮罩并开始旋转加载动画，同时用 <see cref="SceneManager.LoadSceneAsync(string, LoadSceneMode)"/>
/// 异步加载目标场景；加载到 90%（allowSceneActivation = false）后暂停激活，
/// 等遮罩完全显示且达到最短展示时长后再激活进入对应场景。
/// 遮罩与加载动画都在运行时自动创建（挂载点必须是 Canvas），不依赖任何美术资源。
/// </summary>
[DisallowMultipleComponent]
public sealed class AsyncSceneLoader : MonoBehaviour
{
    /// <summary>按钮名 → 场景名 映射。</summary>
    [Serializable]
    public sealed class SceneMapping
    {
        [Tooltip("按钮的 GameObject 名（例如 CityBlue）。")]
        public string buttonName;

        [Tooltip("目标场景名（Build Settings 中的场景名，不含 .unity，例如 HotAbnormal(Remix)）。")]
        public string sceneName;
    }

    [Header("Scene Mapping")]
    [Tooltip("按钮名 → 场景名。命中后点击该按钮即加载对应场景；未列出的按钮按自身名字自动匹配场景。")]
    [SerializeField] private SceneMapping[] mappings = Array.Empty<SceneMapping>();

    [Header("Loading Overlay")]
    [Tooltip("加载遮罩底色（建议半透明深色）。")]
    [SerializeField] private Color overlayColor = new Color(0.02f, 0.02f, 0.05f, 0.88f);

    [Tooltip("遮罩淡入时长（秒）。")]
    [SerializeField, Min(0f)] private float fadeInDuration = 0.25f;

    [Tooltip("加载动画最短展示时长（秒），避免场景秒开时闪烁。")]
    [SerializeField, Min(0f)] private float minShowDuration = 0.5f;

    [Header("Spinner")]
    [Tooltip("加载指针半径（Canvas 单位）。")]
    [SerializeField, Min(8f)] private float spinnerRadius = 56f;

    [Tooltip("圆环粗细（Canvas 单位）。")]
    [SerializeField, Min(1f)] private float ringThickness = 4f;

    [Tooltip("加载指针转速（度/秒）。")]
    [SerializeField] private float spinSpeed = 150f;

    [Tooltip("加载动画颜色。")]
    [SerializeField] private Color spinnerColor = Color.white;

    private Canvas canvas;
    private RectTransform overlayRoot;
    private CanvasGroup overlayGroup;
    private RectTransform hand;
    private bool loading;

    /// <summary>是否正在加载场景。</summary>
    public bool IsLoading => loading;

    private void Awake()
    {
        canvas = GetComponent<Canvas>();
        if (canvas == null)
            canvas = GetComponentInParent<Canvas>();

        if (canvas == null)
        {
            Debug.LogWarning("AsyncSceneLoader 必须挂在 Canvas 上。", this);
            return;
        }

        WireButtons();
    }

    private void Update()
    {
        if (loading && hand != null)
            hand.Rotate(0f, 0f, -spinSpeed * Time.unscaledDeltaTime);
    }

    /// <summary>
    /// 扫描 Canvas 下所有 Button，把能解析出目标场景的按钮接上异步加载。
    /// 普通按钮（Back / Next / Setting 等）解析不到场景时会静默跳过。
    /// </summary>
    private void WireButtons()
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
        {
            if (button == null)
                continue;

            string sceneName = ResolveSceneName(button.name);
            if (string.IsNullOrEmpty(sceneName))
                continue;

            if (!SceneExistsInBuild(sceneName))
            {
                // 只在显式配置了映射时才提示，避免为普通按钮刷警告。
                if (HasMapping(button.name))
                    Debug.LogWarning($"AsyncSceneLoader: 按钮 {button.name} 映射的场景 {sceneName} 不在 Build Settings 中，跳过。", this);
                continue;
            }

            Button captured = button;
            string capturedScene = sceneName;
            button.onClick.AddListener(() => LoadScene(capturedScene));
        }
    }

    /// <summary>解析按钮对应的场景名：先查映射表，未命中则用按钮名本身。</summary>
    private string ResolveSceneName(string buttonName)
    {
        if (mappings != null)
        {
            for (int i = 0; i < mappings.Length; i++)
            {
                SceneMapping mapping = mappings[i];
                if (mapping != null && string.Equals(mapping.buttonName, buttonName, StringComparison.Ordinal))
                    return mapping.sceneName;
            }
        }

        return buttonName;
    }

    private bool HasMapping(string buttonName)
    {
        if (mappings == null)
            return false;

        for (int i = 0; i < mappings.Length; i++)
        {
            SceneMapping mapping = mappings[i];
            if (mapping != null && string.Equals(mapping.buttonName, buttonName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>判断场景名是否存在于 Build Settings。</summary>
    private static bool SceneExistsInBuild(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
            return false;

        int count = SceneManager.sceneCountInBuildSettings;
        for (int i = 0; i < count; i++)
        {
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            if (string.Equals(Path.GetFileNameWithoutExtension(path), sceneName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>开始异步加载指定场景（也可由按钮 onClick 直接以字符串参数调用）。</summary>
    public void LoadScene(string sceneName)
    {
        if (loading)
            return;

        if (string.IsNullOrWhiteSpace(sceneName))
        {
            Debug.LogWarning("AsyncSceneLoader: 场景名为空。", this);
            return;
        }

        loading = true;
        StartCoroutine(LoadRoutine(sceneName));
    }

    private IEnumerator LoadRoutine(string sceneName)
    {
        EnsureOverlay();
        if (overlayRoot == null)
        {
            loading = false;
            yield break;
        }

        overlayRoot.gameObject.SetActive(true);
        overlayGroup.blocksRaycasts = true;

        // 淡入遮罩（用 unscaledTime，场景加载卡顿时动画也保持顺滑）。
        float fadeStart = Time.unscaledTime;
        while (fadeInDuration > 0f)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - fadeStart) / fadeInDuration);
            overlayGroup.alpha = t;
            if (t >= 1f)
                break;
            yield return null;
        }
        overlayGroup.alpha = 1f;

        AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
        if (operation == null)
        {
            Debug.LogWarning($"AsyncSceneLoader: 无法加载场景 {sceneName}。", this);
            loading = false;
            overlayGroup.blocksRaycasts = false;
            overlayRoot.gameObject.SetActive(false);
            yield break;
        }

        // 加载到 90% 即就绪，但先不激活；等最短展示时长满足后再进入，避免卡顿与闪烁。
        operation.allowSceneActivation = false;
        float showEnd = fadeStart + minShowDuration;

        while (!operation.isDone)
        {
            if (operation.progress >= 0.9f && Time.unscaledTime >= showEnd)
                break;

            yield return null;
        }

        operation.allowSceneActivation = true;
        // 激活后 Home 场景卸载，本组件与遮罩随之销毁，无需手动隐藏。
    }

    private void EnsureOverlay()
    {
        if (overlayRoot != null)
            return;

        if (canvas == null)
        {
            Debug.LogWarning("AsyncSceneLoader: 未找到 Canvas，无法创建加载遮罩。", this);
            return;
        }

        GameObject rootGo = new GameObject("LoadingOverlay", typeof(RectTransform), typeof(CanvasGroup));
        rootGo.transform.SetParent(canvas.transform, false);
        overlayRoot = rootGo.GetComponent<RectTransform>();
        overlayGroup = rootGo.GetComponent<CanvasGroup>();
        overlayGroup.alpha = 0f;
        overlayGroup.interactable = true;
        overlayGroup.blocksRaycasts = false;

        Stretch(overlayRoot);
        overlayRoot.SetAsLastSibling();

        // 全屏遮罩（拦截点击）。
        GameObject dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(rootGo.transform, false);
        Image dim = dimGo.GetComponent<Image>();
        dim.color = overlayColor;
        dim.raycastTarget = true;
        Stretch((RectTransform)dimGo.transform);

        // 加载动画容器（居中）。
        GameObject spinnerGo = new GameObject("Spinner", typeof(RectTransform));
        spinnerGo.transform.SetParent(rootGo.transform, false);
        Center((RectTransform)spinnerGo.transform, spinnerRadius * 2f, spinnerRadius * 2f);

        // 圆环。
        GameObject ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
        ringGo.transform.SetParent(spinnerGo.transform, false);
        Image ring = ringGo.GetComponent<Image>();
        ring.sprite = CreateRingSprite(spinnerRadius, ringThickness, spinnerColor);
        ring.color = spinnerColor;
        ring.raycastTarget = false;
        Center((RectTransform)ringGo.transform, spinnerRadius * 2f, spinnerRadius * 2f);

        // 指针（绕中心旋转，像时钟指针）。
        GameObject handGo = new GameObject("Hand", typeof(RectTransform), typeof(Image));
        handGo.transform.SetParent(spinnerGo.transform, false);
        hand = (RectTransform)handGo.transform;
        Image handImage = handGo.GetComponent<Image>();
        handImage.color = spinnerColor;
        handImage.raycastTarget = false;
        float handLength = Mathf.Max(spinnerRadius - ringThickness, 1f);
        hand.sizeDelta = new Vector2(Mathf.Max(ringThickness * 0.7f, 1f), handLength);
        hand.pivot = new Vector2(0.5f, 0f);
        hand.anchoredPosition = Vector2.zero;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void Center(RectTransform rect, float width, float height)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = Vector2.zero;
    }

    /// <summary>程序化生成圆环 Sprite（带简单抗锯齿），避免依赖美术资源。</summary>
    private static Sprite CreateRingSprite(float outerRadius, float thickness, Color color)
    {
        int size = Mathf.Max(8, Mathf.CeilToInt(outerRadius * 2f));
        float innerRadius = Mathf.Max(outerRadius - thickness, 0f);
        float center = (size - 1) * 0.5f;
        const float AntiAlias = 1.5f;

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "AsyncSceneLoader.Ring";
        var pixels = new Color32[size * size];
        Color32 baseColor = (Color32)color;
        var transparent = new Color32(0, 0, 0, 0);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float innerEdge = Mathf.Clamp01((dist - innerRadius) / AntiAlias);
                float outerEdge = Mathf.Clamp01((outerRadius - dist) / AntiAlias);
                float alpha = Mathf.Min(innerEdge, outerEdge);
                if (alpha <= 0f)
                {
                    pixels[y * size + x] = transparent;
                }
                else
                {
                    baseColor.a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = baseColor;
                }
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, false);

        var sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 1f);
        sprite.name = "AsyncSceneLoader.Ring";
        return sprite;
    }
}
