using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 全局音频（AudioMixer）访问点。
///
/// 约定：工程里存在一个 AudioMixer 资产，放在 <c>Assets/Resources/MainMixer.mixer</c>，
/// 其中包含 Master / Music / SFX 三组，并暴露 MasterVolume / MusicVolume / SfxVolume 三个
/// 音量参数（单位 dB）。运行时通过 <see cref="TryLoadFromResources"/> 从 Resources 加载并缓存，
/// 之后 <see cref="MusicGroup"/> / <see cref="SfxGroup"/> 可直接用于把 AudioSource 路由到对应分组；
/// <see cref="ApplyVolumes"/> 负责把 0~1 的线性音量换算成 dB 写回 mixer 参数。
///
/// 所有方法都对「mixer 未配置」容错：找不到 mixer 时静默降级为无音量控制，不影响原有播放。
/// </summary>
public static class GameAudio
{
    /// <summary>Resources 加载路径（相对 Assets/Resources，不含扩展名）。</summary>
    public const string ResourcesPath = "MainMixer";

    public const string MasterParam = "MasterVolume";
    public const string MusicParam = "MusicVolume";
    public const string SfxParam = "SfxVolume";

    public const string MasterGroupName = "Master";
    public const string MusicGroupName = "Music";
    public const string SfxGroupName = "SFX";

    private static AudioMixer mixer;
    private static AudioMixerGroup musicGroup;
    private static AudioMixerGroup sfxGroup;

    public static AudioMixer Mixer => mixer;
    public static AudioMixerGroup MusicGroup => musicGroup;
    public static AudioMixerGroup SfxGroup => sfxGroup;

    /// <summary>是否已经持有 mixer（无论是否来自 Resources）。</summary>
    public static bool IsReady => mixer != null;

    /// <summary>手动指定 mixer（例如场景里拖拽引用）。指定后立即缓存分组。</summary>
    public static void SetMixer(AudioMixer value)
    {
        mixer = value;
        CacheGroups();
    }

    /// <summary>
    /// 尝试从 Resources 加载 mixer（路径 <see cref="ResourcesPath"/>）。
    /// 已持有 mixer 时直接返回 true，不会重复加载。
    /// </summary>
    public static bool TryLoadFromResources()
    {
        if (mixer != null)
            return true;

        AudioMixer loaded = Resources.Load<AudioMixer>(ResourcesPath);
        if (loaded == null)
            return false;

        SetMixer(loaded);
        return true;
    }

    /// <summary>把 0~1 线性音量写入 mixer 的 Master / Music / SFX 三个参数。</summary>
    public static void ApplyVolumes(float master, float music, float sfx)
    {
        if (mixer == null)
            return;

        mixer.SetFloat(MasterParam, LinearToDb(master));
        mixer.SetFloat(MusicParam, LinearToDb(music));
        mixer.SetFloat(SfxParam, LinearToDb(sfx));
    }

    /// <summary>线性音量（0~1）→ dB。0 映射到 -80dB（混音器静音），1 映射到 0dB。</summary>
    public static float LinearToDb(float linear)
    {
        linear = Mathf.Clamp01(linear);
        if (linear <= 0.0001f)
            return -80f;

        return 20f * Mathf.Log10(linear);
    }

    private static void CacheGroups()
    {
        musicGroup = null;
        sfxGroup = null;

        if (mixer == null)
            return;

        AudioMixerGroup[] music = mixer.FindMatchingGroups(MusicGroupName);
        AudioMixerGroup[] sfx = mixer.FindMatchingGroups(SfxGroupName);

        if (music != null && music.Length > 0)
            musicGroup = music[0];
        if (sfx != null && sfx.Length > 0)
            sfxGroup = sfx[0];
    }
}
