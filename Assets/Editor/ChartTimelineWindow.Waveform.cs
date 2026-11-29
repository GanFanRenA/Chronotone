using System;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float MinWaveformLaneHeight = 24f;
    private const float DefaultWaveformLaneHeight = 64f;

    [SerializeField] private bool waveformEnabled = true;
    [SerializeField] private float waveformLaneHeight = DefaultWaveformLaneHeight;

    private AudioClip cachedWaveformClip;
    private float[] cachedWaveformMin;
    private float[] cachedWaveformMax;
    private float cachedWaveformBucketSeconds;
    private bool waveformUnreadable;

    private Texture2D waveformTexture;
    private float cachedWaveformScrollBeat = float.NaN;
    private float cachedWaveformPixelsPerBeat = float.NaN;
    private float cachedWaveformOffsetSeconds = float.NaN;

    // ---- 数据 ----

    private void EnsureWaveform()
    {
        if (targetPlayer == null || targetPlayer.Clip == null)
        {
            ClearWaveform();
            return;
        }

        AudioClip clip = targetPlayer.Clip;
        if (clip == cachedWaveformClip)
            return;

        ClearWaveform();
        cachedWaveformClip = clip;

        // GetData 只对 Decompress On Load 的音频可用。
        if (clip.loadType != AudioClipLoadType.DecompressOnLoad)
        {
            waveformUnreadable = true;
            return;
        }

        int totalSamples = clip.samples * clip.channels;
        if (totalSamples <= 0)
        {
            waveformUnreadable = true;
            return;
        }

        try
        {
            const float bucketSeconds = 0.002f;
            int bucketCount = Mathf.CeilToInt(clip.length / bucketSeconds) + 1;
            var mins = new float[bucketCount];
            var maxs = new float[bucketCount];
            for (int i = 0; i < bucketCount; i++)
            {
                mins[i] = float.PositiveInfinity;
                maxs[i] = float.NegativeInfinity;
            }

            // GetData 带非零 offset 在部分 Unity 版本会报 invalid parameter，
            // 这里一次性读取整段音频（offset 恒为 0）。整段数组是瞬时分配，用完即释放。
            var data = new float[totalSamples];
            if (!clip.GetData(data, 0))
            {
                ClearWaveform();
                waveformUnreadable = true;
                Debug.LogWarning("[Chart] 读取波形失败：GetData 返回 false。");
                return;
            }

            float sampleStepSeconds = 1f / (clip.frequency * clip.channels);
            for (int i = 0; i < totalSamples; i++)
            {
                float time = i * sampleStepSeconds;
                int bucket = Mathf.Clamp((int)(time / bucketSeconds), 0, bucketCount - 1);
                float value = data[i];
                if (value < mins[bucket]) mins[bucket] = value;
                if (value > maxs[bucket]) maxs[bucket] = value;
            }

            for (int i = 0; i < bucketCount; i++)
            {
                if (mins[i] > maxs[i])
                {
                    mins[i] = 0f;
                    maxs[i] = 0f;
                }
            }

            cachedWaveformMin = mins;
            cachedWaveformMax = maxs;
            cachedWaveformBucketSeconds = bucketSeconds;
            waveformUnreadable = false;
        }
        catch (Exception e)
        {
            ClearWaveform();
            waveformUnreadable = true;
            Debug.LogWarning($"[Chart] 读取波形失败：{e.Message}");
        }
    }

    private void ClearWaveform()
    {
        cachedWaveformMin = null;
        cachedWaveformMax = null;
        cachedWaveformBucketSeconds = 0f;
        waveformUnreadable = false;
        InvalidateWaveformTexture();
    }

    /// <summary>BPM 或偏移变化会改变 beat→秒 映射，调用后下次绘制会重新生成波形纹理。</summary>
    public void InvalidateWaveformTexture()
    {
        cachedWaveformScrollBeat = float.NaN;
        cachedWaveformPixelsPerBeat = float.NaN;
        cachedWaveformOffsetSeconds = float.NaN;
    }

    /// <summary>波形要与实际音频对齐，采样时按总偏移（设备 + 铺面）换算音频时间。</summary>
    private float WaveformOffsetSeconds =>
        targetPlayer != null ? targetPlayer.TotalOffsetSeconds : 0f;

    // ---- 绘制 ----

    private void DrawWaveformLane(Rect rect)
    {
        if (rect.height <= 0f)
            return;

        EditorGUI.DrawRect(rect, new Color(0.13f, 0.13f, 0.16f));

        if (targetPlayer == null || targetPlayer.Clip == null)
        {
            DrawWaveformMessage(rect, "波形：未配置 AudioClip");
            return;
        }

        EnsureWaveform();

        if (waveformUnreadable)
        {
            DrawWaveformMessage(rect, "波形不可读：请把该 AudioClip 的 Load Type 设为 Decompress On Load");
            return;
        }

        if (cachedWaveformMin == null || cachedWaveformMax == null)
            return;

        DrawWaveformTexture(rect);

        float centerY = rect.y + rect.height * 0.5f;
        EditorGUI.DrawRect(new Rect(rect.x, centerY, rect.width, 1f), new Color(0.35f, 0.35f, 0.4f));
    }

    private void DrawWaveformMessage(Rect rect, string message)
    {
        GUI.Label(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 16f, 16f), message, EditorStyles.miniLabel);
    }

    private void DrawWaveformTexture(Rect rect)
    {
        int width = Mathf.Max(1, (int)rect.width);
        int height = Mathf.Max(1, (int)rect.height);

        if (waveformTexture == null ||
            waveformTexture.width != width ||
            waveformTexture.height != height ||
            cachedWaveformScrollBeat != scrollBeat ||
            cachedWaveformPixelsPerBeat != pixelsPerBeat ||
            cachedWaveformOffsetSeconds != WaveformOffsetSeconds)
        {
            RegenerateWaveformTexture(width, height);
        }

        GUI.DrawTexture(rect, waveformTexture);
    }

    private void RegenerateWaveformTexture(int width, int height)
    {
        if (waveformTexture != null &&
            (waveformTexture.width != width || waveformTexture.height != height))
        {
            DestroyImmediate(waveformTexture);
            waveformTexture = null;
        }

        if (waveformTexture == null)
        {
            waveformTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "ChartTimeline.Waveform",
                filterMode = FilterMode.Bilinear
            };
        }

        var pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(0, 0, 0, 0);

        BpmTimeline bpm = targetPlayer != null ? targetPlayer.BpmTimeline : null;
        if (bpm != null && cachedWaveformMin != null && cachedWaveformMax != null)
        {
            Color32 waveColor = new Color(0.45f, 0.82f, 0.62f, 0.9f);
            float invPpb = 1f / Mathf.Max(0.001f, pixelsPerBeat);
            float halfHeight = (height - 2f) * 0.5f;
            float centerY = (height - 1f) * 0.5f;
            float bucketSeconds = cachedWaveformBucketSeconds;
            int bucketCount = cachedWaveformMin.Length;

            for (int px = 0; px < width; px++)
            {
                float beat = scrollBeat + px * invPpb;
                if (beat < 0f)
                    continue;

                float time = bpm.BeatToSeconds(beat) + WaveformOffsetSeconds;
                int bucket = (int)(time / bucketSeconds);
                if (bucket < 0 || bucket >= bucketCount)
                    continue;

                float min = cachedWaveformMin[bucket];
                float max = cachedWaveformMax[bucket];
                int yMin = Mathf.Clamp((int)(centerY - max * halfHeight), 0, height - 1);
                int yMax = Mathf.Clamp((int)(centerY - min * halfHeight), 0, height - 1);
                int top = Mathf.Min(yMin, yMax);
                int bottom = Mathf.Max(yMin, yMax);

                for (int y = top; y <= bottom; y++)
                    pixels[y * width + px] = waveColor;
            }
        }

        waveformTexture.SetPixels32(pixels);
        waveformTexture.Apply();

        cachedWaveformScrollBeat = scrollBeat;
        cachedWaveformPixelsPerBeat = pixelsPerBeat;
        cachedWaveformOffsetSeconds = WaveformOffsetSeconds;
    }

    // ---- 输入：仅滚轮/缩放 ----

    private void HandleWaveformInput(Rect rect)
    {
        HandleTimelineWheel(Event.current, rect);
    }
}
