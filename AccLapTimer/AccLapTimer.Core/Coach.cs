namespace AccLapTimer.Core;

/// <summary>코너 하나에서 잃은 시간과 그 까닭 (많아야 둘).</summary>
public sealed record CornerLoss(int Corner, bool Left, float LostMs, IReadOnlyList<string> Reasons);

/// <summary>한 세션에서 코너 하나의 꾸준함. 시간은 그 코너 구간(제동 시작 앞 ~ 탈출)을 지나는 데 걸린 시간.</summary>
public sealed record CornerSpread(int Corner, bool Left, int Laps, float BestMs, float MeanMs, float SdMs, double? BrakeSdM, float MinSpeedSd);

/// <summary>베스트 랩이 코너 하나에서 "내가 낸 적 있는 그 코너 최고"보다 느린 만큼.</summary>
public sealed record CornerGain(int Corner, bool Left, float BestLapMs, float BestMs, float GainMs, long FromLapId);

/// <summary>
/// 핫랩 연습용 분석: 어디서 시간을 잃었는지와 그 까닭, 코너별 꾸준함, 코너별로 더 줄일 수 있는 시간.
/// 모든 주행 기록은 같은 위치 칸(LapTrace.Points)으로 맞춰져 있어 같은 칸끼리 바로 비교한다.
/// 코너 구간은 비교 탭의 코너별 비교와 같은 구간(CornerCompare)을 쓴다.
/// </summary>
public static class Coach
{
    private const float FullGas = 0.95f;

    private static float T(LapTrace t, int i) => i >= t.Points ? t.LapTimeMs : t.Time[i];

    /// <summary>
    /// 랩 a가 랩 b보다 시간을 잃은 코너를 많이 잃은 순으로. diffs는 CornerCompare.Compare(a, b, …) 결과.
    /// 까닭은 브레이크 시점, 최저 속도, 풀 스로틀 시점, 탈출 속도 차이 중 큰 것 둘.
    /// </summary>
    public static List<CornerLoss> WhereLost(LapTrace a, LapTrace b, IReadOnlyList<CornerDiff> diffs, int top = 3, float minMs = 10)
    {
        double step = Corners.LengthM(a) / a.Points;
        return diffs.Where(d => d.DeltaMs >= minMs).OrderByDescending(d => d.DeltaMs).Take(top)
            .Select(d => new CornerLoss(d.Corner.Number, d.Corner.Left, d.DeltaMs, Reasons(a, b, d, step))).ToList();
    }

    private static List<string> Reasons(LapTrace a, LapTrace b, CornerDiff d, double step)
    {
        var r = new List<(double Score, string Text)>();
        double dv = d.MinSpeedA - d.MinSpeedB;
        if (d.BrakeLaterM is double m)
        {
            if (m <= -5) r.Add((-m / 10, $"브레이크 {-m:0}m 일찍"));
            else if (m >= 5 && dv <= -2) r.Add((m / 10, $"브레이크 {m:0}m 늦게 들어가 코너 속도를 잃음"));
        }
        if (dv <= -2) r.Add((-dv / 2, $"최저 속도 {-dv:0} km/h 낮음"));
        if (FullThrottle(a, d) is int fa && FullThrottle(b, d) is int fb)
        {
            double late = (fa - fb) * step;
            if (late >= 5) r.Add((late / 10, $"풀 스로틀 {late:0}m 늦음"));
        }
        int e = Math.Min(a.Points - 1, d.To);
        double ex = a.Speed[e] - b.Speed[e];
        if (ex <= -3) r.Add((-ex / 3, $"탈출 속도 {-ex:0} km/h 낮음"));
        return r.OrderByDescending(v => v.Score).Take(2).Select(v => v.Text).ToList();
    }

    /// <summary>코너 가장 느린 지점부터 처음으로 스로틀을 끝까지 밟은 칸.</summary>
    private static int? FullThrottle(LapTrace t, CornerDiff d)
    {
        int end = Math.Min(t.Points - 1, d.To);
        for (int i = d.Corner.Apex; i <= end; i++) if (t.Gas[i] >= FullGas) return i;
        return null;
    }

    /// <summary>
    /// 여러 랩의 코너별 꾸준함. reference(보통 그중 가장 빠른 랩)로 코너를 찾는다.
    /// 랩이 2개 미만이면 빈 목록.
    /// </summary>
    public static List<CornerSpread> Consistency(IReadOnlyList<LapTrace> traces, LapTrace reference)
    {
        var list = new List<CornerSpread>();
        var use = traces.Where(t => t.Points == reference.Points).ToList();
        if (use.Count < 2) return list;
        var ranges = CornerCompare.Compare(reference, reference, Corners.Detect(reference));
        double step = Corners.LengthM(reference) / reference.Points;
        foreach (var r in ranges)
        {
            var times = use.Select(t => T(t, r.To) - T(t, r.From)).ToList();
            var mins = use.Select(t => { float m = float.MaxValue; for (int i = r.Corner.Start; i <= r.Corner.End; i++) m = Math.Min(m, t.Speed[i]); return m; }).ToList();
            var brakes = use.Select(t => CornerCompare.BrakeStart(t, r.From, r.Corner.Apex)).OfType<double>().Select(i => i * step).ToList();
            list.Add(new CornerSpread(r.Corner.Number, r.Corner.Left, use.Count, times.Min(), times.Average(), Sd(times),
                brakes.Count >= 2 ? Sd(brakes) : null, Sd(mins)));
        }
        return list;
    }

    /// <summary>
    /// 베스트 랩(best)이 코너마다 "모든 랩 중 그 코너 최고"보다 얼마나 느린지. 큰 순서로.
    /// 이미 한 번 해낸 적 있는 코너 주행이므로, 한 랩에 모으면 줄일 수 있는 시간이다.
    /// </summary>
    public static List<CornerGain> Potential(LapTrace best, IReadOnlyList<(long Id, LapTrace Trace)> all)
    {
        var list = new List<CornerGain>();
        var use = all.Where(x => x.Trace.Points == best.Points).ToList();
        if (use.Count == 0) return list;
        foreach (var r in CornerCompare.Compare(best, best, Corners.Detect(best)))
        {
            float mine = T(best, r.To) - T(best, r.From);
            var top = use.Select(x => (x.Id, Ms: T(x.Trace, r.To) - T(x.Trace, r.From))).MinBy(x => x.Ms);
            list.Add(new CornerGain(r.Corner.Number, r.Corner.Left, mine, top.Ms, Math.Max(0, mine - top.Ms), top.Id));
        }
        return list.OrderByDescending(g => g.GainMs).ToList();
    }

    /// <summary>
    /// 진행률(0~1) 위치가 어느 코너 구간인지 (코너 번호, 코너 구간 밖이면 null).
    /// 트랙 이탈 위치를 코너별로 셀 때 쓴다.
    /// </summary>
    public static int? CornerAt(float position, IReadOnlyList<CornerDiff> ranges, int points)
    {
        int i = (int)Math.Round(position * points);
        return ranges.FirstOrDefault(r => i >= r.From && i <= r.To)?.Corner.Number;
    }

    private static float Sd(IReadOnlyList<float> v)
    {
        if (v.Count < 2) return 0;
        double m = v.Average();
        return (float)Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }

    private static double Sd(IReadOnlyList<double> v)
    {
        double m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }
}
