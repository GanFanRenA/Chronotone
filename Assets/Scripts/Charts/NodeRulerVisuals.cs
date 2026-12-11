using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 标尺模式的运行时可视化（仅 GamePlay）：画出相邻节点之间的 Y 差（竖直虚线）与
/// Beat 差（水平实线）。由 ChartPlayer 在 Start 时自动创建，不需要在场景里手摆物体；
/// 关闭标尺模式或节点不足两个时不创建任何东西。
/// 判定位置取自烘焙节点数据（NodeData.position），因此飞入动画不会影响标尺读数。
///
/// 实时段：当玩家已经「经过」节点 N（<see cref="Player.NextDueNodeIndex"/> 越过 N）后，
/// N→N+1 的固定标尺被取消，改为从角色当前可见位置（实时）到节点 N+1 的标尺；
/// 仍按「Y 虚线、X 实线」绘制，但不再显示距离标签（起点每一帧都在变）。
/// 已越过的段保持隐藏、不恢复固定标尺；只有死亡回溯（NextDueNodeIndex 回退）时，
/// 被回退覆盖的段才重新作为「未到达」的静态段显示。
///
/// 括弧分组：对连续 ≥3 个节点且 Beat 间隔相同的分组，在它们上方或下方画一个括弧
/// （横线 + 两端竖线）并标注几连（数字始终显示在左端点右边一点）。
/// 上下位置按「最高点 / 最低点 到首节点 Y 的距离哪个更近」选择，数字跟着放到对应一侧。
/// 未进入时左端固定在首节点、数字为总数；进入分组后左端跟随角色实时位置、
/// 数字改为剩余数并按严格判定（BasicJudgement.NextPendingNodeIndex）递减。
/// 括弧对象只在创建时构建一次，之后仅更新受影响分组的左端与数字，不整体重建。
/// </summary>
public class NodeRulerVisuals : MonoBehaviour
{
    private const float LineWidth = 0.04f;
    private const float LabelFontSize = 5f;
    private const float LabelOffset = 0.35f;
    private const float DashWorldLength = 0.6f;
    private const int DashTextureWidth = 8;

    private const float BracketHeightOffset = 0.9f;
    private const float BracketCountOffset = 0.4f;
    private const float BracketCapHalfHeight = 0.2f;
    private const float BracketCountRightOffset = 0.3f;
    private const float IntervalTolerance = 0.0001f;

    private ChartPlayer chartPlayer;
    private Player player;
    private BasicJudgement judgement;
    private IReadOnlyList<NodeData> nodes;
    private readonly List<SegmentVisual> segments = new List<SegmentVisual>();

    private Material lineMaterial;
    private int sortingLayerId;
    private int sortingOrder;
    private TMP_FontAsset font;
    private GameSettingsSO settings;
    private readonly List<BracketVisual> brackets = new List<BracketVisual>();

    /// <summary>最近一次已应用全量段状态的 <see cref="Player.NextDueNodeIndex"/>；用于检测节点推进 / 死亡回溯。</summary>
    private int appliedNextDueNodeIndex = int.MinValue;

    /// <summary>最近一次已应用括弧状态的判定索引（严格判定）；用于检测判定推进 / 回溯。</summary>
    private int appliedJudgementIndex = int.MinValue;

    /// <summary>每个相邻节点对（i → i+1）的一条曼哈顿折线，含绘制引用与固定端点。</summary>
    private sealed class SegmentVisual
    {
        public Vector2 From;
        public Vector2 To;
        public LineRenderer YLine;
        public LineRenderer XLine;
        public Material DashMaterial;
        public TextMeshPro Label;
    }

    /// <summary>括弧的三种显示相位：隐藏 / 完整（未进入）/ 激活（角色已进入）。</summary>
    private enum BracketPhase
    {
        Hidden,
        Full,
        Active
    }

    /// <summary>一个「连续相同间隔」分组的括弧：横线 + 两端竖线 + 几连数字。</summary>
    private sealed class BracketVisual
    {
        public int FirstNode;
        public int LastNode;
        public int NodeCount;
        public BracketPhase Phase;
        public int ShownCount = -1;
        public float BracketY;
        public float CountLabelY;
        public float RightX;
        public LineRenderer Bar;
        public LineRenderer LeftCap;
        public LineRenderer RightCap;
        public TextMeshPro CountLabel;
    }

    public static NodeRulerVisuals Create(ChartPlayer chartPlayer)
    {
        if (chartPlayer == null)
            return null;

        GameSettingsSO settings = chartPlayer.GameSettings;
        if (settings == null || !settings.RulerMode)
            return null;

        IReadOnlyList<NodeData> nodes = chartPlayer.Nodes;
        if (nodes == null || nodes.Count < 2)
            return null;

        ResolveLineStyle(
            chartPlayer,
            out Material baseMaterial,
            out int sortingLayerId,
            out int sortingOrder);
        if (baseMaterial == null)
        {
            Debug.LogWarning(
                "NodeRulerVisuals 找不到可用的线条材质，标尺线不会显示。",
                chartPlayer);
            return null;
        }

        TMP_FontAsset font = ResolveFont();
        if (font == null)
            Debug.LogWarning(
                "NodeRulerVisuals 找不到可用的字体，标尺标签不会显示。",
                chartPlayer);

        Texture2D dashTexture = CreateDashTexture();

        var root = new GameObject("Ruler Lines");
        root.transform.SetParent(chartPlayer.transform, false);
        root.transform.localPosition = Vector3.zero;

        var owner = root.AddComponent<MaterialOwner>();
        owner.material = baseMaterial;
        owner.texture = dashTexture;

        var visuals = root.AddComponent<NodeRulerVisuals>();
        visuals.chartPlayer = chartPlayer;
        visuals.nodes = nodes;
        visuals.player = chartPlayer.ResolvePlayer();
        visuals.lineMaterial = baseMaterial;
        visuals.sortingLayerId = sortingLayerId;
        visuals.sortingOrder = sortingOrder;
        visuals.font = font;
        visuals.settings = settings;

        float z = root.transform.position.z;

        for (int i = 0; i + 1 < nodes.Count; i++)
        {
            NodeData a = nodes[i];
            NodeData b = nodes[i + 1];
            if (a == null || b == null)
            {
                // 保留占位，保证 segments[i] 始终对应节点对 i→i+1。
                visuals.segments.Add(new SegmentVisual());
                continue;
            }

            var segment = new SegmentVisual
            {
                From = a.position,
                To = b.position
            };

            Vector2 corner = new Vector2(segment.From.x, segment.To.y);

            // Y 虚线：始终创建。静态段按节点 Y 差显示，实时段按「角色 → 下一节点」的
            // 竖直差显示；零长度时由 SetLine 隐藏。
            segment.YLine = CreateDashedLine(
                root.transform,
                segment.From,
                corner,
                z,
                settings.RulerDashColor,
                baseMaterial,
                dashTexture,
                sortingLayerId,
                sortingOrder,
                out segment.DashMaterial);

            // X 实线：始终创建，理由同上。
            segment.XLine = CreateSolidLine(
                root.transform,
                corner,
                segment.To,
                z,
                settings.RulerSolidColor,
                baseMaterial,
                sortingLayerId,
                sortingOrder);

            // Beat 差标签只在静态段显示；同拍相邻（Beat 差为 0）时无意义，不创建。
            float beatDistance = Mathf.Abs(b.beat - a.beat);
            if (font != null && beatDistance > 0.0001f)
            {
                segment.Label = CreateLabel(
                    root.transform,
                    (corner + segment.To) * 0.5f + Vector2.up * LabelOffset,
                    z,
                    NodeRuler.FormatBeat(beatDistance),
                    settings.RulerLabelColor,
                    font,
                    sortingLayerId,
                    sortingOrder + 1);
            }

            // 统一用静态姿态初始化：把零长度线隐藏、显示标签。
            ApplyStaticPose(segment, z);

            visuals.segments.Add(segment);
        }

        visuals.BuildBrackets();

        if (root.transform.childCount == 0)
        {
            Object.Destroy(root);
            return null;
        }

        return visuals;
    }

    private void Update()
    {
        if (chartPlayer == null || nodes == null || segments.Count == 0)
            return;

        if (player == null)
            player = chartPlayer.ResolvePlayer();
        if (player == null)
            return;

        int nextNodeIndex = player.NextDueNodeIndex;
        int judgementIndex = ResolveJudgementIndex();

        // 段状态按「时间推进」变化（含 auto 节点）。
        if (nextNodeIndex != appliedNextDueNodeIndex)
        {
            ApplyAllSegmentStates(nextNodeIndex);
            appliedNextDueNodeIndex = nextNodeIndex;
        }

        // 括弧相位/数字按「严格判定」变化。
        if (judgementIndex != appliedJudgementIndex)
        {
            UpdateBrackets(judgementIndex);
            appliedJudgementIndex = judgementIndex;
        }

        // 实时段与 Active 括弧的左端都跟随角色（每帧刷新）。
        int liveIndex = nextNodeIndex - 1;
        if (liveIndex >= 0 && liveIndex < segments.Count)
        {
            NodeData target = nodes[liveIndex + 1];
            if (target != null)
            {
                ApplyLivePose(
                    segments[liveIndex],
                    (Vector2)player.VisualPosition,
                    target.position,
                    transform.position.z);
            }
        }

        foreach (BracketVisual bracket in brackets)
        {
            if (bracket.Phase == BracketPhase.Active)
                UpdateActiveBracketLeft(bracket, player.VisualPosition.x);
        }
    }

    /// <summary>
    /// 括弧用的「下一个待判定节点」索引（严格判定）：
    /// 取 <see cref="BasicJudgement.NextPendingNodeIndex"/>，全部判定完成（-1）时视为已过全部节点。
    /// 找不到判定组件时退回时间推进的 <see cref="Player.NextDueNodeIndex"/>。
    /// </summary>
    private int ResolveJudgementIndex()
    {
        if (judgement == null)
            judgement = player != null ? player.GetComponent<BasicJudgement>() : null;

        if (judgement == null)
            return player.NextDueNodeIndex;

        int index = judgement.NextPendingNodeIndex;
        return index < 0 ? nodes.Count : index;
    }

    /// <summary>
    /// 按「角色正赶往哪个节点」把所有段划分成三类：
    /// 已越过（startIndex &lt; nextNodeIndex - 1）→ 隐藏、不再显示固定标尺；
    /// 当前实时段（startIndex == nextNodeIndex - 1）→ 角色实时位置到下一节点；
    /// 未到达（startIndex &gt; nextNodeIndex - 1）→ 静态固定标尺（含距离标签）。
    /// </summary>
    private void ApplyAllSegmentStates(int nextNodeIndex)
    {
        float z = transform.position.z;
        for (int i = 0; i < segments.Count; i++)
        {
            if (i < nextNodeIndex - 1)
            {
                ApplyHiddenPose(segments[i]);
            }
            else if (i == nextNodeIndex - 1)
            {
                NodeData target = nodes[i + 1];
                if (target != null)
                {
                    ApplyLivePose(
                        segments[i],
                        (Vector2)player.VisualPosition,
                        target.position,
                        z);
                }
            }
            else
            {
                ApplyStaticPose(segments[i], z);
            }
        }
    }

    private static void ApplyHiddenPose(SegmentVisual segment)
    {
        if (segment.YLine != null)
            segment.YLine.positionCount = 0;
        if (segment.XLine != null)
            segment.XLine.positionCount = 0;
        if (segment.Label != null)
            segment.Label.gameObject.SetActive(false);
    }

    /// <summary>
    /// 一次性扫描所有段，找出连续相同 Beat 间隔的分组（至少 3 个节点），
    /// 为每个分组创建持久的括弧对象；之后只按角色进度更新相位，不再重建。
    /// </summary>
    private void BuildBrackets()
    {
        int i = 0;
        while (i < segments.Count)
        {
            if (nodes[i] == null || nodes[i + 1] == null)
            {
                i++;
                continue;
            }

            float referenceInterval = nodes[i + 1].beat - nodes[i].beat;
            if (Mathf.Abs(referenceInterval) <= IntervalTolerance)
            {
                // 同拍（零间隔）节点不构成有意义的「连」。
                i++;
                continue;
            }

            int j = i;
            while (j + 1 < segments.Count &&
                   nodes[j + 1] != null &&
                   nodes[j + 2] != null &&
                   IsSameInterval(
                       nodes[j + 2].beat - nodes[j + 1].beat,
                       referenceInterval))
            {
                j++;
            }

            int nodeCount = j - i + 2;
            if (nodeCount >= 3)
                brackets.Add(CreateBracket(i, j + 1, nodeCount));

            i = j + 1;
        }
    }

    /// <summary>
    /// <summary>
    /// 判定推进 / 回溯后按严格判定索引更新每个括弧的相位与数字，只改受影响的部分。
    /// </summary>
    private void UpdateBrackets(int judgementIndex)
    {
        foreach (BracketVisual bracket in brackets)
        {
            BracketPhase phase;
            if (judgementIndex > bracket.LastNode)
                phase = BracketPhase.Hidden;
            else if (judgementIndex <= bracket.FirstNode)
                phase = BracketPhase.Full;
            else
                phase = BracketPhase.Active;

            if (phase != bracket.Phase)
            {
                bracket.Phase = phase;
                switch (phase)
                {
                    case BracketPhase.Hidden:
                        ApplyBracketHidden(bracket);
                        break;

                    case BracketPhase.Full:
                        ApplyBracketFull(bracket);
                        break;

                    case BracketPhase.Active:
                        ApplyBracketActive(bracket, judgementIndex);
                        break;
                }
            }
            else if (phase == BracketPhase.Active)
            {
                // 仍处于 Active，但剩余数可能变了（判定推进）。
                int remaining = bracket.LastNode - judgementIndex + 1;
                if (remaining != bracket.ShownCount)
                {
                    SetBracketCount(
                        bracket,
                        remaining,
                        player.VisualPosition.x + BracketCountRightOffset);
                }
            }
        }
    }

    private BracketVisual CreateBracket(
        int firstNode,
        int lastNode,
        int nodeCount)
    {
        float startX = nodes[firstNode].position.x;
        float endX = nodes[lastNode].position.x;

        float firstY = nodes[firstNode].position.y;
        float minY = firstY;
        float maxY = firstY;
        for (int k = firstNode + 1; k <= lastNode; k++)
        {
            float y = nodes[k].position.y;
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }

        // 选择括弧显示在段落上方还是下方：对比「最高点」与「最低点」到首节点的 Y 距离，
        // 哪边更近就把括弧放在哪边（几连数字跟着放到对应一侧）。
        float bracketY;
        float countLabelY;
        if (Mathf.Abs(maxY - firstY) <= Mathf.Abs(minY - firstY))
        {
            bracketY = maxY + BracketHeightOffset;
            countLabelY = bracketY + BracketCountOffset;
        }
        else
        {
            bracketY = minY - BracketHeightOffset;
            countLabelY = bracketY - BracketCountOffset;
        }

        float z = transform.position.z;
        Color bracketColor = settings.RulerBracketColor;

        var bracket = new BracketVisual
        {
            FirstNode = firstNode,
            LastNode = lastNode,
            NodeCount = nodeCount,
            Phase = BracketPhase.Hidden,
            BracketY = bracketY,
            CountLabelY = countLabelY,
            RightX = endX,
            Bar = CreateSolidLine(
                transform,
                new Vector2(startX, bracketY),
                new Vector2(endX, bracketY),
                z,
                bracketColor,
                lineMaterial,
                sortingLayerId,
                sortingOrder),
            LeftCap = CreateSolidLine(
                transform,
                new Vector2(startX, bracketY - BracketCapHalfHeight),
                new Vector2(startX, bracketY + BracketCapHalfHeight),
                z,
                bracketColor,
                lineMaterial,
                sortingLayerId,
                sortingOrder),
            RightCap = CreateSolidLine(
                transform,
                new Vector2(endX, bracketY - BracketCapHalfHeight),
                new Vector2(endX, bracketY + BracketCapHalfHeight),
                z,
                bracketColor,
                lineMaterial,
                sortingLayerId,
                sortingOrder)
        };

        if (font != null)
        {
            bracket.CountLabel = CreateLabel(
                transform,
                new Vector2(
                    startX + BracketCountRightOffset,
                    countLabelY),
                z,
                nodeCount.ToString(CultureInfo.InvariantCulture),
                settings.RulerLabelColor,
                font,
                sortingLayerId,
                sortingOrder + 1);
        }

        ApplyBracketHidden(bracket);
        return bracket;
    }

    private static void ApplyBracketHidden(BracketVisual bracket)
    {
        bracket.Bar.positionCount = 0;
        bracket.LeftCap.positionCount = 0;
        bracket.RightCap.positionCount = 0;
        if (bracket.CountLabel != null)
            bracket.CountLabel.gameObject.SetActive(false);
    }

    private void ApplyBracketFull(BracketVisual bracket)
    {
        float leftX = nodes[bracket.FirstNode].position.x;
        SetBracketGeometry(bracket, leftX);
        SetBracketCount(bracket, bracket.NodeCount, leftX + BracketCountRightOffset);
    }

    private void ApplyBracketActive(BracketVisual bracket, int judgementIndex)
    {
        float leftX = player.VisualPosition.x;
        SetBracketGeometry(bracket, leftX);
        int remaining = bracket.LastNode - judgementIndex + 1;
        SetBracketCount(bracket, remaining, leftX + BracketCountRightOffset);
    }

    private void SetBracketGeometry(BracketVisual bracket, float leftX)
    {
        float z = transform.position.z;
        bracket.Bar.positionCount = 2;
        bracket.Bar.SetPosition(0, new Vector3(leftX, bracket.BracketY, z));
        bracket.Bar.SetPosition(1, new Vector3(bracket.RightX, bracket.BracketY, z));

        bracket.LeftCap.positionCount = 2;
        bracket.LeftCap.SetPosition(
            0,
            new Vector3(leftX, bracket.BracketY - BracketCapHalfHeight, z));
        bracket.LeftCap.SetPosition(
            1,
            new Vector3(leftX, bracket.BracketY + BracketCapHalfHeight, z));

        bracket.RightCap.positionCount = 2;
        bracket.RightCap.SetPosition(
            0,
            new Vector3(bracket.RightX, bracket.BracketY - BracketCapHalfHeight, z));
        bracket.RightCap.SetPosition(
            1,
            new Vector3(bracket.RightX, bracket.BracketY + BracketCapHalfHeight, z));
    }

    private void SetBracketCount(BracketVisual bracket, int count, float countX)
    {
        bracket.ShownCount = count;
        if (bracket.CountLabel != null)
        {
            bracket.CountLabel.text = count.ToString(CultureInfo.InvariantCulture);
            bracket.CountLabel.transform.position = new Vector3(
                countX,
                bracket.CountLabelY,
                transform.position.z);
            bracket.CountLabel.gameObject.SetActive(true);
        }
    }

    private void UpdateActiveBracketLeft(BracketVisual bracket, float characterX)
    {
        float z = transform.position.z;
        bracket.Bar.SetPosition(0, new Vector3(characterX, bracket.BracketY, z));
        bracket.LeftCap.SetPosition(
            0,
            new Vector3(characterX, bracket.BracketY - BracketCapHalfHeight, z));
        bracket.LeftCap.SetPosition(
            1,
            new Vector3(characterX, bracket.BracketY + BracketCapHalfHeight, z));

        if (bracket.CountLabel != null)
        {
            bracket.CountLabel.transform.position = new Vector3(
                characterX + BracketCountRightOffset,
                bracket.CountLabelY,
                z);
        }
    }

    private static bool IsSameInterval(float a, float b) =>
        Mathf.Abs(a - b) <= IntervalTolerance;

    private static void ApplyStaticPose(SegmentVisual segment, float z)
    {
        Vector2 corner = new Vector2(segment.From.x, segment.To.y);
        SetLine(segment.YLine, segment.DashMaterial, segment.From, corner, z);
        SetLine(segment.XLine, null, corner, segment.To, z);
        if (segment.Label != null)
            segment.Label.gameObject.SetActive(true);
    }

    private static void ApplyLivePose(
        SegmentVisual segment,
        Vector2 from,
        Vector2 to,
        float z)
    {
        Vector2 corner = new Vector2(from.x, to.y);
        SetLine(segment.YLine, segment.DashMaterial, from, corner, z);
        SetLine(segment.XLine, null, corner, to, z);
        if (segment.Label != null)
            segment.Label.gameObject.SetActive(false);
    }

    private static void SetLine(
        LineRenderer line,
        Material dashMaterial,
        Vector2 from,
        Vector2 to,
        float z)
    {
        if (line == null)
            return;

        float length = Vector2.Distance(from, to);
        if (length < 0.0001f)
        {
            line.positionCount = 0;
            return;
        }

        // 每段虚线各用一份材质实例：mainTextureScale.x 需要按线长设置，
        // 才能让虚线密度（每段的实/空长度）在不同长度下保持一致。
        if (dashMaterial != null)
        {
            dashMaterial.mainTextureScale = new Vector2(
                Mathf.Max(1f, length / DashWorldLength),
                1f);
        }

        line.positionCount = 2;
        line.SetPosition(0, new Vector3(from.x, from.y, z));
        line.SetPosition(1, new Vector3(to.x, to.y, z));
    }

    private static LineRenderer CreateSolidLine(
        Transform parent,
        Vector2 from,
        Vector2 to,
        float z,
        Color color,
        Material baseMaterial,
        int sortingLayerId,
        int sortingOrder)
    {
        var lineObject = new GameObject("Beat Line");
        lineObject.transform.SetParent(parent, false);

        var line = lineObject.AddComponent<LineRenderer>();
        ConfigureLine(line);
        line.sharedMaterial = baseMaterial;
        line.textureMode = LineTextureMode.Stretch;
        line.startColor = color;
        line.endColor = color;
        line.sortingLayerID = sortingLayerId;
        line.sortingOrder = sortingOrder;
        line.positionCount = 2;
        line.SetPosition(0, new Vector3(from.x, from.y, z));
        line.SetPosition(1, new Vector3(to.x, to.y, z));
        return line;
    }

    private static LineRenderer CreateDashedLine(
        Transform parent,
        Vector2 from,
        Vector2 to,
        float z,
        Color color,
        Material baseMaterial,
        Texture2D dashTexture,
        int sortingLayerId,
        int sortingOrder,
        out Material dashMaterial)
    {
        float length = Vector2.Distance(from, to);

        // 每段虚线各用一份材质实例：mainTextureScale.x 需要按线长设置，
        // 才能让虚线密度（每段的实/空长度）在不同长度下保持一致。
        dashMaterial = new Material(baseMaterial)
        {
            hideFlags = HideFlags.DontSave,
            mainTexture = dashTexture
        };
        if (dashMaterial.HasProperty("_Color"))
            dashMaterial.color = Color.white;
        dashMaterial.mainTextureScale = new Vector2(
            Mathf.Max(1f, length / DashWorldLength),
            1f);

        var lineObject = new GameObject("Y Line");
        lineObject.transform.SetParent(parent, false);

        var line = lineObject.AddComponent<LineRenderer>();
        ConfigureLine(line);
        line.sharedMaterial = dashMaterial;
        line.textureMode = LineTextureMode.Tile;
        line.startColor = color;
        line.endColor = color;
        line.sortingLayerID = sortingLayerId;
        line.sortingOrder = sortingOrder;
        line.positionCount = 2;
        line.SetPosition(0, new Vector3(from.x, from.y, z));
        line.SetPosition(1, new Vector3(to.x, to.y, z));

        lineObject.AddComponent<MaterialOwner>().material = dashMaterial;
        return line;
    }

    private static TextMeshPro CreateLabel(
        Transform parent,
        Vector2 position,
        float z,
        string text,
        Color color,
        TMP_FontAsset font,
        int sortingLayerId,
        int sortingOrder)
    {
        var labelObject = new GameObject("Ruler Label");
        labelObject.transform.SetParent(parent, false);
        labelObject.transform.position = new Vector3(position.x, position.y, z);

        var label = labelObject.AddComponent<TextMeshPro>();
        label.font = font;
        label.text = text;
        label.fontSize = LabelFontSize;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.sortingLayerID = sortingLayerId;
        label.sortingOrder = sortingOrder;
        return label;
    }

    private static void ConfigureLine(LineRenderer line)
    {
        line.useWorldSpace = true;
        line.loop = false;
        line.widthMultiplier = LineWidth;
        line.numCapVertices = 4;
        line.numCornerVertices = 4;
        line.alignment = LineAlignment.View;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
    }

    /// <summary>
    /// 线路材质与排序优先沿用玩家本体的 SpriteRenderer：材质和当前渲染管线兼容，
    /// 排序比玩家低 1，保证标尺线在角色身后。找不到玩家时退回节点样式。
    /// </summary>
    private static void ResolveLineStyle(
        ChartPlayer chartPlayer,
        out Material material,
        out int sortingLayerId,
        out int sortingOrder)
    {
        material = null;
        sortingLayerId = 0;
        sortingOrder = 1;

        Player player = chartPlayer.ResolvePlayer();
        if (player != null)
        {
            Transform visualRoot = player.transform.Find("VisualRoot");
            SpriteRenderer renderer = visualRoot != null
                ? visualRoot.GetComponent<SpriteRenderer>()
                : player.GetComponent<SpriteRenderer>();
            if (renderer != null)
            {
                material = CloneLineMaterial(renderer.sharedMaterial);
                sortingLayerId = renderer.sortingLayerID;
                sortingOrder = Mathf.Max(0, renderer.sortingOrder - 1);
                if (material != null)
                    return;
            }
        }

        Transform root = chartPlayer.scanRoot != null
            ? chartPlayer.scanRoot
            : chartPlayer.transform;
        foreach (NodeMarker marker in
                 root.GetComponentsInChildren<NodeMarker>(true))
        {
            if (marker == null)
                continue;

            SpriteRenderer renderer =
                marker.GetComponentInChildren<SpriteRenderer>(true);
            if (renderer == null)
                continue;

            material = CloneLineMaterial(renderer.sharedMaterial);
            sortingLayerId = renderer.sortingLayerID;
            sortingOrder = Mathf.Max(0, renderer.sortingOrder - 1);
            break;
        }

        if (material == null)
            material = CreateFallbackMaterial();
    }

    /// <summary>
    /// 复制 Sprite 的材质以继承当前渲染管线与透明混合，但把贴图换成纯白，
    /// 否则 LineRenderer 会把 Sprite 图案拉伸到整条线上。
    /// </summary>
    private static Material CloneLineMaterial(Material source)
    {
        if (source == null)
            return null;

        var material = new Material(source)
        {
            hideFlags = HideFlags.DontSave
        };
        material.mainTexture = Texture2D.whiteTexture;
        if (material.HasProperty("_Color"))
            material.color = Color.white;
        return material;
    }

    private static Material CreateFallbackMaterial()
    {
        Shader shader = Shader.Find("Sprites/Default")
            ?? Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
            ?? Shader.Find("Unlit/Color");
        return shader != null
            ? new Material(shader) { hideFlags = HideFlags.DontSave }
            : null;
    }

    private static Texture2D CreateDashTexture()
    {
        var texture = new Texture2D(
            DashTextureWidth,
            1,
            TextureFormat.RGBA32,
            false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };

        var pixels = new Color32[DashTextureWidth];
        int solidCount = DashTextureWidth / 2;
        for (int i = 0; i < DashTextureWidth; i++)
        {
            pixels[i] = i < solidCount
                ? new Color32(255, 255, 255, 255)
                : new Color32(255, 255, 255, 0);
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    private static TMP_FontAsset ResolveFont()
    {
        TMP_Settings.LoadDefaultSettings();

        TMP_FontAsset loaded = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        if (loaded != null)
            return loaded;

        TMP_FontAsset[] fonts =
            Resources.LoadAll<TMP_FontAsset>("Fonts & Materials");
        if (fonts != null)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null)
                    return fonts[i];
            }
        }

        return TMP_Settings.instance != null
            ? TMP_Settings.defaultFontAsset
            : null;
    }

    /// <summary>运行时创建的材质/贴图随根物体一起销毁，避免退出 Play 后残留。</summary>
    private sealed class MaterialOwner : MonoBehaviour
    {
        public Material material;
        public Texture2D texture;

        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);

            if (texture != null)
                Destroy(texture);
        }
    }
}
