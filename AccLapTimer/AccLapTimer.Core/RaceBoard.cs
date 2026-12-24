namespace AccLapTimer.Core;

/// <summary>표 한 줄. Lap: +1 = 나보다 한 바퀴 앞선 차, -1 = 한 바퀴 뒤진 차. Jump = 바로 위 줄과 순위가 이어지지 않음.</summary>
public sealed record OvRow(int Pos, string Name, string Car, int? LapMs, string Gap, float? Trend = null, bool TrendGood = false,
    int Lap = 0, bool Pit = false, bool Me = false, bool Jump = false)
{
    public static readonly OvRow Blank = new(0, "", "", null, "");
}

/// <summary>오버레이에 그릴 한 순간의 내용. 빈 표는 그리지 않는다.</summary>
public sealed record OverlayView(OvRow[] Rel, OvRow[] Std, string RelNote = "", string StdNote = "")
{
    public static readonly OverlayView None = new([], []);
}

/// <summary>
/// 앞뒤 차 간격과 순위표 계산. 게임은 초 단위 간격을 주지 않으므로 차마다 "어디를 언제 지났는지"를 적어 두고,
/// 앞차가 어떤 지점을 지난 시각과 뒤차가 그 지점에 온 시각의 차이를 간격으로 쓴다.
/// 받는 쪽(통신 스레드)과 그리는 쪽(화면 스레드)이 함께 쓰므로 잠근다.
/// </summary>
public sealed class RaceBoard
{
    private const double StaleSec = 5;             // 이만큼 소식이 없는 차는 뺀다 (나간 차)
    private const double StandingSec = 60;         // 레이스에서 피트에 이만큼 서 있으면 간격표에서 뺀다 (기권)
    private const double FreezeSec = 0.35;         // 아무 차도 안 움직이면 게임이 멈춘 것
    private const int TrendSteps = 20;             // 간격 변화는 내 위치로 한 바퀴를 20칸으로 나눠 잰다

    private sealed class Car
    {
        public required BcCar C;
        public double At, SeenWall;                // 마지막 소식 (게임 시계, 실제 시계)
        public double U;                           // 달린 바퀴 수 (소수점 포함, 출발선에서 끊기지 않는다)
        public double OffSince = -1;
        public bool Grid;                          // 출발선 뒤에서 출발을 기다림
        public double StoppedAt = -1, LineAt = -1, FinishAt = -1;
        public int FinishLaps;
        public readonly List<(double U, double T)> Path = [];
        public readonly double[] Gaps = Fill(new double[TrendSteps + 1]);   // 최근 한 바퀴의 간격
        public int Step = int.MinValue;

        public void Clear() { Path.Clear(); Fill(Gaps); Step = int.MinValue; }
        private static double[] Fill(double[] a) { Array.Fill(a, double.NaN); return a; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<int, Car> _cars = [];
    private readonly Dictionary<int, BcEntry> _entries = [];
    private readonly HashSet<int> _recheck = [];   // 새로 나타난 차: 나간 사람의 번호를 다른 사람이 이어받았을 수 있어 명단을 다시 받는다
    private BcSession? _session;
    private double _moveWall = double.NaN, _frozen, _overWall = -1, _lastWall;

    public void Reset() { lock (_lock) { _cars.Clear(); _session = null; _moveWall = double.NaN; _overWall = -1; } }

    public void OnEntry(BcEntry e) { lock (_lock) { _entries[e.Id] = e; _recheck.Remove(e.Id); } }

    public void OnSession(BcSession s, double wall)
    {
        lock (_lock)
        {
            if (_session is { } o && (o.Event, o.Index, o.Type) != (s.Event, s.Index, s.Type)) { _cars.Clear(); _overWall = -1; }
            if (s.Phase >= 6 && _overWall < 0)
            {
                _overWall = wall;
                // 1위가 결승선을 지난 직후에 세션 상태가 바뀐다: 방금 지난 차는 그때 끝낸 것으로 본다
                foreach (var k in _cars.Values.Where(k => k.LineAt >= wall - 2)) (k.FinishAt, k.FinishLaps) = (k.LineAt, k.C.Laps);
            }
            else if (s.Phase < 6) _overWall = -1;
            _session = s;
        }
    }

    // 일시정지 동안 시간이 흐르면 간격이 늘어나 보인다. 온라인에서는 일시정지 화면에서도 차들이 달리므로, 차가 움직이는지로 판단한다.
    private double Clock(double wall) => (wall - _moveWall > FreezeSec ? _moveWall : wall) - _frozen;

    /// <returns>참가 명단에서 이름을 아는 차인지 (false면 명단을 다시 받아야 한다)</returns>
    public bool OnCar(BcCar c, double wall)
    {
        lock (_lock)
        {
            _lastWall = wall;
            bool started = _session == null || _session.Phase >= 5, race = _session?.Race == true;
            if (double.IsNaN(_moveWall)) _moveWall = wall;
            if (!_cars.TryGetValue(c.Id, out var k))
            {
                _cars[c.Id] = k = new Car { C = c, At = Clock(wall), SeenWall = wall };
                k.Grid = race && !started;
                _recheck.Add(c.Id);
                k.U = Total(k, c);
            }
            else
            {
                double d = c.Spline - k.C.Spline, dt = wall - k.SeenWall;
                if (d < -0.5) d += 1; else if (d > 0.5) d -= 1;
                if (dt > StaleSec) _recheck.Add(c.Id);
                if (Math.Abs(d) > 1e-6)
                {
                    if (wall - _moveWall > FreezeSec) _frozen += wall - _moveWall - 0.1;
                    _moveWall = wall;
                }
                if (race && !started) k.Grid = true;
                else if (k.Grid && c.Spline < 0.5) k.Grid = false;
                if (c.Laps < k.C.Laps) { k.FinishAt = k.LineAt = -1; k.Clear(); k.U = Total(k, c); }          // 세션을 다시 시작함
                else if (Math.Abs(d) > 0.05 + dt * 0.04) { k.Clear(); k.U = Total(k, c); }      // 순간 이동 (차고로)
                else k.U += d;
                if (c.Laps > k.C.Laps)
                {
                    k.LineAt = wall;
                    if (_overWall >= 0 && k.FinishAt < 0) { k.FinishAt = wall; k.FinishLaps = c.Laps; }
                }
                k.C = c; k.SeenWall = wall; k.At = Clock(wall);
                // 게임이 센 바퀴 수와 맞춘다. 출발선에서는 둘이 잠깐 어긋나므로 계속 다를 때만.
                double off = Math.Round(Total(k, c) - k.U);
                if (off == 0) k.OffSince = -1;
                else if (k.OffSince < 0) k.OffSince = wall;
                else if (wall - k.OffSince > 1.5) { Shift(k, off); k.OffSince = -1; }
            }
            if (c.Kmh > 3) k.StoppedAt = -1; else if (k.StoppedAt < 0) k.StoppedAt = wall;
            var p = k.Path;
            if (p.Count == 0 || k.U > p[^1].U + 0.0004)
            {
                p.Add((k.U, k.At));
                if (p.Count > 400 && p[p.Count / 4].U < k.U - 1.05) p.RemoveRange(0, p.Count / 4);
            }
            return !_recheck.Contains(c.Id) && _entries.TryGetValue(c.Id, out var e) && e.Names.Length == c.DriverCount;
        }
    }

    private static double Total(Car k, BcCar c) => c.Laps + c.Spline - (k.Grid && c.Spline > 0.5 ? 1 : 0);

    private static void Shift(Car k, double off)
    {
        k.U += off;
        for (int i = 0; i < k.Path.Count; i++) k.Path[i] = (k.Path[i].U + off, k.Path[i].T);
    }

    /// <summary>그 차가 u 지점을 지난 시각. 적어 둔 범위 밖이면 null.</summary>
    private static double? PassedAt(Car k, double u)
    {
        var p = k.Path;
        if (p.Count == 0 || u < p[0].U) return null;
        if (u >= p[^1].U) return p[^1].T;
        int lo = 0, hi = p.Count - 1;
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (p[m].U <= u) lo = m; else hi = m; }
        var (a, b) = (p[lo], p[hi]);
        return a.T + (b.T - a.T) * (u - a.U) / (b.U - a.U);
    }

    /// <summary>앞차 a와 뒤차 b의 간격(초). 앞차가 dist(바퀴)만큼 앞에 있다.</summary>
    private static double? Seconds(Car a, Car b, double dist, double? lapSec)
    {
        if (PassedAt(a, a.U - dist) is double t) return Math.Max(0, b.At - t);
        return lapSec * dist;                     // 방금 연결해 기록이 없으면 랩타임으로 어림한다
    }

    /// <param name="myId">내 차 번호 (공유 메모리의 playerCarID). 없으면 게임이 비추는 차.</param>
    /// <param name="n">앞뒤로 보일 차 수</param>
    public OverlayView View(int myId, int n, string leftNote = "")
    {
        lock (_lock)
        {
            var live = _cars.Values.Where(k => _lastWall - k.SeenWall < StaleSec).ToList();
            var me = live.FirstOrDefault(k => k.C.Id == myId) ?? live.FirstOrDefault(k => k.C.Id == _session?.Focused);
            if (me == null || live.Count < 2) return OverlayView.None;
            bool race = _session?.Race == true, running = _session == null || _session.Phase >= 5;
            double? lapSec = (me.C.LastMs ?? me.C.BestMs ?? live.Min(k => k.C.BestMs) ?? live.Min(k => k.C.LastMs)) / 1000.0;

            // ---- 앞뒤 차 ----
            var near = new List<(Car K, double D, double? Gap, int Lap)>();
            foreach (var k in live)
            {
                if (k == me) continue;
                if (k.C.Location == 2 && k.StoppedAt >= 0 && _lastWall - k.StoppedAt >= (race ? StandingSec : 0)) continue;   // 차고에 서 있는 차
                double diff = k.U - me.U, d = diff - Math.Round(diff);      // + = 내 앞, 반 바퀴까지
                double? gap = d >= 0 ? Seconds(k, me, d, lapSec) : Seconds(me, k, -d, lapSec);
                near.Add((k, d, gap, race && running ? (int)Math.Round(diff - d) : 0));
                Track(k, me, d, gap);
            }
            OvRow Rel((Car K, double D, double? Gap, int Lap) x)
            {
                bool ahead = x.D >= 0;
                float? tr = InPit(x.K) || InPit(me) ? null : Trend(x.K, ahead);
                return new(x.K.C.Position, NameOf(x.K), Brand(x.K), x.K.C.LastMs, x.Gap is double g ? Sec(ahead ? -g : g, ahead) : "", tr,
                    tr is float v && (ahead ? v < 0 : v > 0), Math.Sign(x.Lap), InPit(x.K));
            }
            var up = near.Where(x => x.D >= 0).OrderBy(x => x.D).Take(n).Reverse().Select(Rel).ToList();
            var dn = near.Where(x => x.D < 0).OrderByDescending(x => x.D).Take(n).Select(Rel).ToList();
            // 차가 모자라도 내 줄이 늘 가운데 있게 빈 줄을 채운다 (표가 위아래로 움직이면 읽기 어렵다)
            int side = Math.Min(n, live.Count - 1);
            var mine = new OvRow(me.C.Position, "나", Brand(me), me.C.LastMs, "", Me: true, Pit: InPit(me));
            OvRow[] rel = [.. Enumerable.Repeat(OvRow.Blank, side - up.Count), .. up, mine, .. dn, .. Enumerable.Repeat(OvRow.Blank, side - dn.Count)];

            // ---- 순위표 ----
            var order = live.Where(k => k.C.Position > 0).OrderBy(k => k.C.Position).ToList();
            var std = new List<OvRow>();
            if (order.Count > 0)
            {
                var lead = order[0];
                int at = order.IndexOf(me), prev = -1;
                for (int i = 0; i < order.Count; i++)
                {
                    if (i >= 3 && (at < 0 || Math.Abs(i - at) > n)) continue;
                    var k = order[i];
                    string gap = i == 0 ? "" : race ? running ? RaceGap(lead, k, lapSec) : ""
                        : k.C.BestMs is int b && lead.C.BestMs is int l ? "+" + ((b - l) / 1000.0).ToString("0.000", Inv) : "";
                    std.Add(new(k.C.Position, k == me ? "나" : NameOf(k), Brand(k), race ? k.C.LastMs : k.C.BestMs, gap,
                        Pit: InPit(k), Me: k == me, Jump: prev >= 0 && i > prev + 1));
                    prev = i;
                }
            }
            return new OverlayView(rel, [.. std], me.C.Position > 0 ? $"{me.C.Position}위 / {live.Count}" : "", leftNote);
        }
    }

    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    private static bool InPit(Car k) => k.C.Location is 2 or 3 or 4;
    private static string Sec(double s, bool ahead) => (ahead ? "−" : "+") + Math.Abs(s).ToString("0.0", Inv);

    private string RaceGap(Car lead, Car k, double? lapSec)
    {
        // 끝난 뒤에는 결승선을 지난 시각의 차이
        if (lead.FinishAt >= 0 && k.FinishAt >= 0)
            return k.FinishLaps < lead.FinishLaps ? $"+{lead.FinishLaps - k.FinishLaps}랩" : Sec(Math.Max(0, k.FinishAt - lead.FinishAt), false);
        double d = lead.U - k.U;
        if (d >= 1) return $"+{(int)d}랩";
        return Seconds(lead, k, Math.Max(0, d), lapSec) is double s ? Sec(s, false) : "";
    }

    private string NameOf(Car k)
    {
        if (!_entries.TryGetValue(k.C.Id, out var e)) return "#" + k.C.Id;
        string n = k.C.Driver < e.Names.Length ? e.Names[k.C.Driver] : "";
        return n.Length > 0 ? n : e.Team.Length > 0 ? e.Team : "#" + e.Number;
    }

    private string Brand(Car k) => _entries.TryGetValue(k.C.Id, out var e) ? CarModel(e.Model) : "";

    // ---- 간격 변화 ----

    /// <summary>내가 1/20바퀴를 지날 때마다 그 차와의 간격(앞이면 음수)을 적는다.</summary>
    private static void Track(Car k, Car me, double d, double? gap)
    {
        if (InPit(k) || InPit(me) || gap is not double g) { Array.Fill(k.Gaps, double.NaN); k.Step = int.MinValue; return; }
        int step = (int)Math.Floor(me.U * TrendSteps);
        if (step == k.Step) return;
        int by = k.Step == int.MinValue ? k.Gaps.Length : Math.Clamp(step - k.Step, 0, k.Gaps.Length);
        if (by == 0) { k.Step = step; return; }
        for (int i = 0; i < k.Gaps.Length; i++) k.Gaps[i] = i + by < k.Gaps.Length ? k.Gaps[i + by] : double.NaN;
        k.Gaps[^1] = d >= 0 ? -g : g;
        k.Step = step;
    }

    /// <summary>한 바퀴 전과 비교한 간격 변화(초). 음수 = 줄어드는 중. 그사이 앞뒤가 바뀌었으면 없음.</summary>
    private static float? Trend(Car k, bool ahead)
    {
        double a = k.Gaps[0], b = k.Gaps[^1];
        if (double.IsNaN(a) || double.IsNaN(b) || a <= 0 != ahead || b <= 0 != ahead || k.Gaps.Any(double.IsNaN)) return null;
        return (float)(Math.Abs(b) - Math.Abs(a));
    }

    /// <summary>차 번호표 → 공유 메모리의 차 이름 앞부분 (색을 고르는 데만 쓴다).</summary>
    public static string CarModel(int m) => m switch
    {
        0 or 9 or 23 or 28 or 34 or 61 or 85 or 86 => "porsche",
        1 or 25 or 60 or 84 => "mercedes",
        2 or 24 or 26 or 32 => "ferrari",
        3 or 19 or 31 or 52 or 80 => "audi",
        4 or 13 or 16 or 18 or 29 or 33 => "lamborghini",
        5 or 22 or 35 or 59 => "mclaren",
        6 or 10 => "nissan",
        7 or 27 or 30 or 53 => "bmw",
        8 or 11 => "bentley",
        12 or 20 or 51 => "amr",
        15 => "lexus", 17 or 21 => "honda", 36 => "ford", 50 => "alpine", 55 => "chevrolet", 57 or 82 => "ktm", 58 or 83 => "maserati",
        _ => "",
    };

    /// <summary>자리 맞추기용 예시 (이름과 숫자는 지어낸 것).</summary>
    public static OverlayView Demo(int n)
    {
        (string N, int M, double G, int Last, float T, int Lap, bool Pit)[] a = [
            ("M. Rossi", 32, 0, 107900, 0, 0, false), ("L. Becker", 25, 1.9, 108000, 0, 0, false), ("T. Moreau", 30, 4.5, 108100, 0, 0, false),
            ("J. Park", 33, 11.2, 108300, .1f, 0, false), ("A. Costa", 35, 15.0, 108400, .1f, 0, false), ("R. Haas", 34, 17.2, 108200, .2f, 0, false),
            ("P. Silva", 31, 18.6, 108700, -.3f, 0, false), ("나", 32, 19.9, 108400, 0, 0, false), ("K. Wells", 36, 20.4, 108100, -.3f, 0, false),
            ("D. Novak", 20, 22.8, 108600, .2f, 0, false), ("S. Tanaka", 21, 25.1, 108700, 0, 0, true), ("B. Iver", 8, 31.4, 108800, .4f, 0, false),
            ("G. Lind", 15, 38.2, 108900, .5f, 0, false)];
        const int me = 7;
        OvRow R(int i) => new(i + 1, a[i].N, CarModel(a[i].M), a[i].Last, i == me ? "" : Sec(a[i].G - a[me].G, i < me),
            i == me || a[i].Pit ? null : a[i].T, i < me ? a[i].T < 0 : a[i].T > 0, 0, a[i].Pit, i == me);
        var rel = Enumerable.Range(me - n, 2 * n + 1).Select(R).ToList();
        rel[n - 1] = new(15, "H. Choi", "ferrari", 110400, "−0.9", -2f, true, -1);        // 한 바퀴 뒤진 차
        var std = Enumerable.Range(0, a.Length).Where(i => i < 3 || Math.Abs(i - me) <= n)
            .Select(i => new OvRow(i + 1, a[i].N, CarModel(a[i].M), a[i].Last, i == 0 ? "" : Sec(a[i].G, false), Pit: a[i].Pit, Me: i == me, Jump: i > 2 && i == me - n && i > 3));
        return new OverlayView([.. rel], [.. std], "8위 / 16", "23:59");
    }
}
