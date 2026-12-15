using UnityEngine;

/// <summary>
/// 平铺背景：让 SpriteRenderer 的贴图自动平铺、无限循环延伸，
/// 并让纹理 Offset 跟随某个参照物体（相机 / 玩家）移动，X / Y 可分别设置比例。
///
/// 使用前提：
/// 1. 挂在一个 SpriteRenderer 上，其 Sprite 使用「独立贴图」（未打包进 Atlas）。
/// 2. 材质必须用 Chronotone/ScrollingBackground（Assets/Material/ScrollingBackground.mat）：
///    URP 2D 的默认 Sprite 材质不读取平铺/偏移，必须用这个自定义 shader 才能滚动。
/// 3. 建议把贴图的 Wrap Mode 设为 Repeat（运行时会兜底设为 Repeat，仅 Play 模式、不污染资源）。
/// 4. 一个 Sprite 的贴图 = 一个 tile；脚本按 Sprite 的自然尺寸自动计算平铺数量，
///    因此把 SpriteRenderer 放大，贴图就会自动重复延伸（无限循环）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class BackgroundScroller : MonoBehaviour
{
    private static readonly int TilingId = Shader.PropertyToID("_Tiling");
    private static readonly int OffsetId = Shader.PropertyToID("_Offset");

    [Header("References")]
    [Tooltip("Offset 跟随的参照物体（通常为相机或玩家）。留空时自动使用主相机。")]
    [SerializeField] private Transform target;

    [Header("Offset 移动")]
    [Tooltip("背景 Offset 随 target 移动的比例，X / Y 可分别设置。" +
             "0 = 静止（贴死在屏幕），1 = 与 target 1:1（背景钉在世界里），负值反向，0.5 = 半速视差。")]
    [SerializeField] private Vector2 parallax = Vector2.one;

    [Tooltip("基础纹理偏移（单位：tile，0~1 为一个 tile），叠加在跟随偏移之上，用于初始对位。")]
    [SerializeField] private Vector2 baseOffset = Vector2.zero;

    [Header("平铺")]
    [Tooltip("一个 tile 的世界尺寸。为 (0,0) 时使用 Sprite 的自然尺寸（sprite.bounds.size），即按贴图原始分辨率平铺。")]
    [SerializeField] private Vector2 tileWorldSize = Vector2.zero;

    private SpriteRenderer spriteRenderer;
    private MaterialPropertyBlock propertyBlock;
    private bool warnedNoTarget;

    /// <summary>当前计算的平铺数量（x = 水平 tile 数，y = 垂直 tile 数）。</summary>
    public Vector2 CurrentTiling { get; private set; }

    /// <summary>当前应用的纹理偏移（UV 单位，已归一化到 0~1）。</summary>
    public Vector2 CurrentOffset { get; private set; }

    /// <summary>跟随比例，X / Y 可分别设置。</summary>
    public Vector2 Parallax
    {
        get => parallax;
        set => parallax = value;
    }

    /// <summary>基础纹理偏移（tile 单位）。</summary>
    public Vector2 BaseOffset
    {
        get => baseOffset;
        set => baseOffset = value;
    }

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        ResolveTarget();
    }

    private void OnEnable()
    {
        if (spriteRenderer != null)
            Apply();
    }

    private void LateUpdate()
    {
        Apply();
    }

    /// <summary>立刻按当前 target 位置与参数重算平铺与 Offset，并应用到渲染器。</summary>
    public void Apply()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        if (spriteRenderer == null || spriteRenderer.sprite == null)
            return;

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();

        EnsureRepeatWrap();
        WarnMissingTargetOnce();

        Vector2 tileSize = ResolveTileSize();
        Vector2 tiling = ComputeTiling(tileSize);
        Vector2 offset = ComputeOffset(tileSize);

        CurrentTiling = tiling;
        CurrentOffset = offset;

        propertyBlock.Clear();
        // 自定义 shader Chronotone/ScrollingBackground 读取 _Tiling（scale）与 _Offset。
        // URP 2D 默认 Sprite 材质不认 _MainTex_ST，必须用该 shader + 这两个属性。
        propertyBlock.SetVector(TilingId, new Vector4(tiling.x, tiling.y, 0f, 0f));
        propertyBlock.SetVector(OffsetId, new Vector4(offset.x, offset.y, 0f, 0f));
        spriteRenderer.SetPropertyBlock(propertyBlock);
    }

    private Vector2 ResolveTileSize()
    {
        Vector2 size = tileWorldSize;
        Vector2 natural = spriteRenderer.sprite.bounds.size;

        if (natural.x <= 0f || natural.y <= 0f)
            natural = Vector2.one;

        return new Vector2(
            size.x > 0f ? size.x : natural.x,
            size.y > 0f ? size.y : natural.y);
    }

    private Vector2 ComputeTiling(Vector2 tileSize)
    {
        Vector3 drawn = spriteRenderer.bounds.size;
        return new Vector2(
            tileSize.x > 0f ? drawn.x / tileSize.x : 1f,
            tileSize.y > 0f ? drawn.y / tileSize.y : 1f);
    }

    private Vector2 ComputeOffset(Vector2 tileSize)
    {
        Vector2 offset = baseOffset;

        if (target != null)
        {
            Vector3 position = target.position;
            if (tileSize.x > 0f)
                offset.x += position.x * parallax.x / tileSize.x;
            if (tileSize.y > 0f)
                offset.y += position.y * parallax.y / tileSize.y;
        }

        // 贴图 Wrap=Repeat 下，把 offset 归一化到 [0,1) 可避免浮点精度丢失，滚动依旧无限循环。
        return new Vector2(Mathf.Repeat(offset.x, 1f), Mathf.Repeat(offset.y, 1f));
    }

    private void ResolveTarget()
    {
        if (target != null)
            return;

        Camera camera = Camera.main;
        if (camera != null)
            target = camera.transform;
    }

    private void WarnMissingTargetOnce()
    {
        if (target != null || warnedNoTarget)
            return;

        Debug.LogWarning(
            "BackgroundScroller 缺少跟随目标，Offset 将保持基础偏移。",
            this);
        warnedNoTarget = true;
    }

    private void EnsureRepeatWrap()
    {
        if (!Application.isPlaying)
            return;

        Texture2D texture = spriteRenderer.sprite != null
            ? spriteRenderer.sprite.texture
            : null;
        if (texture != null && texture.wrapMode != TextureWrapMode.Repeat)
            texture.wrapMode = TextureWrapMode.Repeat;
    }

    private void Reset()
    {
        if (target != null)
            return;

        Camera camera = Camera.main;
        if (camera != null)
            target = camera.transform;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying || !isActiveAndEnabled)
            return;

        // 编辑模式只应用一次（供预览），不修改贴图 Wrap Mode。
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        if (spriteRenderer != null && spriteRenderer.sprite != null)
            Apply();
    }
#endif
}
