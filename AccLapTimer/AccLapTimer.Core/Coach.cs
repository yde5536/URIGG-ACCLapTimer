namespace AccLapTimer.Core;

/// <summary>코너 하나에서 잃은 시간과 그 까닭 (많아야 둘).</summary>
public sealed record CornerLoss(int Corner, bool Left, float LostMs, IReadOnlyList<string> Reasons);

/// <summary>한 세션에서 코너 하나의 꾸준함. 시간은 그 코너 구간(제동 시작 앞 ~ 탈출)을 지나는 데 걸린 시간.</summary>
public sealed record CornerSpread(int Corner, bool Left, int Laps, float BestMs, float MeanMs, float SdMs, double? BrakeSdM, float MinSpeedSd);

/// <summary>베스트 랩이 코너 하나에서 "내가 낸 적 있는 그 코너 최고"보다 느린 만큼.</summary>
public sealed record CornerGain(int Corner, bool Left, float BestLapMs, float BestMs, float GainMs, long FromLapId);

/// <summary>
/// 코너 하나(시케인처럼 바로 이어진 코너는 묶어서 하나)에서 랩이 무효가 된 횟수와 까닭. Corners가 비면 코너 구간 밖.
/// Where = 어디쯤에서, Traced = 그중 주행 기록이 있어 비교한 랩 수, Reasons = 유효 랩과 다르게 되풀이된 것 (많아야 둘).
/// </summary>
public sealed record CornerOff(IReadOnlyList<int> Corners, int Count, int Aborted, string Where, int Traced, IReadOnlyList<string> Reasons);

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

    private const double ChainM = 40;        // 코너 사이가 이보다 짧으면(시케인) 한 덩어리로 본다: 앞 코너의 실수가 뒤 코너에서 드러난다
    private const double BrakeLookM = 300;   // 브레이크는 코너 앞 이만큼부터 찾는다 (긴 직선 끝에서는 150m보다 먼저 밟는다)
    public const int MinOffLaps = 3, MinValidLaps = 5;   // 이보다 적으면 우연과 구분할 수 없어 까닭을 내지 않는다

    /// <summary>
    /// 코너마다 랩이 무효가 된 횟수와, 무효 랩이 유효 랩과 무엇이 달랐는지. 많은 순으로.
    /// 무효가 되기 "전"까지의 주행만 본다: 벗어난 뒤에는 속도를 잃거나 미끄러져 까닭이 아니라 결과가 섞인다.
    /// 무효 랩 셋 중 둘 이상(적어도 3랩)에서 같은 쪽으로 되풀이되고, 유효 랩끼리의 흔들림에 견줘도 큰 차이만 까닭으로 적는다.
    /// </summary>
    public static List<CornerOff> WhyOff(IReadOnlyList<(float Position, bool Aborted, LapTrace? Trace)> offs,
        IReadOnlyList<LapTrace> valid, IReadOnlyList<CornerDiff> ranges, LapTrace shape)
    {
        int n = shape.Points;
        double step = Corners.LengthM(shape) / n;
        var good = valid.Where(t => t.Points == n).ToList();
        var chains = new List<List<CornerDiff>>();
        foreach (var r in ranges)
            if (chains.Count > 0 && (r.Corner.Start - chains[^1][^1].Corner.End) * step < ChainM) chains[^1].Add(r); else chains.Add([r]);
        var list = new List<CornerOff>();
        foreach (var g in offs.GroupBy(o => CornerAt(o.Position, ranges, n) is int k ? chains.First(c => c.Any(r => r.Corner.Number == k)) : null))
        {
            int aborted = g.Count(o => o.Aborted);
            var laps = g.Where(o => o.Trace?.Points == n).Select(o => (Off: Math.Clamp((int)Math.Round(o.Position * n), 0, n - 1), T: o.Trace!))
                .Where(l => l.Off <= l.T.Covered).ToList();   // 다시 시작한 랩은 벗어난 곳까지 기록이 있어야 비교한다
            if (g.Key is not { } chain) { list.Add(new CornerOff([], g.Count(), aborted, "", laps.Count, [])); continue; }
            double mid = Median(g.Select(o => (double)o.Position * n)), past = (mid - chain[0].Corner.Apex) * step;
            string where = chain.Count > 1 ? $"{chain.MinBy(r => Math.Abs(r.Corner.Apex - mid))!.Corner.Number}번 코너 근처" : past < -10 ? "들어가면서" : past > 10 ? "나오면서" : "코너 가운데";
            list.Add(new CornerOff([.. chain.Select(r => r.Corner.Number)], g.Count(), aborted, where, laps.Count,
                laps.Count >= MinOffLaps && good.Count >= MinValidLaps ? OffReasons(laps, good, chain[0], chain[^1], ranges, step) : []));
        }
        return [.. list.OrderByDescending(c => c.Count).ThenBy(c => c.Corners.FirstOrDefault(int.MaxValue))];
    }

    private static List<string> OffReasons(List<(int Off, LapTrace T)> laps, List<LapTrace> good, CornerDiff r, CornerDiff last, IReadOnlyList<CornerDiff> ranges, double step)
    {
        var found = new List<(double Score, string Text)>();
        // diffs = 무효 랩마다 유효 랩 가운데값과의 차이 (위험한 쪽이 +)
        void Check(List<double> diffs, double sd, double min, Func<double, string> text)
        {
            if (diffs.Count < MinOffLaps) return;
            double m = Median(diffs);
            int same = diffs.Count(d => d > 0);
            if (m >= Math.Max(min, sd / 2) && same >= MinOffLaps && same * 3 >= laps.Count * 2) found.Add((m / Math.Max(sd, min), text(m)));
        }

        // 브레이크 시점. 구간에 들어올 때 이미 밟고 있으면(앞 코너에서 이어짐) 이 코너의 시점이 아니다
        int before = ranges.LastOrDefault(x => x.Corner.End < r.Corner.Start)?.Corner.End ?? 0;
        int look = Math.Min(r.From, Math.Max((before + r.Corner.Start) / 2, r.Corner.Start - (int)(BrakeLookM / step)));
        double? Brake(LapTrace t) => t.Brake[look] >= CornerCompare.BrakeOn ? null : CornerCompare.BrakeStart(t, look, r.Corner.Apex);
        var vb = good.Select(Brake).OfType<double>().ToList();
        if (vb.Count >= MinValidLaps && vb.Count * 2 > good.Count)
        {
            double mid = Median(vb);
            // 벗어난 뒤에 밟은 브레이크는 까닭이 아니라 결과라서, 벗어난 곳까지 늦은 만큼만 센다
            Check(laps.Select(l => Brake(l.T) is double b ? Math.Min(b, l.Off) : (double?)null).OfType<double>().Select(b => (b - mid) * step).ToList(), Sd(vb) * step, 5, m => $"브레이크 {m:0}m 늦음");
        }

        // 무효가 되기 전까지 가장 느렸던 속도: 같은 구간의 유효 랩과 비교
        static double Slowest(LapTrace t, int a, int b) { float v = float.MaxValue; for (int i = a; i <= b; i++) v = Math.Min(v, t.Speed[i]); return v; }
        int end = (int)Median(laps.Select(l => (double)l.Off));
        var speed = laps.Select(l => Slowest(l.T, Math.Min(r.From, l.Off), l.Off) - Median(good.Select(t => Slowest(t, Math.Min(r.From, l.Off), l.Off)))).ToList();
        Check(speed, Sd(good.Select(t => Slowest(t, Math.Min(r.From, end), end)).ToList()), 3,
            m => r != last ? $"속도 {m:0} km/h 높음" : end >= r.Corner.Apex ? $"코너 최저 속도 {m:0} km/h 높음" : $"들어갈 때 속도 {m:0} km/h 높음");

        // 풀 스로틀 시점 (마지막 코너의 가장 느린 지점을 지나 무효가 된 랩만)
        var vg = good.Select(t => FullThrottle(t, last)).OfType<int>().Select(i => (double)i).ToList();
        if (vg.Count >= MinValidLaps && vg.Count * 2 > good.Count)
        {
            double mid = Median(vg);
            Check(laps.Where(l => FullThrottle(l.T, last) is int f && f <= l.Off).Select(l => (mid - FullThrottle(l.T, last)!.Value) * step).ToList(), Sd(vg) * step, 8,
                m => $"풀 스로틀 {m:0}m 일찍");
        }
        return found.OrderByDescending(f => f.Score).Take(2).Select(f => f.Text).ToList();
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.Order().ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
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
