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

/// <summary>
/// 코너 하나에서 두 랩 비교. 시간 차이는 음수면 랩 A가 빠름.
/// BrakeLaterM: 양수면 랩 A가 그만큼 늦게 브레이크를 밟음 (둘 중 하나라도 안 밟았으면 null).
/// </summary>
public sealed record CornerDiff(Corner Corner, int From, int To, float MinSpeedA, float MinSpeedB, float DeltaMs, double? BrakeLaterM);

public static class CornerCompare
{
    private const double EntryM = 150;     // 코너가 휘기 시작하기 전 이만큼은 그 코너(제동 구간)로 친다
    private const double ExitM = 80;       // 코너가 끝난 뒤 이만큼은 그 코너(탈출 가속)로 친다
    private const float BrakeOn = 0.2f;

    /// <summary>
    /// 코너마다 두 랩의 최저 속도·브레이크 시작 지점·걸린 시간을 비교한다.
    /// 구간은 코너 앞 제동 구간부터 탈출까지이며, 이웃 코너와는 가운데에서 나눠 겹치지 않게 한다.
    /// </summary>
    public static List<CornerDiff> Compare(LapTrace a, LapTrace b, IReadOnlyList<Corner> corners)
    {
        var list = new List<CornerDiff>();
        int n = a.Points;
        double step = Corners.LengthM(a) / n;
        if (step <= 0 || b.Points != n) return list;
        int entry = (int)Math.Round(EntryM / step), exit = (int)Math.Round(ExitM / step);
        float T(LapTrace t, int i) => i >= n ? t.LapTimeMs : t.Time[i];

        for (int c = 0; c < corners.Count; c++)
        {
            var k = corners[c];
            int lo = c > 0 ? (corners[c - 1].End + k.Start) / 2 : 0;
            int hi = c + 1 < corners.Count ? (k.End + corners[c + 1].Start) / 2 : n;
            int from = Math.Max(lo, k.Start - entry), to = Math.Min(hi, k.End + exit);
            if (to <= from) continue;

            float minA = float.MaxValue, minB = float.MaxValue;
            for (int i = k.Start; i <= k.End; i++) { minA = Math.Min(minA, a.Speed[i]); minB = Math.Min(minB, b.Speed[i]); }
            float delta = (T(a, to) - T(a, from)) - (T(b, to) - T(b, from));

            double? ba = BrakeStart(a, from, k.Apex), bb = BrakeStart(b, from, k.Apex);
            double? later = ba is double x && bb is double y ? (x - y) * step : null;
            list.Add(new CornerDiff(k, from, to, minA, minB, delta, later));
        }
        return list;
    }

    /// <summary>
    /// 구간 안에서 처음 브레이크를 밟은 위치 (칸 번호, 칸 사이는 보간한 소수). 밟지 않았으면 null.
    /// 칸 간격이 몇 m라 그대로 쓰면 차이가 칸 단위(약 6m)로만 나와서 보간한다.
    /// </summary>
    internal static double? BrakeStart(LapTrace t, int from, int apex)
    {
        for (int i = from; i <= apex && i < t.Points; i++)
        {
            if (t.Brake[i] < BrakeOn) continue;
            if (i == from || t.Brake[i] <= t.Brake[i - 1]) return i;
            return i - 1 + (BrakeOn - t.Brake[i - 1]) / (t.Brake[i] - t.Brake[i - 1]);
        }
        return null;
    }
}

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

public static class Format
{
    /// <summary>랩 상태 글: 유효, 무효 (트랙 이탈), 피트 랩 등.</summary>
    public static string LapStatus(LapRow l) =>
        !l.IsValid ? (l.IsPit ? "무효 · 피트" : "무효 (트랙 이탈)") : l.IsPit ? (l.LapNumber <= 1 ? "피트 아웃 랩" : "피트 랩") : "유효";

    /// <summary>밀리초를 m:ss.mmm (1분 미만은 ss.mmm) 형식으로.</summary>
    public static string Lap(double? ms)
    {
        if (ms == null) return "—";
        long v = (long)Math.Round(ms.Value);
        string sign = v < 0 ? "−" : "";
        v = Math.Abs(v);
        long m = v / 60000, s = v % 60000 / 1000, milli = v % 1000;
        return m > 0 ? $"{sign}{m}:{s:00}.{milli:000}" : $"{sign}{s}.{milli:000}";
    }

    /// <summary>
    /// 언제인지 알아보기 쉽게: "오늘 오후 3:20", "어제 오전 9:05", "3일 전 (목) 오후 8:10", "11월 2일 오후 2:00", 다른 해면 "2025년 11월 2일 …".
    /// </summary>
    public static string When(DateTime t, DateTime now)
    {
        int h = t.Hour % 12 == 0 ? 12 : t.Hour % 12;
        string time = $"{(t.Hour < 12 ? "오전" : "오후")} {h}:{t.Minute:00}";
        int days = (now.Date - t.Date).Days;
        string day = days switch
        {
            0 => "오늘",
            1 => "어제",
            >= 2 and < 7 => $"{days}일 전 ({"일월화수목금토"[(int)t.DayOfWeek]})",
            _ when t.Year == now.Year => $"{t.Month}월 {t.Day}일",
            _ => $"{t.Year}년 {t.Month}월 {t.Day}일",
        };
        return $"{day} {time}";
    }

    /// <summary>차이 표시: +0.079 / −0.214.</summary>
    public static string Delta(double ms) => (ms < 0 ? "−" : "+") + (Math.Abs(ms) / 1000).ToString("0.000");

    /// <summary>ACC 내부 서킷 이름을 보기 좋게. 모르는 이름은 첫 글자만 대문자로.</summary>
    public static string Track(string id) => id switch
    {
        "monza" => "Monza", "spa" => "Spa-Francorchamps", "nurburgring" => "Nürburgring", "nurburgring_24h" => "Nürburgring 24h",
        "silverstone" => "Silverstone", "brands_hatch" => "Brands Hatch", "barcelona" => "Barcelona", "hungaroring" => "Hungaroring",
        "misano" => "Misano", "paul_ricard" => "Paul Ricard", "zandvoort" => "Zandvoort", "zolder" => "Zolder",
        "imola" => "Imola", "kyalami" => "Kyalami", "laguna_seca" => "Laguna Seca", "mount_panorama" => "Mount Panorama",
        "suzuka" => "Suzuka", "oulton_park" => "Oulton Park", "donington" => "Donington", "snetterton" => "Snetterton",
        "cota" => "COTA", "indianapolis" => "Indianapolis", "watkins_glen" => "Watkins Glen", "valencia" => "Valencia",
        "red_bull_ring" => "Red Bull Ring", "nordschleife" => "Nordschleife",
        _ => id.Length > 0 ? char.ToUpper(id[0]) + id[1..].Replace('_', ' ') : id,
    };

    /// <summary>서킷 정식 명칭과 나라 (트랙 지도 머리글용). 모르는 서킷은 null.</summary>
    public static (string Official, string Country)? Circuit(string id) => id switch
    {
        "monza" => ("Autodromo Nazionale Monza", "이탈리아"),
        "spa" => ("Circuit de Spa-Francorchamps", "벨기에"),
        "nurburgring" => ("Nürburgring GP-Strecke", "독일"),
        "nurburgring_24h" => ("Nürburgring 24h (GP-Strecke + Nordschleife)", "독일"),
        "nordschleife" => ("Nürburgring Nordschleife", "독일"),
        "silverstone" => ("Silverstone Circuit", "영국"),
        "brands_hatch" => ("Brands Hatch Circuit", "영국"),
        "oulton_park" => ("Oulton Park Circuit", "영국"),
        "donington" => ("Donington Park", "영국"),
        "snetterton" => ("Snetterton Circuit", "영국"),
        "barcelona" => ("Circuit de Barcelona-Catalunya", "스페인"),
        "valencia" => ("Circuit Ricardo Tormo", "스페인"),
        "hungaroring" => ("Hungaroring", "헝가리"),
        "misano" => ("Misano World Circuit Marco Simoncelli", "이탈리아"),
        "imola" => ("Autodromo Internazionale Enzo e Dino Ferrari", "이탈리아"),
        "paul_ricard" => ("Circuit Paul Ricard", "프랑스"),
        "zandvoort" => ("Circuit Zandvoort", "네덜란드"),
        "zolder" => ("Circuit Zolder", "벨기에"),
        "kyalami" => ("Kyalami Grand Prix Circuit", "남아프리카공화국"),
        "laguna_seca" => ("WeatherTech Raceway Laguna Seca", "미국"),
        "cota" => ("Circuit of the Americas", "미국"),
        "indianapolis" => ("Indianapolis Motor Speedway", "미국"),
        "watkins_glen" => ("Watkins Glen International", "미국"),
        "mount_panorama" => ("Mount Panorama Circuit", "호주"),
        "suzuka" => ("Suzuka International Racing Course", "일본"),
        "red_bull_ring" => ("Red Bull Ring", "오스트리아"),
        _ => null,
    };

    public static string Session(string s) => s switch
    {
        "PRACTICE" => "연습", "QUALIFY" => "예선", "RACE" => "레이스", "HOTLAP" => "핫랩", "TIME_ATTACK" => "타임어택",
        "HOTSTINT" => "핫스틴트", "HOTLAP_SUPERPOLE" => "슈퍼폴", _ => s,
    };

    public static string Tyre(string t) => t switch { "dry_compound" => "드라이", "wet_compound" => "웻", "" => "—", _ => t };
}
