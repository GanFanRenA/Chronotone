using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 当 Home 主菜单的 Line 指向的按钮发生变化时，自动播放 ClockTick 音效。
/// 重复触发会先停掉上一个音效再播新的（覆盖，而不是叠加）。
/// 放在 Line 物体上，并引用同一个物体上的 HomeLineController / AudioSource。
/// </summary>
[DisallowMultipleComponent]
public sealed class ClockTickOnHover : MonoBehaviour
{
    [Header("References")]
    [Tooltip("控制 Line 的 HomeLineController。留空时自动取同一物体上的组件。")]
    [SerializeField] private HomeLineController lineController;

    [Tooltip("播放音效的 AudioSource。留空时自动取同一物体上的组件。")]
    [SerializeField] private AudioSource source;

    [Header("Audio")]
    [Tooltip("悬停按钮变化时播放的音效。")]
    [SerializeField] private AudioClip tickClip;

    private void OnEnable()
    {
        HomeLineController controller = ResolveController();
        if (controller != null)
            controller.HoveredButtonChanged += HandleButtonChanged;
    }

    private void OnDisable()
    {
        HomeLineController controller = ResolveController();
        if (controller != null)
            controller.HoveredButtonChanged -= HandleButtonChanged;
    }

    private HomeLineController ResolveController()
    {
        if (lineController == null)
            lineController = GetComponent<HomeLineController>();
        return lineController;
    }

    private AudioSource ResolveSource()
    {
        if (source == null)
            source = GetComponent<AudioSource>();
        return source;
    }

    private void HandleButtonChanged(Button button)
    {
        if (!Application.isPlaying)
            return;

        if (tickClip == null)
            return;

        AudioSource audio = ResolveSource();
        if (audio == null)
            return;

        // 归入 SFX 分组，让悬停音效跟随「SFX 音量」；mixer 未配置时静默跳过。
        if (audio.outputAudioMixerGroup == null && GameAudio.SfxGroup != null)
            audio.outputAudioMixerGroup = GameAudio.SfxGroup;

        // 覆盖语义：先停掉上一个音效，再播新的，避免多次悬停叠加。
        audio.Stop();
        audio.PlayOneShot(tickClip);
    }
}
