using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 判定晕影（Vignette）：全屏四边的方形着色带（非径向）。
/// 挂在 CanvasPrefab 的 Canvas 根节点上，运行时自动创建（或复用名为 Vignette 的 Image 子物体）
/// 一张全屏方形边缘渐变图：中心透明、仅四边着色。每次判定结算时闪一下：
///   - Perfect 金色
///   - Great 蓝色
///   - Bad / Miss 红色
/// 纯显示层：只订阅 <see cref="BasicJudgement.JudgementResolved"/>，
/// 不改判定 / 轨道 / 计分流程；晕影作为 Canvas 第一个子物体渲染在其它 HUD 之下。
/// </summary>
[DisallowMultipleComponent]
public sealed class JudgementVignette : MonoBehaviour
{
    [Header("Colors")]
    [SerializeField] private Color perfectColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color greatColor = new Color(0.3f, 0.65f, 1f, 1f);
    [SerializeField] private Color badMissColor = new Color(1f, 0.18f, 0.16f, 1f);

    [Header("Flash")]
    [Tooltip("闪到峰值时的边缘 alpha（0~1）。")]
    [SerializeField, Range(0f, 1f)] private float peakAlpha = 0.5f;
    [SerializeField, Min(0.001f)] private float attackDuration = 0.03f;
    [SerializeField, Min(0.05f)] private float duration = 0.3f;

    [Header("Vignette Shape")]
    [Tooltip("晕影中心透明区的归一化边界（0~1，1 为屏幕边缘）：边界内完全透明，只给四边留下着色带。")]
    [SerializeField, Range(0f, 0.99f)] private float innerEdge = 0.8f;
    [Tooltip("晕影完全着色的归一化边界（>= innerEdge，通常取 1）。")]
    [SerializeField, Range(0.5f, 1f)] private float outerEdge = 1f;
    [Tooltip("贴图边长（像素），值越大四边渐变更细腻。")]
    [SerializeField, Min(32)] private int spriteSize = 256;

    private BasicJudgement judgement;
    private Image vignetteImage;
    private Sprite vignetteSprite;
    private Texture2D vignetteTexture;
    private bool subscribed;
    private float flashElapsed = -1f;
    private Color flashColor;

    private void Start()
    {
        Player player = FindFirstObjectByType<Player>();
        judgement = player != null
            ? player.GetComponent<BasicJudgement>()
            : null;

        if (judgement == null)
        {
            Debug.LogWarning(
                "JudgementVignette 未找到 Player / BasicJudgement，晕影不会显示。",
                this);
            enabled = false;
            return;
        }

        if (!GameSettingsSO.LoadDefault().ShowVignette)
        {
            enabled = false;
            return;
        }

        EnsureVignetteImage();

        judgement.JudgementResolved += HandleJudgement;
        subscribed = true;
    }

    private void OnDestroy()
    {
        Unsubscribe();
        CleanupGeneratedAssets();
    }

    private void OnDisable()
    {
        flashElapsed = -1f;
        ApplyFlash(0f);
    }

    private void Update()
    {
        if (flashElapsed < 0f)
            return;

        flashElapsed += Time.unscaledDeltaTime;
        float intensity = EvaluateFlash(flashElapsed);
        ApplyFlash(intensity);

        if (intensity <= 0f)
            flashElapsed = -1f;
    }

    private void HandleJudgement(JudgementResult result)
    {
        flashColor = GetColor(result.Grade);
        flashElapsed = 0f;
        ApplyFlash(0f);
    }

    /// <summary>快速升到峰值后线性衰减，呈现「闪一下」。</summary>
    private float EvaluateFlash(float elapsed)
    {
        float attack = Mathf.Max(0.001f, attackDuration);
        if (elapsed <= attack)
            return Mathf.Clamp01(elapsed / attack);

        float decay = Mathf.Max(0.001f, duration - attack);
        return 1f - Mathf.Clamp01((elapsed - attack) / decay);
    }

    private void ApplyFlash(float intensity)
    {
        if (vignetteImage == null)
            return;

        float alpha = peakAlpha * intensity;
        vignetteImage.color = new Color(
            flashColor.r,
            flashColor.g,
            flashColor.b,
            alpha);
        vignetteImage.enabled = alpha > 0.001f;
    }

    private Color GetColor(JudgementGrade grade)
    {
        switch (grade)
        {
            case JudgementGrade.Perfect:
                return perfectColor;
            case JudgementGrade.Great:
                return greatColor;
            default:
                return badMissColor;
        }
    }

    /// <summary>复用 Prefab 里已有的 Vignette 子物体，否则运行时创建一张全屏 Image。</summary>
    private void EnsureVignetteImage()
    {
        Transform existing = transform.Find("Vignette");
        if (existing != null)
        {
            vignetteImage = existing.GetComponent<Image>();
            if (vignetteImage != null)
            {
                if (vignetteImage.sprite == null)
                {
                    vignetteSprite = CreateVignetteSprite();
                    vignetteImage.sprite = vignetteSprite;
                }

                vignetteImage.type = Image.Type.Simple;
                vignetteImage.preserveAspect = false;
                vignetteImage.raycastTarget = false;
                vignetteImage.color = new Color(1f, 1f, 1f, 0f);
                vignetteImage.enabled = false;
                return;
            }

            Debug.LogWarning(
                "JudgementVignette: 已存在名为 Vignette 的物体但没有 Image 组件，将重新创建。",
                this);
        }

        var vignetteObject = new GameObject(
            "Vignette",
            typeof(RectTransform));
        vignetteObject.layer = gameObject.layer;

        RectTransform rect = vignetteObject.transform as RectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.SetSiblingIndex(0);

        vignetteImage = vignetteObject.AddComponent<Image>();
        vignetteSprite = CreateVignetteSprite();
        vignetteImage.sprite = vignetteSprite;
        vignetteImage.type = Image.Type.Simple;
        vignetteImage.preserveAspect = false;
        vignetteImage.raycastTarget = false;
        vignetteImage.color = new Color(1f, 1f, 1f, 0f);
        vignetteImage.enabled = false;
    }

    private Sprite CreateVignetteSprite()
    {
        int size = Mathf.Clamp(spriteSize, 32, 1024);
        var texture = new Texture2D(
            size,
            size,
            TextureFormat.RGBA32,
            false)
        {
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        vignetteTexture = texture;

        float center = (size - 1) * 0.5f;
        float half = Mathf.Max(center, 0.0001f);
        float inner = Mathf.Clamp(innerEdge, 0f, 0.99f);
        float outer = Mathf.Clamp(outerEdge, inner + 0.01f, 1f);
        float range = Mathf.Max(0.0001f, outer - inner);

        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // 到最近屏幕边缘的归一化距离：取 X/Y 较大者（方形过渡），
                // 中心为 0、四边为 1，因此只在四边留下方形着色带，不影响视野中心。
                float nx = Mathf.Abs(x - center) / half;
                float ny = Mathf.Abs(y - center) / half;
                float edge = Mathf.Max(nx, ny);

                float t = Mathf.Clamp01((edge - inner) / range);
                // 中心完全透明、四边完全着色，smoothstep 过渡。
                float alpha = t * t * (3f - 2f * t);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();

        return Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f);
    }

    private void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (judgement != null)
            judgement.JudgementResolved -= HandleJudgement;
        subscribed = false;
    }

    private void CleanupGeneratedAssets()
    {
        if (vignetteSprite != null)
        {
            Destroy(vignetteSprite);
            vignetteSprite = null;
        }

        if (vignetteTexture != null)
        {
            Destroy(vignetteTexture);
            vignetteTexture = null;
        }
    }
}
