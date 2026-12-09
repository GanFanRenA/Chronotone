using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// 游玩暂停入口：Canvas 左上角的暂停键 + 全屏 PausePanel。
/// 点击暂停键或按 Esc 打开/关闭面板；暂停时冻结歌曲时钟与音频、丢弃待结算的判定输入，
/// 并把 Time.timeScale 停到 0，让物理、动画、Cinemachine 一并停住。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayPauseMenu : MonoBehaviour
{
    [Header("References")]
    [Tooltip("留空时在场景里自动查找 Player。")]
    [SerializeField] private Player player;
    [Tooltip("左上角暂停键；留空时按名字在 Canvas 下自动查找。")]
    [SerializeField] private Button pauseButton;
    [Tooltip("全屏暂停面板；留空时按名字在 Canvas 下自动查找。")]
    [SerializeField] private GameObject pausePanel;
    [Tooltip("面板里的继续按钮；留空时按名字自动查找。")]
    [SerializeField] private Button resumeButton;

    private BasicJudgement judgement;
    private bool paused;
    private bool ready;

    private void Awake()
    {
        ResolveReferences();
        EnsureEventSystem();

        if (pausePanel != null)
            pausePanel.SetActive(false);
        if (pauseButton != null)
            pauseButton.onClick.AddListener(TogglePause);
        if (resumeButton != null)
            resumeButton.onClick.AddListener(Resume);
    }

    private void Start()
    {
        if (player == null)
            player = FindFirstObjectByType<Player>();

        if (player != null)
            judgement = player.GetComponent<BasicJudgement>();

        if (player == null || pauseButton == null || pausePanel == null)
        {
            Debug.LogError(
                "GameplayPauseMenu 需要 Player、PauseButton 与 PausePanel，" +
                "暂停功能不可用。",
                this);
            return;
        }

        ready = true;
    }

    private void Update()
    {
        if (!ready)
            return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame)
            return;

        if (paused)
            Resume();
        else
            Pause();
    }

    /// <summary>暂停键点击：已暂停时收面板，否则打开面板。</summary>
    public void TogglePause()
    {
        if (!ready)
            return;

        if (paused)
            Resume();
        else
            Pause();
    }

    private void Pause()
    {
        if (paused || player == null || !player.PausePlayback())
            return;

        paused = true;
        if (judgement != null)
            judgement.ClearPendingInput();

        Time.timeScale = 0f;
        if (pausePanel != null)
            pausePanel.SetActive(true);
        ClearSelection();
    }

    private void Resume()
    {
        if (!paused)
            return;

        // 先记下冻结的歌曲时间：长按在暂停期间松开时，要用它补一条松开。
        double pauseSongTime = player != null ? player.SongTime : 0d;

        paused = false;
        if (pausePanel != null)
            pausePanel.SetActive(false);
        Time.timeScale = 1f;

        if (player != null)
            player.ResumePlayback();
        if (judgement != null)
            judgement.ResumeInput(pauseSongTime);
        ClearSelection();
    }

    private void OnDisable()
    {
        // 场景卸载或组件被禁用时不要把工程留在 timeScale = 0。
        // 保留 paused 状态：若只是被临时禁用，重新启用后仍可用 Resume 收面板。
        if (paused)
            Time.timeScale = 1f;
    }

    private void ResolveReferences()
    {
        if (pauseButton == null)
        {
            Transform found = FindDescendant(transform, "PauseButton");
            if (found != null)
                pauseButton = found.GetComponent<Button>();
        }

        if (pausePanel == null)
        {
            Transform found = FindDescendant(transform, "PausePanel");
            if (found != null)
                pausePanel = found.gameObject;
        }

        if (resumeButton == null && pausePanel != null)
        {
            Transform found = FindDescendant(pausePanel.transform, "Resume");
            if (found != null)
                resumeButton = found.GetComponent<Button>();
        }
    }

    /// <summary>
    /// 场景里没有 EventSystem 时补一个（旧场景只挂了 GraphicRaycaster，按钮点不到）。
    /// 运行时添加的 InputSystemUIInputModule 会在 OnEnable 自动分配默认 UI 输入。
    /// </summary>
    private void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null)
            return;

        var eventSystemObject = new GameObject(
            "EventSystem",
            typeof(EventSystem),
            typeof(InputSystemUIInputModule));
        eventSystemObject.transform.SetParent(transform, false);
    }

    private static void ClearSelection()
    {
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    private static Transform FindDescendant(Transform root, string objectName)
    {
        if (root == null)
            return null;

        if (root.name == objectName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDescendant(root.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
