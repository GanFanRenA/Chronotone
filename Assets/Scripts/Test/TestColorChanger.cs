using UnityEngine;

public class TestColorChanger : MonoBehaviour
{
    private SpriteRenderer sr;

    [Header("播放参数")]
    [Tooltip("每个色相停留时间（秒），0 = 每帧切一个（60fps 下约 6 秒跑完一圈）")]
    public float interval = 0f;

    [Tooltip("每帧步进多少度。1 = 依次 0,1,2…；6 = 每6°一色（60色）；30 = 12色调色环")]
    [Range(1, 360)] public int step = 1;

    [Range(0f, 1f)] public float saturation = 1f;
    [Range(0f, 1f)] public float value = 1f;

    [Tooltip("起始色相角（度）。0=红 120=绿 240=蓝")]
    [Range(0, 359)] public int startHue = 0;

    public bool loop = true;

    private int hue;
    private float timer;

    void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        hue = startHue;
        ApplyHue(hue);
    }

    void Update()
    {
        if (interval > 0f)
        {
            timer += Time.deltaTime;
            if (timer < interval) return;
            timer = 0f;
        }

        hue += step;
        if (hue >= 360)
        {
            if (loop) hue -= 360;
            else { enabled = false; return; }
        }
        ApplyHue(hue);
    }

    private void ApplyHue(int h)
    {
        Color c = Color.HSVToRGB(h / 360f, saturation, value);
        c.a = 1f;
        sr.color = c;
    }
}