using UnityEngine;

/// <summary>
/// 会话级音频引擎预热。
/// Unity 的混音器 / DSP 图在会话内第一次真正播放音频时才初始化，
/// 导致首个 <see cref="AudioSource.PlayScheduled"/> 比计划的 DSP 时刻晚出声；
/// 而谱面侧（SongClock / 玩家 / 节点 / 判定）都按 AudioSettings.dspTime 准点开跑，
/// 结果第一条命音乐整体落后于谱面，死亡重生后引擎已热、重新调度即对齐。
///
/// 预热做法：在首个谱面场景 Awake 时用一段极短静音片段让引擎先跑起来，
/// 会话内只做一次（静态标记 + 关闭 Domain Reload 时在 SubsystemRegistration 复位）。
/// 静音片段与宿主 AudioSource 都会在播完后自动清理，不留常驻物体。
/// </summary>
public static class AudioEngineWarmer
{
    private const float WarmupSeconds = 0.1f;
    private const int WarmupSampleRate = 44100;

    private static bool warmed;

    /// <summary>播放一段极短静音让音频引擎 / 混音器先启动。会话内只生效一次。</summary>
    public static void WarmUpOnce()
    {
        if (warmed)
            return;

        warmed = true;
        try
        {
            int sampleCount = Mathf.Max(
                1,
                Mathf.RoundToInt(WarmupSeconds * WarmupSampleRate));
            // 无数据参数的 AudioClip.Create 会把采样填成 0（纯静音），
            // 正常音量下也听不到任何声音，只是让声音走一遍混音器把引擎焐热。
            AudioClip clip = AudioClip.Create(
                "AudioEngineWarmup",
                sampleCount,
                1,
                WarmupSampleRate,
                false);

            var host = new GameObject("~AudioEngineWarmer")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = clip;
            source.Play();

            // 播完即销毁宿主，不留常驻物体；引擎一旦焐热，整个会话内保持热状态。
            Object.Destroy(host, clip.length);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[音频预热] 预热失败：{e.Message}");
        }
    }

    /// <summary>
    /// 关闭 Domain Reload 时静态字段会跨 Play 会话残留；
    /// 每次进入 Play 前复位，确保新会话仍会预热一次（音频引擎每次会话都会重新冷启动）。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetForNewSession()
    {
        warmed = false;
    }
}
