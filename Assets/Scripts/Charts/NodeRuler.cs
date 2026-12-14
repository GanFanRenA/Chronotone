using System.Globalization;
using UnityEngine;

/// <summary>
/// 标尺模式的共享几何与格式化逻辑（Editor 的 Scene 视图 gizmo 与运行时渲染共用）。
///
/// 曼哈顿折线：相邻两个节点之间，先沿竖直方向走完 Y 差，再沿水平方向走完 Beat 差。
/// 节点的「判定位置」取节点的世界坐标（X 由 beat 经 BPM 推出、Y 为作者摆放值）；
/// 有飞入动画时也按入场结束后的静止位置计算，而不是飞行过程中的偏移位置。
/// </summary>
public static class NodeRuler
{
    /// <summary>Beat 差可化简成的分母集合（即 1/2、1/3、1/4、1/8、1/16）。</summary>
    private static readonly int[] BeatDenominators = { 2, 3, 4, 6, 8, 16 };

    /// <summary>相邻两个节点之间的一段曼哈顿折线（不含 Z，绘制时由调用方补齐）。</summary>
    public readonly struct Segment
    {
        public Segment(
            Vector2 start,
            Vector2 corner,
            Vector2 end,
            float yDistance,
            float beatDistance)
        {
            Start = start;
            Corner = corner;
            End = end;
            YDistance = yDistance;
            BeatDistance = beatDistance;
        }

        /// <summary>折线起点 = 节点 i 的判定位置。</summary>
        public Vector2 Start { get; }

        /// <summary>拐点 = (节点 i 的 X, 节点 i+1 的 Y)。</summary>
        public Vector2 Corner { get; }

        /// <summary>折线终点 = 节点 i+1 的判定位置。</summary>
        public Vector2 End { get; }

        /// <summary>Y 差的绝对值。</summary>
        public float YDistance { get; }

        /// <summary>Beat 差的绝对值。</summary>
        public float BeatDistance { get; }
    }

    /// <summary>
    /// 用两个节点的拍点与判定位置构造一段曼哈顿折线。
    /// 竖直段从 (A.x, A.y) 到 (A.x, B.y)，水平段从 (A.x, B.y) 到 (B.x, B.y)。
    /// </summary>
    public static Segment MakeSegment(
        float beatA,
        Vector2 positionA,
        float beatB,
        Vector2 positionB)
    {
        Vector2 start = positionA;
        Vector2 corner = new Vector2(positionA.x, positionB.y);
        Vector2 end = positionB;
        return new Segment(
            start,
            corner,
            end,
            Mathf.Abs(positionB.y - positionA.y),
            Mathf.Abs(beatB - beatA));
    }

    /// <summary>格式化 Y 差（绝对值，最多两位小数，去掉尾随 0）。</summary>
    public static string FormatY(float y)
    {
        return Mathf.Abs(y).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 格式化 Beat 差（绝对值）：整数显示整数；小数优先化简成分数，
    /// 分母支持 2 / 3 / 4 / 8 / 16（即 1/2、1/3、1/4、1/8、1/16）；
    /// 假分数显示为带分数（如 17/16→1 1/16、3/2→1 1/2）。
    /// 无法用这些分母精确表示时退回小数。
    /// </summary>
    public static string FormatBeat(float beat)
    {
        float value = Mathf.Abs(beat);

        float integerPart = Mathf.Round(value);
        if (Mathf.Abs(value - integerPart) <= 0.001f)
            return integerPart.ToString("0", CultureInfo.InvariantCulture);

        for (int i = 0; i < BeatDenominators.Length; i++)
        {
            int denominator = BeatDenominators[i];
            float numerator = value * denominator;
            float nearest = Mathf.Round(numerator);
            if (Mathf.Abs(numerator - nearest) > 0.01f)
                continue;

            int n = (int)nearest;
            int d = denominator;
            int gcd = GreatestCommonDivisor(n, d);
            n /= gcd;
            d /= gcd;
            if (d == 1)
                return n.ToString(CultureInfo.InvariantCulture);

            return FormatFraction(n, d);
        }

        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 把 (numerator / denominator) 显示为分数；假分数转带分数：
    /// 17/16 → "1 1/16"、3/2 → "1 1/2"。带分数的整数部分与分数之间用空格分隔。
    /// </summary>
    private static string FormatFraction(int numerator, int denominator)
    {
        if (numerator < denominator)
            return string.Concat(
                numerator.ToString(CultureInfo.InvariantCulture),
                "/",
                denominator.ToString(CultureInfo.InvariantCulture));

        int whole = numerator / denominator;
        int remainder = numerator % denominator;
        if (remainder == 0)
            return whole.ToString(CultureInfo.InvariantCulture);

        return string.Concat(
            whole.ToString(CultureInfo.InvariantCulture),
            " ",
            remainder.ToString(CultureInfo.InvariantCulture),
            "/",
            denominator.ToString(CultureInfo.InvariantCulture));
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        a = Mathf.Abs(a);
        b = Mathf.Abs(b);
        while (b != 0)
        {
            int remainder = a % b;
            a = b;
            b = remainder;
        }

        return a == 0 ? 1 : a;
    }
}
