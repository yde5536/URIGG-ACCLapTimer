namespace AccLapTimer.Core;

/// <summary>두 랩의 구간별 비교 결과.</summary>
public sealed record DominanceResult(
    int MiniSectors, bool[] AFaster, float[] DeltaMs, double ShareA, int[] Boundaries, int LapDiffMs);

public static class Dominance
{
    public const int DefaultMiniSectors = 25;   // 너무 잘게 나누면 얼룩덜룩해져 흐름이 안 보인다

    /// <summary>
    /// 트랙을 미니 섹터로 나누고, 각 구간을 지나는 데 걸린 시간을 비교한다.
    /// 두 주행 기록은 같은 위치 지점(LapTrace.Points)으로 맞춰져 있으므로 같은 칸끼리 바로 뺄 수 있다.
    /// 진행률은 트랙 길이에 비례하므로, 이긴 구간 수의 비율이 곧 트랙 길이 기준 비율이다.
    /// </summary>
    public static DominanceResult Compare(LapTrace a, LapTrace b, int miniSectors = DefaultMiniSectors)
    {
        if (a.Points != b.Points) throw new ArgumentException("두 주행 기록의 점 수가 다릅니다.");
        int n = a.Points;
        var bounds = Enumerable.Range(0, miniSectors + 1).Select(k => (int)Math.Round((double)k * n / miniSectors)).ToArray();
        float TimeAtIdx(LapTrace t, int i) => i >= n ? t.LapTimeMs : t.Time[i];

        var aFaster = new bool[miniSectors];
        var delta = new float[miniSectors];
        int winsA = 0;
        for (int k = 0; k < miniSectors; k++)
        {
            float da = TimeAtIdx(a, bounds[k + 1]) - TimeAtIdx(a, bounds[k]);
            float db = TimeAtIdx(b, bounds[k + 1]) - TimeAtIdx(b, bounds[k]);
            delta[k] = da - db;            // 음수 = 랩 A가 빠름
            aFaster[k] = da <= db;
            if (aFaster[k]) winsA++;
        }
        return new DominanceResult(miniSectors, aFaster, delta, (double)winsA / miniSectors, bounds, a.LapTimeMs - b.LapTimeMs);
    }
}
