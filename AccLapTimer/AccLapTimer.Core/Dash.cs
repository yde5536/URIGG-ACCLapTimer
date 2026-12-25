using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 대시보드 트랙 지도: 주행 기록 한 랩의 좌표를 가로로 눕힌 그림(가로 1000)으로 바꾼다.
/// 앱의 트랙 지도와 같은 방향에서 시작해, 세로로 길면 90도 돌려 가로 화면을 넓게 쓴다.
/// 차 위치도 같은 변환으로 옮겨 보낸다.
/// </summary>
public sealed class DashTrack
{
    public const double Width = 1000;
    private readonly bool _rotate;
    private readonly double _minU, _minV, _scale;

    public string Id { get; }
    public double Height { get; }
    public string Json { get; }

    private DashTrack(string id, LapTrace t)
    {
        Id = id;
        int n = t.Points;
        // 앱 지도와 같은 방향: 북쪽이 위, 화면 x = X, 화면 y = Z
        double w0 = t.X.Max() - t.X.Min(), h0 = t.Z.Max() - t.Z.Min();
        _rotate = h0 > w0;
        var raw = new (double U, double V)[n];
        for (int i = 0; i < n; i++) raw[i] = Raw(t.X[i], t.Z[i]);
        _minU = raw.Min(p => p.U); _minV = raw.Min(p => p.V);
        double spanU = raw.Max(p => p.U) - _minU, spanV = raw.Max(p => p.V) - _minV;
        _scale = Width / Math.Max(1e-6, spanU);
        Height = Math.Round(spanV * _scale, 1);

        var sb = new StringBuilder();
        for (int i = 0; i < n; i += 2)
        {
            var (u, v) = Map(t.X[i], t.Z[i]);
            sb.Append(i == 0 ? 'M' : 'L').Append(F(u)).Append(',').Append(F(v)).Append(' ');
        }
        sb.Append('Z');

        // 코너 번호: 크게 꺾이는 코너부터 놓고, 이미 놓은 번호와 너무 가까우면 숨긴다
        var corners = Corners.Detect(t);
        var shown = new List<(int N, double X, double Y)>();
        foreach (var c in corners.OrderByDescending(c => c.AngleDeg))
        {
            var (x, y) = Map(t.X[c.Apex], t.Z[c.Apex]);
            if (shown.Any(s => Math.Abs(s.X - x) + Math.Abs(s.Y - y) < 55)) continue;
            shown.Add((c.Number, Math.Round(x, 1), Math.Round(y, 1)));
        }

        // 출발선: 첫 점에서 진행 방향에 수직인 짧은 선
        var (sx, sy) = Map(t.X[0], t.Z[0]);
        var (ax, ay) = Map(t.X[Math.Min(3, n - 1)], t.Z[Math.Min(3, n - 1)]);
        double dx = ax - sx, dy = ay - sy, len = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
        double nx = -dy / len * 26, ny = dx / len * 26;

        var info = Format.Circuit(id);
        double km = Corners.LengthM(t) / 1000;
        Json = DashJson.S(new
        {
            id,
            name = Format.Track(id),
            official = info?.Official ?? "",
            facts = string.Join(" · ", new[] { info?.Country ?? "", km > 0.5 ? $"{km:0.00} km" : "", corners.Count > 0 ? $"코너 {corners.Count}개" : "" }
                .Where(s => s.Length > 0)),
            w = Width, h = Height, d = sb.ToString(),
            corners = shown.OrderBy(s => s.N).Select(s => new { n = s.N, x = s.X, y = s.Y }),
            start = new { x1 = R(sx - nx), y1 = R(sy - ny), x2 = R(sx + nx), y2 = R(sy + ny) },
        });
    }

    public static DashTrack? Build(string id, LapTrace? t) =>
        t == null || t.Points < 20 || Corners.LengthM(t) < 100 ? null : new DashTrack(id, t);

    private (double U, double V) Raw(double x, double z)
    {
        double u = x, v = z;
        return _rotate ? (-v, u) : (u, v);   // 세로로 길면 시계 방향으로 90도
    }

    /// <summary>게임 좌표 → 지도 좌표.</summary>
    public (double X, double Y) Map(double x, double z)
    {
        var (u, v) = Raw(x, z);
        return ((u - _minU) * _scale, (v - _minV) * _scale);
    }

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static double R(double v) => Math.Round(v, 1);
}

/// <summary>대시보드 한 프레임(JSON)을 만든다. 기록기의 상태·차 상태·타이밍 위젯 계산을 합친다.</summary>
public static class DashFrame
{
    public static string Build(LiveState s, AccTelemetry? t, TimingView? tv, DashTrack? track, OverlayView? race = null)
    {
        bool driving = s.State is GameState.Live or GameState.Pause && t != null;
        if (!driving)
            return DashJson.S(new
            {
                state = s.State switch { GameState.Waiting => "wait", GameState.Replay => "replay", _ => "menu" },
            });

        int? Ok(int ms) => ms > 0 && ms < AccLayout.InvalidTime ? ms : null;
        int? best = Ok(t!.BestMs), last = Ok(t.LastMs), est = Ok(t.EstimatedMs);

        // 델타: 위젯과 같은 기준(세션 최고, 없으면 개인 최고). 기준 랩의 주행 기록이 없으면 게임이 계산한 델타.
        float? delta = tv?.DeltaMs;
        string deltaLabel = tv?.TargetLabel switch { "SESSION BEST" => "세션 최고 대비", "PERSONAL BEST" => "개인 최고 대비", _ => "" };
        if (delta == null && !s.PitLap && best != null && s.CurrentMs > 0) { delta = t.GameDeltaMs; deltaLabel = "세션 최고 대비"; }

        var sectors = new object[3];
        for (int i = 0; i < 3; i++)
        {
            string pace = "";
            if (tv != null && tv.Running)
                pace = i < tv.CurrentSector ? Pace(tv.SectorPace[i]) : i == tv.CurrentSector ? "cur" : "";
            sectors[i] = new { ms = tv?.Sectors[i], pace };
        }

        object? car = null;
        if (track != null && track.Id == s.Track && (t.X != 0 || t.Z != 0))
        {
            var (x, y) = track.Map(t.X, t.Z);
            car = new[] { Math.Round(x, 1), Math.Round(y, 1) };
        }

        return DashJson.S(new
        {
            state = s.State == GameState.Pause ? "pause" : "live",
            session = Format.Session(s.Session),
            left = t.SessionLeftMs > 0 ? (int)t.SessionLeftMs : (int?)null,
            pos = s.RacePosition, cars = t.ActiveCars, lap = s.LapNumber,
            cur = s.CurrentMs, valid = s.LapValid,
            delta = delta is float d ? (int)Math.Round(d) : (int?)null, deltaLabel,
            best, last, est,
            sectors,
            gear = t.Gear switch { 0 => "R", 1 => "N", int g => (g - 1).ToString(CultureInfo.InvariantCulture) },
            rpm = t.Rpm, maxRpm = t.MaxRpm, kmh = (int)Math.Round(t.Kmh),
            tyre = Format.Tyre(s.Tyre),
            psi = t.TyrePsi.Select(v => Math.Round(v, 1)), temp = t.TyreTemp.Select(v => (int)Math.Round(v)),
            brake = t.BrakeTemp.Select(v => (int)Math.Round(v)),
            tc = t.Tc, tcCut = t.TcCut, abs = t.Abs, bb = t.BrakeBias, map = t.EngineMap, limiter = t.PitLimiter,
            fuel = Math.Round(t.Fuel, 1), fuelLap = Math.Round(t.FuelPerLap, 2), fuelLaps = Math.Round(t.FuelLaps, 1),
            rf = s.Fuel is { } rf ? new { laps = Math.Round(rf.Laps, 1), need = Math.Round(rf.Need, 1), end = Math.Round(rf.End, 1), add = rf.Add, low = rf.End < 0 ? 2 : rf.Add > 0 ? 1 : 0 } : null,
            air = (int)Math.Round(t.AirTemp), road = (int)Math.Round(t.RoadTemp),
            grip = AccLayout.GripName(t.Grip), rain = Math.Round(t.Rain, 2), flag = AccLayout.FlagName(t.Flag),
            car,
            timing = Timing(tv),
            race = Race(race),
        });
    }

    /// <summary>오버레이와 같은 표 (대시보드 순위 탭).</summary>
    private static object? Race(OverlayView? v)
    {
        if (v == null || v.Rel.Length == 0) return null;
        static object[] Rows(OvRow[] a) => [.. a.Select(r => new
        {
            p = r.Pos, n = r.Name, c = r.Car, l = r.LapMs, g = r.Gap, t = r.Trend is float t && Math.Abs(t) >= 0.05f ? Math.Round(t, 1) : (double?)null, ok = r.TrendGood,
            lap = r.Lap, pit = r.Pit, me = r.Me, jump = r.Jump,
        })];
        return new { rel = Rows(v.Rel), std = Rows(v.Std), relNote = v.RelNote, stdNote = v.StdNote };
    }

    /// <summary>타이밍 위젯과 같은 내용 (대시보드 타이밍 탭).</summary>
    private static object? Timing(TimingView? v)
    {
        if (v == null || !v.Driving) return null;
        string P(Core.Pace p) => p switch { Core.Pace.Purple => "purple", Core.Pace.Green => "green", Core.Pace.Yellow => "yellow", _ => "" };
        return new
        {
            pos = v.RacePosition, driver = v.Driver, car = v.Car, wet = v.Tyre.Contains("wet", StringComparison.OrdinalIgnoreCase), tyre = v.Tyre.Length > 0,
            running = v.Running, time = v.TimeMs, valid = v.LapValid, lapPace = P(v.LapPace),
            delta = v.DeltaMs is float d ? (int?)Math.Round(d) : null, target = v.TargetMs, targetLabel = v.TargetLabel,
            sectors = Enumerable.Range(0, 3).Select(i => v.Sectors[i] == null ? "" : P(v.SectorPace[i]) is { Length: > 0 } c ? c : "done"),
        };
    }

    private static string Pace(Core.Pace p) => p switch { Core.Pace.Purple => "purple", Core.Pace.Green => "green", Core.Pace.Yellow => "yellow", _ => "done" };
}

/// <summary>대시보드 JSON: 한글을 \uXXXX로 바꾸지 않아 크기가 작다 (같은 출처 페이지에만 보내므로 안전).</summary>
public static class DashJson
{
    public static readonly JsonSerializerOptions Opt = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static string S(object o) => JsonSerializer.Serialize(o, Opt);
}
