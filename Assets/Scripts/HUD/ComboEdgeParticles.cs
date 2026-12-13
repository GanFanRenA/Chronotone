using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 连击里程碑的四边飘散粒子：连击达到阈值后，屏幕四边持续飘出小粒子并向内漂移、淡出。
///   - Combo >= comboThreshold1（默认 20）开始显示；
///   - PerfectCombo >= perfectComboThreshold（默认 20）时粒子改为金色，否则普通色；
///   - Combo >= comboThreshold2（50）/ comboThreshold3（100）/ comboThreshold4（200）
///     逐级提高出生速率、粒子尺寸与移动速度（同时缩短生命周期）。
/// 纯显示层：只读 <see cref="BasicJudgement"/> 的 Combo / PerfectCombo，不改判定 / 计分流程。
/// 挂在 CanvasPrefab 的 Canvas 根节点上，运行时自初始化一个全屏容器与粒子对象池。
/// </summary>
[DisallowMultipleComponent]
public sealed class ComboEdgeParticles : MonoBehaviour
{
    private sealed class Particle
    {
        public GameObject GameObject;
        public RectTransform Rect;
        public Image Image;
        public Vector2 Velocity;
        public Vector2 BaseSize;
        public Color BaseColor;
        public float Lifetime;
        public float Age;
        public bool InUse;
    }

    [Header("Thresholds")]
    [SerializeField, Min(0)] private int comboThreshold1 = 20;
    [SerializeField, Min(0)] private int comboThreshold2 = 50;
    [SerializeField, Min(0)] private int comboThreshold3 = 100;
    [SerializeField, Min(0)] private int comboThreshold4 = 200;
    [SerializeField, Min(0)] private int perfectComboThreshold = 20;

    [Header("Spawn Rate (per second)")]
    [SerializeField, Min(0f)] private float lv1SpawnRate = 10f;
    [SerializeField, Min(0f)] private float lv2SpawnRate = 18f;
    [SerializeField, Min(0f)] private float lv3SpawnRate = 28f;
    [SerializeField, Min(0f)] private float lv4SpawnRate = 40f;

    [Header("Particle Size")]
    [SerializeField, Min(0f)] private float particleSize = 7f;
    [SerializeField, Min(1f)] private float lv2SizeScale = 1.2f;
    [SerializeField, Min(1f)] private float lv3SizeScale = 1.4f;
    [SerializeField, Min(1f)] private float lv4SizeScale = 1.6f;

    [Header("Motion")]
    [SerializeField, Min(0.01f)] private float particleLifetime = 1.2f;
    [SerializeField, Min(0f)] private float driftSpeedMin = 25f;
    [SerializeField, Min(0f)] private float driftSpeedMax = 70f;
    [SerializeField, Min(0f)] private float jitterStrength = 25f;
    [Tooltip("粒子从屏幕边缘向内偏移的生成距离（Canvas 单位）。")]
    [SerializeField, Min(0f)] private float spawnInset = 6f;
    [Tooltip("随生命周期缩小的比例：0 不缩小，1 结束时缩到 0。")]
    [SerializeField, Range(0f, 1f)] private float shrinkRatio = 0.4f;

    [Header("Per-Level Speed / Lifetime Scale")]
    [Tooltip("各档位的移动速度倍率（Lv2 / Lv3 / Lv4）。")]
    [SerializeField, Min(0f)] private float speedScaleLv2 = 1.2f;
    [SerializeField, Min(0f)] private float speedScaleLv3 = 1.4f;
    [SerializeField, Min(0f)] private float speedScaleLv4 = 1.6f;
    [Tooltip("各档位的生命周期倍率（Lv2 / Lv3 / Lv4），越小消失越快。")]
    [SerializeField, Min(0.01f)] private float lifetimeScaleLv2 = 0.85f;
    [SerializeField, Min(0.01f)] private float lifetimeScaleLv3 = 0.7f;
    [SerializeField, Min(0.01f)] private float lifetimeScaleLv4 = 0.55f;

    [Header("Colors")]
    [SerializeField] private Color perfectColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private Color normalColor = new Color(1f, 1f, 1f, 0.85f);

    [Header("Pool")]
    [SerializeField, Min(1)] private int poolSize = 64;

    private Player player;
    private BasicJudgement judgement;
    private RectTransform container;
    private Sprite particleSprite;
    private Texture2D particleTexture;
    private readonly List<Particle> pool = new List<Particle>();
    private float spawnAccumulator;
    private bool initialized;

    private void Start()
    {
        player = FindFirstObjectByType<Player>();
        judgement = player != null
            ? player.GetComponent<BasicJudgement>()
            : null;

        if (judgement == null)
        {
            Debug.LogWarning(
                "ComboEdgeParticles 未找到 Player / BasicJudgement，粒子不会显示。",
                this);
            enabled = false;
            return;
        }

        if (!GameSettingsSO.LoadDefault().ShowComboLevelUpEffect)
        {
            enabled = false;
            return;
        }

        EnsureContainer();
        BuildPool();
        initialized = true;
    }

    private void OnDestroy()
    {
        CleanupGeneratedAssets();
    }

    private void Update()
    {
        if (!initialized || judgement == null || player == null)
            return;

        float deltaTime = Time.unscaledDeltaTime;
        UpdateParticles(deltaTime);

        if (!player.IsRunning || player.IsPaused || player.IsRewinding)
            return;

        int level = GetLevel(judgement.Combo);
        if (level <= 0)
            return;

        Color color = judgement.PerfectCombo >= perfectComboThreshold
            ? perfectColor
            : normalColor;
        float spawnRate = GetSpawnRate(level);

        spawnAccumulator += spawnRate * deltaTime;
        int count = Mathf.FloorToInt(spawnAccumulator);
        spawnAccumulator -= count;
        for (int i = 0; i < count; i++)
            SpawnParticle(color, level);
    }

    private int GetLevel(int combo)
    {
        if (combo >= comboThreshold4)
            return 4;
        if (combo >= comboThreshold3)
            return 3;
        if (combo >= comboThreshold2)
            return 2;
        if (combo >= comboThreshold1)
            return 1;
        return 0;
    }

    private float GetSpawnRate(int level)
    {
        return level switch
        {
            2 => lv2SpawnRate,
            3 => lv3SpawnRate,
            4 => lv4SpawnRate,
            _ => lv1SpawnRate
        };
    }

    private float GetSizeScale(int level)
    {
        return level switch
        {
            2 => lv2SizeScale,
            3 => lv3SizeScale,
            4 => lv4SizeScale,
            _ => 1f
        };
    }

    private float GetSpeedScale(int level)
    {
        return level switch
        {
            2 => speedScaleLv2,
            3 => speedScaleLv3,
            4 => speedScaleLv4,
            _ => 1f
        };
    }

    private float GetLifetimeScale(int level)
    {
        return level switch
        {
            2 => lifetimeScaleLv2,
            3 => lifetimeScaleLv3,
            4 => lifetimeScaleLv4,
            _ => 1f
        };
    }

    private void SpawnParticle(Color color, int level)
    {
        Particle particle = GetAvailableParticle();
        if (particle == null)
            return;

        Vector2 size = container.rect.size;
        int edge = Random.Range(0, 4);
        Vector2 position;
        Vector2 inward;

        switch (edge)
        {
            case 0: // 下边缘，向上漂。
                position = new Vector2(
                    Random.Range(-size.x * 0.5f, size.x * 0.5f),
                    -size.y * 0.5f + spawnInset);
                inward = Vector2.up;
                break;
            case 1: // 上边缘，向下漂。
                position = new Vector2(
                    Random.Range(-size.x * 0.5f, size.x * 0.5f),
                    size.y * 0.5f - spawnInset);
                inward = Vector2.down;
                break;
            case 2: // 左边缘，向右漂。
                position = new Vector2(
                    -size.x * 0.5f + spawnInset,
                    Random.Range(-size.y * 0.5f, size.y * 0.5f));
                inward = Vector2.right;
                break;
            default: // 右边缘，向左漂。
                position = new Vector2(
                    size.x * 0.5f - spawnInset,
                    Random.Range(-size.y * 0.5f, size.y * 0.5f));
                inward = Vector2.left;
                break;
        }

        float sizeScale = GetSizeScale(level);
        float speedScale = GetSpeedScale(level);
        float lifetimeScale = GetLifetimeScale(level);

        float speed = Random.Range(driftSpeedMin, driftSpeedMax) * speedScale;
        Vector2 velocity = inward * speed +
            Random.insideUnitCircle * jitterStrength;
        Vector2 baseSize = new Vector2(particleSize, particleSize) * sizeScale;

        particle.Rect.anchoredPosition = position;
        particle.Velocity = velocity;
        particle.BaseSize = baseSize;
        particle.BaseColor = color;
        particle.Lifetime = particleLifetime * lifetimeScale *
            Random.Range(0.7f, 1.3f);
        particle.Age = 0f;
        particle.InUse = true;

        particle.Rect.sizeDelta = baseSize;
        particle.Rect.localScale = Vector3.one;
        particle.Image.color = color;
        particle.Image.enabled = true;
        particle.GameObject.SetActive(true);
    }

    private void UpdateParticles(float deltaTime)
    {
        for (int i = 0; i < pool.Count; i++)
        {
            Particle particle = pool[i];
            if (!particle.InUse)
                continue;

            particle.Age += deltaTime;
            float progress = Mathf.Clamp01(
                particle.Age / Mathf.Max(0.0001f, particle.Lifetime));

            particle.Rect.anchoredPosition +=
                particle.Velocity * deltaTime;

            Color color = particle.BaseColor;
            color.a = particle.BaseColor.a * (1f - progress);
            particle.Image.color = color;

            particle.Rect.localScale =
                Vector3.one * (1f - shrinkRatio * progress);

            if (progress >= 1f)
                ReleaseParticle(particle);
        }
    }

    private Particle GetAvailableParticle()
    {
        Particle oldest = null;
        foreach (Particle particle in pool)
        {
            if (!particle.InUse)
                return particle;
            if (oldest == null || particle.Age > oldest.Age)
                oldest = particle;
        }

        return oldest;
    }

    private void ReleaseParticle(Particle particle)
    {
        if (particle == null || !particle.InUse)
            return;

        particle.InUse = false;
        particle.Age = 0f;
        particle.Image.enabled = false;
        particle.GameObject.SetActive(false);
    }

    private void EnsureContainer()
    {
        Transform existing = transform.Find("ComboParticles");
        if (existing != null)
        {
            container = existing as RectTransform;
            if (container != null)
                return;
        }

        var containerObject = new GameObject(
            "ComboParticles",
            typeof(RectTransform));
        containerObject.layer = gameObject.layer;

        container = containerObject.transform as RectTransform;
        container.SetParent(transform, false);
        container.anchorMin = Vector2.zero;
        container.anchorMax = Vector2.one;
        container.offsetMin = Vector2.zero;
        container.offsetMax = Vector2.zero;

        // 渲染在其它 HUD 之上、暂停面板之下。
        Transform pausePanel = transform.Find("PausePanel");
        if (pausePanel != null)
            container.SetSiblingIndex(pausePanel.GetSiblingIndex());
        else
            container.SetAsLastSibling();
    }

    private void BuildPool()
    {
        particleSprite = CreateParticleSprite();

        for (int i = 0; i < poolSize; i++)
        {
            var particleObject = new GameObject(
                $"ComboParticle_{i:00}",
                typeof(RectTransform));
            particleObject.layer = gameObject.layer;

            var rect = particleObject.transform as RectTransform;
            rect.SetParent(container, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(particleSize, particleSize);

            var image = particleObject.AddComponent<Image>();
            image.sprite = particleSprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.enabled = false;

            particleObject.SetActive(false);

            pool.Add(new Particle
            {
                GameObject = particleObject,
                Rect = rect,
                Image = image,
                BaseSize = new Vector2(particleSize, particleSize),
                Lifetime = particleLifetime
            });
        }
    }

    private Sprite CreateParticleSprite()
    {
        const int size = 32;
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

        particleTexture = texture;

        float center = (size - 1) * 0.5f;
        float radius = Mathf.Max(center, 0.0001f);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - center) / radius;
                float dy = (y - center) / radius;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha; // 柔和边缘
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

    private void CleanupGeneratedAssets()
    {
        if (particleSprite != null)
        {
            Destroy(particleSprite);
            particleSprite = null;
        }

        if (particleTexture != null)
        {
            Destroy(particleTexture);
            particleTexture = null;
        }
    }
}
