using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 结算界面：最后一个可判定节点的判定时间过后 settlementDelaySeconds（默认 0.3s）自动结算，
/// 不要求该节点判定成功（Miss 也照常结束）。冻结游戏并显示得分详情，此时玩家无法再判定、也无法按 Esc 暂停。
/// 挂到 Canvas 上；UI 元素按名字自动查找（也可用序列化引用覆盖）。
///
/// 面板结构约定（放在名为 ResultPanel 的根节点下）：
///   TotalScore / Precision / Integrity / Resonance / Death /
///   Perfect / Great / Bad / Miss / MaxCombo / MaxPerfectCombo —— TextMeshProUGUI，
///   BackToMenu —— Button（回到主菜单）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayResultPanel : MonoBehaviour
{
    [Header("References（留空则按名字自动查找）")]
    [SerializeField] private Player player;
    [SerializeField] private BasicJudgement judgement;
    [SerializeField] private GameObject resultRoot;
    [SerializeField] private TextMeshProUGUI totalScoreText;
    [SerializeField] private TextMeshProUGUI precisionText;
    [SerializeField] private TextMeshProUGUI integrityText;
    [SerializeField] private TextMeshProUGUI resonanceText;
    [SerializeField] private TextMeshProUGUI deathCountText;
    [SerializeField] private TextMeshProUGUI perfectCountText;
    [SerializeField] private TextMeshProUGUI greatCountText;
    [SerializeField] private TextMeshProUGUI badCountText;
    [SerializeField] private TextMeshProUGUI missCountText;
    [SerializeField] private TextMeshProUGUI maxComboText;
    [SerializeField] private TextMeshProUGUI maxPerfectComboText;
    [SerializeField] private TextMeshProUGUI detailsText;
    [SerializeField] private Button backToMenuButton;

    [Header("Main Menu")]
    [Tooltip("回到主菜单的目标场景名（Build Settings 中的场景名）。")]
    [SerializeField] private string mainMenuSceneName = "Home";

    [Header("Timing")]
    [Tooltip("最后一个可判定节点的判定时间过后多久自动结算（秒）；不要求该节点判定成功。")]
    [SerializeField, Min(0f)] private float settlementDelaySeconds = 0.3f;

    private readonly Dictionary<int, JudgementGrade> finalGrades =
        new Dictionary<int, JudgementGrade>();
    private double lastNodeSongTime = double.NegativeInfinity;
    private bool subscribed;
    private bool showing;

    private void Start()
    {
        if (player == null)
            player = FindFirstObjectByType<Player>();
        if (judgement == null && player != null)
            judgement = player.GetComponent<BasicJudgement>();

        ResolveReferences();

        if (judgement == null)
        {
            Debug.LogError(
                "GameplayResultPanel 未找到 BasicJudgement，结算界面不会显示。",
                this);
            return;
        }

        if (backToMenuButton == null)
        {
            Debug.LogWarning(
                "GameplayResultPanel: 未找到 BackToMenu 按钮，结算后将无法返回主菜单。",
                this);
        }

        HidePanel();
        WireBackButton();
        lastNodeSongTime = ComputeLastJudgeableSongTime();
        Subscribe();
    }

    private void OnDestroy()
    {
        Unsubscribe();

        // 场景卸载时不要把工程留在 timeScale = 0。
        if (showing)
            Time.timeScale = 1f;
    }

    private void Subscribe()
    {
        if (subscribed || judgement == null)
            return;

        judgement.JudgementResolved += HandleJudgement;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || judgement == null)
            return;

        judgement.JudgementResolved -= HandleJudgement;
        subscribed = false;
    }

    /// <summary>按节点累计最终判定；回溯重判会覆盖旧成绩（与 GameplayConsole 的计数一致）。</summary>
    private void HandleJudgement(JudgementResult result)
    {
        // 脱轨产生的重复结算（NoteConsumed 为 false）不计入。
        if (!result.NoteConsumed || result.NoteIndex < 0)
            return;

        finalGrades[result.NoteIndex] = result.Grade;

        // 消费掉最后一个可判定节点后立刻锁判定，避免等待自动结算期间空按致死。
        if (judgement != null && judgement.NextPendingNodeIndex == -1)
            judgement.Pause();
    }

    private void Update()
    {
        if (showing || resultRoot == null)
            return;
        if (player == null || judgement == null)
            return;
        if (!player.IsRunning || player.IsPaused || player.IsRewinding)
            return;
        if (double.IsNegativeInfinity(lastNodeSongTime))
            return;
        if (player.SongTime < lastNodeSongTime + settlementDelaySeconds)
            return;

        showing = true;

        GameplayScoreResult result = ComputeResult();
        PauseGame();
        Fill(result);
        ShowPanel();
    }

    private GameplayScoreResult ComputeResult()
    {
        int perfect = 0;
        int great = 0;
        int bad = 0;
        int miss = 0;

        foreach (KeyValuePair<int, JudgementGrade> pair in finalGrades)
        {
            switch (pair.Value)
            {
                case JudgementGrade.Perfect:
                    perfect++;
                    break;
                case JudgementGrade.Great:
                    great++;
                    break;
                case JudgementGrade.Bad:
                    bad++;
                    break;
                case JudgementGrade.Miss:
                    miss++;
                    break;
            }
        }

        int totalNoteCount = CountJudgeableNotes();
        int deathCount = player != null ? player.ReviveCount : 0;
        int maxCombo = judgement != null ? judgement.MaxCombo : 0;
        int maxPerfectCombo = judgement != null
            ? judgement.MaxPerfectCombo
            : 0;

        return GameplayScoreCalculator.Compute(
            totalNoteCount,
            perfect,
            great,
            bad,
            miss,
            deathCount,
            maxCombo,
            maxPerfectCombo);
    }

    /// <summary>总物量：手动触发（可判定、非 Auto）节点数量。</summary>
    private int CountJudgeableNotes()
    {
        IReadOnlyList<NodeData> nodes = player != null
            ? player.Nodes
            : null;

        if (nodes == null && player != null && player.chartPlayer != null)
            nodes = player.chartPlayer.Nodes;

        if (nodes == null)
            return 0;

        int count = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] != null && nodes[i].IsManuallyTriggered)
                count++;
        }

        return count;
    }

    /// <summary>最后一个可判定节点的歌曲时间（秒）；没有可判定节点时为 -∞。</summary>
    private double ComputeLastJudgeableSongTime()
    {
        ChartPlayer chart = player != null ? player.chartPlayer : null;
        IReadOnlyList<NodeData> nodes = chart != null
            ? chart.Nodes
            : (player != null ? player.Nodes : null);
        BpmTimeline timeline = chart != null ? chart.BpmTimeline : null;

        if (nodes == null || timeline == null)
            return double.NegativeInfinity;

        double last = double.NegativeInfinity;
        for (int i = 0; i < nodes.Count; i++)
        {
            NodeData node = nodes[i];
            if (node == null || !node.IsManuallyTriggered)
                continue;

            double songTime = timeline.BeatToSeconds(node.beat);
            if (songTime > last)
                last = songTime;
        }

        return last;
    }

    private void PauseGame()
    {
        // 先冻结歌曲时钟与音频，再停 timeScale、锁判定输入。
        if (player != null)
            player.PausePlayback();

        if (judgement != null)
            judgement.Pause();

        Time.timeScale = 0f;
    }

    private void Fill(GameplayScoreResult result)
    {
        if (totalScoreText != null)
            totalScoreText.text = result.TotalScore.ToString();

        if (detailsText != null)
        {
            detailsText.text = BuildDetails(result);
            return;
        }

        SetText(precisionText, result.PrecisionScore);
        SetText(integrityText, result.IntegrityScore);
        SetText(resonanceText, result.ResonanceScore);
        SetText(deathCountText, result.DeathCount);
        SetText(perfectCountText, result.PerfectCount);
        SetText(greatCountText, result.GreatCount);
        SetText(badCountText, result.BadCount);
        SetText(missCountText, result.MissCount);
        SetText(maxComboText, result.MaxCombo);
        SetText(maxPerfectComboText, result.MaxPerfectCombo);
    }

    /// <summary>把三分项、各评价数量、最高连击与死亡次数拼成一块多行详情。</summary>
    private static string BuildDetails(GameplayScoreResult result)
    {
        return
            $"Precision   {result.PrecisionScore}\n"
            + $"Integrity   {result.IntegrityScore}\n"
            + $"Resonance   {result.ResonanceScore}\n"
            + "\n"
            + $"Perfect     {result.PerfectCount}\n"
            + $"Great       {result.GreatCount}\n"
            + $"Bad         {result.BadCount}\n"
            + $"Miss        {result.MissCount}\n"
            + "\n"
            + $"Max Combo   {result.MaxCombo}\n"
            + $"Max Perfect {result.MaxPerfectCombo}\n"
            + $"Deaths      {result.DeathCount}";
    }

    private static void SetText(TextMeshProUGUI text, int value)
    {
        if (text != null)
            text.text = value.ToString();
    }

    private void ShowPanel()
    {
        if (resultRoot != null)
            resultRoot.SetActive(true);
    }

    private void HidePanel()
    {
        if (resultRoot != null)
            resultRoot.SetActive(false);
    }

    private void WireBackButton()
    {
        if (backToMenuButton != null)
            backToMenuButton.onClick.AddListener(ReturnToMainMenu);
    }

    private void ReturnToMainMenu()
    {
        // 离开前恢复时间，避免主菜单在 timeScale = 0 下冻结。
        Time.timeScale = 1f;

        AsyncSceneLoader loader = FindFirstObjectByType<AsyncSceneLoader>();
        if (loader != null)
        {
            loader.LoadScene(mainMenuSceneName);
        }
        else
        {
            SceneManager.LoadSceneAsync(
                mainMenuSceneName,
                LoadSceneMode.Single);
        }
    }

    private void ResolveReferences()
    {
        if (resultRoot == null)
        {
            Transform found = FindChild(transform, "ResultPanel");
            if (found != null)
                resultRoot = found.gameObject;
        }

        if (resultRoot == null)
        {
            Debug.LogWarning(
                "GameplayResultPanel: 找不到 ResultPanel 根节点，" +
                "请把结算面板放在名为 ResultPanel 的物体下，或在 Inspector 指定 Result Root。",
                this);
            return;
        }

        Transform root = resultRoot.transform;
        if (totalScoreText == null)
            totalScoreText = FindText(root, "TotalScore");
        if (precisionText == null)
            precisionText = FindText(root, "Precision");
        if (integrityText == null)
            integrityText = FindText(root, "Integrity");
        if (resonanceText == null)
            resonanceText = FindText(root, "Resonance");
        if (deathCountText == null)
            deathCountText = FindText(root, "Death");
        if (perfectCountText == null)
            perfectCountText = FindText(root, "Perfect");
        if (greatCountText == null)
            greatCountText = FindText(root, "Great");
        if (badCountText == null)
            badCountText = FindText(root, "Bad");
        if (missCountText == null)
            missCountText = FindText(root, "Miss");
        if (maxComboText == null)
            maxComboText = FindText(root, "MaxCombo");
        if (maxPerfectComboText == null)
            maxPerfectComboText = FindText(root, "MaxPerfectCombo");
        if (detailsText == null)
            detailsText = FindText(root, "Details");

        if (backToMenuButton == null)
        {
            Transform buttonTransform = FindChild(root, "BackToMenu");
            if (buttonTransform != null)
                backToMenuButton = buttonTransform.GetComponent<Button>();
        }
    }

    private static TextMeshProUGUI FindText(Transform root, string childName)
    {
        Transform child = FindChild(root, childName);
        return child != null ? child.GetComponent<TextMeshProUGUI>() : null;
    }

    private static Transform FindChild(Transform root, string childName)
    {
        if (root == null)
            return null;

        if (root.name == childName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChild(root.GetChild(i), childName);
            if (found != null)
                return found;
        }

        return null;
    }
}
