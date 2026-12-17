using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Home 主菜单的退出按钮控制器（挂在 Canvas 上）。
///
/// 监听退出按钮的点击：先把当前设置写入 PlayerPrefs（<see cref="GameSettingsStore.Save"/>），
/// 再退出应用。导出后的构建走 <see cref="Application.Quit"/>；编辑器 Play Mode 下默认停止播放，
/// 便于在编辑器里直接验证。
///
/// 退出按钮引用优先使用 Inspector 里指定的 <see cref="quitButton"/>；留空时在本组件所在物体及
/// 子物体中按 <see cref="quitButtonName"/>（默认 Exit）兜底查找。
/// </summary>
[DisallowMultipleComponent]
public sealed class HomeQuitController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("触发退出的按钮。留空时在本组件所在物体及子物体中按 quitButtonName 查找。")]
    [SerializeField] private Button quitButton;

    [Tooltip("quitButton 为空时用于兜底查找的按钮物体名。")]
    [SerializeField] private string quitButtonName = "Exit";

#if UNITY_EDITOR
    [Header("Editor")]
    [Tooltip("在 Unity Editor 的 Play Mode 里点击退出按钮时停止播放；构建中始终调用 Application.Quit()。")]
    [SerializeField] private bool stopPlayModeInEditor = true;
#endif

    private bool quitting;

    private void Awake()
    {
        ResolveQuitButton();
        if (quitButton == null)
        {
            Debug.LogWarning(
                "HomeQuitController: 未找到退出按钮，请给 quitButton 赋值，或在 Canvas 下放置名为 Exit 的按钮。",
                this);
            return;
        }

        quitButton.onClick.AddListener(Quit);
    }

    private void OnDestroy()
    {
        // 只移除本组件在运行时添加的监听，不碰按钮上其它持久化 OnClick。
        if (quitButton != null)
            quitButton.onClick.RemoveListener(Quit);
    }

    /// <summary>保存设置并退出应用；重复调用会被忽略。</summary>
    public void Quit()
    {
        if (quitting)
            return;

        quitting = true;

        // 设置面板的每次改动都已即时保存；退出前再全量写一次，确保最后的状态一定落盘。
        GameSettingsStore.Save(GameSettingsSO.LoadDefault());

#if UNITY_EDITOR
        if (stopPlayModeInEditor)
        {
            UnityEditor.EditorApplication.isPlaying = false;
            return;
        }
#endif

        Application.Quit();
    }

    private void ResolveQuitButton()
    {
        if (quitButton != null || string.IsNullOrEmpty(quitButtonName))
            return;

        Transform found = FindDescendant(transform, quitButtonName);
        if (found != null)
            quitButton = found.GetComponent<Button>();
    }

    private static Transform FindDescendant(Transform root, string name)
    {
        if (root == null)
            return null;

        if (root.name == name)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDescendant(root.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }
}
