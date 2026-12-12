using System;

/// <summary>一次完整游玩的结算结果：原始统计 + 三个分项 + 总分。</summary>
public readonly struct GameplayScoreResult
{
    public GameplayScoreResult(
        int totalNoteCount,
        int perfectCount,
        int greatCount,
        int badCount,
        int missCount,
        int deathCount,
        int maxCombo,
        int maxPerfectCombo,
        int precisionScore,
        int integrityScore,
        int resonanceScore,
        int totalScore)
    {
        TotalNoteCount = totalNoteCount;
        PerfectCount = perfectCount;
        GreatCount = greatCount;
        BadCount = badCount;
        MissCount = missCount;
        DeathCount = deathCount;
        MaxCombo = maxCombo;
        MaxPerfectCombo = maxPerfectCombo;
        PrecisionScore = precisionScore;
        IntegrityScore = integrityScore;
        ResonanceScore = resonanceScore;
        TotalScore = totalScore;
    }

    /// <summary>总物量：手动触发（可判定、非 Auto）节点数量。</summary>
    public int TotalNoteCount { get; }

    public int PerfectCount { get; }
    public int GreatCount { get; }
    public int BadCount { get; }
    public int MissCount { get; }

    /// <summary>总死亡次数（等于回溯次数）。</summary>
    public int DeathCount { get; }

    public int MaxCombo { get; }
    public int MaxPerfectCombo { get; }

    public int PrecisionScore { get; }
    public int IntegrityScore { get; }
    public int ResonanceScore { get; }
    public int TotalScore { get; }
}

/// <summary>结算得分规则（纯函数，便于复用与测试）。</summary>
public static class GameplayScoreCalculator
{
    /// <summary>节点分（Precision）满分。</summary>
    public const int PrecisionMax = 900000;

    /// <summary>时间完整度分（Integrity）满分；回溯扣分从它开始减，最低 0。</summary>
    public const int IntegrityMax = 50000;

    /// <summary>连击分（Resonance）满分。</summary>
    public const int ResonanceMax = 50000;

    /// <summary>
    /// 节点分：每个手动节点 900000/N，Perfect ×1、Great ×0.6、Bad/Miss ×0。
    /// 全 Perfect 时恰好等于 900000。
    /// </summary>
    public static int Precision(
        int totalNoteCount,
        int perfectCount,
        int greatCount)
    {
        if (totalNoteCount <= 0)
            return 0;

        double perNote = (double)PrecisionMax / totalNoteCount;
        double score = perNote * perfectCount + perNote * 0.6 * greatCount;
        return Round(score);
    }

    /// <summary>时间完整度分：50000 - 回溯扣分，最低 0。</summary>
    public static int Integrity(int deathCount)
    {
        double score = IntegrityMax - RewindDeduction(deathCount);
        return Math.Max(0, Round(score));
    }

    /// <summary>
    /// 回溯扣分：第 1 次 -10000；2-3 每次 -2500；4-5 每次 -2000；
    /// 6-10 每次 -1000；11-20 每次 -500；21-50 每次 -250；51+ 每次 -100。
    /// </summary>
    public static double RewindDeduction(int deathCount)
    {
        if (deathCount <= 0)
            return 0d;

        double total = 0d;
        for (int ordinal = 1; ordinal <= deathCount; ordinal++)
            total += DeductionForRewind(ordinal);

        return total;
    }

    private static double DeductionForRewind(int ordinal)
    {
        if (ordinal <= 1)
            return 10000d;
        if (ordinal <= 3)
            return 2500d;
        if (ordinal <= 5)
            return 2000d;
        if (ordinal <= 10)
            return 1000d;
        if (ordinal <= 20)
            return 500d;
        if (ordinal <= 50)
            return 250d;
        return 100d;
    }

    /// <summary>连击分：[最高Combo + 最高PerfectCombo/5] / N × 50000，上限 50000。</summary>
    public static int Resonance(
        int totalNoteCount,
        int maxCombo,
        int maxPerfectCombo)
    {
        if (totalNoteCount <= 0)
            return 0;

        double ratio = (maxCombo + maxPerfectCombo / 5.0) / totalNoteCount;
        double score = ratio * ResonanceMax;
        return Math.Clamp(Round(score), 0, ResonanceMax);
    }

    public static GameplayScoreResult Compute(
        int totalNoteCount,
        int perfectCount,
        int greatCount,
        int badCount,
        int missCount,
        int deathCount,
        int maxCombo,
        int maxPerfectCombo)
    {
        int precision = Precision(totalNoteCount, perfectCount, greatCount);
        int integrity = Integrity(deathCount);
        int resonance = Resonance(totalNoteCount, maxCombo, maxPerfectCombo);
        int total = precision + integrity + resonance;

        return new GameplayScoreResult(
            totalNoteCount,
            perfectCount,
            greatCount,
            badCount,
            missCount,
            deathCount,
            maxCombo,
            maxPerfectCombo,
            precision,
            integrity,
            resonance,
            total);
    }

    private static int Round(double value) =>
        (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
