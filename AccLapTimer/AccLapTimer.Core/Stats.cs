namespace AccLapTimer.Core;

public sealed record LapStats(int Count, int CleanCount, int? BestMs, double? MeanMs, double? StdevMs, int?[] BestSectors, int? IdealMs);

public static class Stats
{
    /// <summary>
    /// 최고·평균·표준편차·섹터별 최고·이론 최고를 계산한다.
    /// 평균과 표준편차는 정상 랩(유효 + 피트 아님)만으로 계산한다. includeAll이 true면 모든 랩으로.
    /// 이론 최고 = 섹터별 최고의 합: 어디서 시간을 더 줄일 수 있는지 보여 준다.
    /// </summary>
    public static LapStats Summarize(IReadOnlyCollection<LapRow> laps, bool includeAll = false)
    {
        var used = laps.Where(l => includeAll || l.IsClean).ToList();
        var times = used.Select(l => (double)l.LapTimeMs).ToList();
        double? mean = times.Count > 0 ? times.Average() : null;
        // 표본 표준편차는 랩이 2개 이상이어야 계산된다.
        double? sd = times.Count >= 2 ? Math.Sqrt(times.Sum(t => (t - mean!.Value) * (t - mean.Value)) / (times.Count - 1)) : null;
        var bestSectors = new int?[3];
        for (int i = 0; i < 3; i++)
        {
            var vals = used.Select(l => l.Sectors[i]).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            bestSectors[i] = vals.Count > 0 ? vals.Min() : null;
        }
        int? ideal = bestSectors.All(v => v.HasValue) ? bestSectors.Sum(v => v!.Value) : null;
        return new LapStats(laps.Count, laps.Count(l => l.IsClean), used.Count > 0 ? used.Min(l => l.LapTimeMs) : null,
            mean, sd, bestSectors, ideal);
    }

    /// <summary>
    /// 미니 섹터 기준 이론 최고: 트랙을 미니 섹터로 나눠 칸마다 가장 빨랐던 시간을 더한다.
    /// 섹터 3개보다 잘게 나누므로 "이 랩들의 좋은 부분만 이으면 낼 수 있는 기록"에 더 가깝다.
    /// 칸 경계는 트랙 진행률로 정하므로 주행 기록(LapTrace)이 있는 랩만 쓸 수 있다.
    /// </summary>
    public static int? MiniSectorIdeal(IReadOnlyCollection<LapTrace> traces, int minis = Dominance.DefaultMiniSectors)
    {
        if (traces.Count == 0) return null;
        double sum = 0;
        for (int k = 0; k < minis; k++)
        {
            float a = (float)k / minis, b = (float)(k + 1) / minis;
            sum += traces.Min(t => t.TimeAt(b) - t.TimeAt(a));
        }
        return (int)Math.Round(sum);
    }
}
