using AccLapTimer.Core;

namespace AccLapTimer.Tests;

/// <summary>미니 섹터 이론 최고 · 코너별 비교 · 위젯 실시간 델타.</summary>
public class CornerAndIdealTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-v06-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>원 위를 도는 랩. speedAt이 크면 그 구간을 빨리 지난다.</summary>
    private static LapTrace Circle(int lapMs, Func<float, float>? speedAt = null)
    {
        var raw = new List<TraceSample>();
        int steps = 2000;
        var dt = new double[steps];
        for (int i = 0; i < steps; i++) dt[i] = 1.0 / (speedAt?.Invoke((float)i / steps) ?? 1f);
        double scale = lapMs / dt.Sum(), t = 0;
        for (int i = 0; i < steps; i++)
        {
            float p = (float)i / steps;
            raw.Add(new TraceSample(p, (int)Math.Round(t), MathF.Cos(p * 6.283f) * 100, MathF.Sin(p * 6.283f) * 100, 200, 1, 0));
            t += dt[i] * scale;
        }
        return LapTrace.Build(raw, lapMs)!;
    }

    [Fact]
    public void MiniSectorIdeal_TakesBestPartOfEachLap()
    {
        // A는 앞 절반이, B는 뒤 절반이 빠르다 → 이론 최고 = 두 랩의 빠른 절반끼리
        var a = Circle(108000, p => p < 0.5f ? 1.2f : 1f);
        var b = Circle(108000, p => p < 0.5f ? 1f : 1.2f);
        double fast = 108000 * (0.5 / 1.2) / (0.5 / 1.2 + 0.5);    // 빠른 절반에 걸린 시간

        int? ideal = Stats.MiniSectorIdeal([a, b], minis: 20);

        Assert.NotNull(ideal);
        Assert.InRange(ideal!.Value, fast * 2 - 150, fast * 2 + 150);
        Assert.Null(Stats.MiniSectorIdeal([]));
    }

    /// <summary>
    /// 1000m × 600m 둥근 직사각형. 코너(반지름 60m)에서는 cornerKmh, 직선은 250km/h.
    /// 코너 시작 brakeM 앞부터 브레이크를 밟는다.
    /// </summary>
    internal static LapTrace Rect(float cornerKmh, double brakeM)
    {
        var path = new List<(double X, double Z, bool Corner)>();
        const double r = 60, w = 1000, h = 600;
        void Line(double x0, double z0, double x1, double z1)
        {
            int n = (int)(Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) / 2);
            for (int i = 0; i < n; i++) path.Add((x0 + (x1 - x0) * i / n, z0 + (z1 - z0) * i / n, false));
        }
        void Arc(double cx, double cz, double from)
        {
            for (int i = 0; i < 48; i++)
            {
                double ang = from + Math.PI / 2 * i / 48;
                path.Add((cx + r * Math.Cos(ang), cz + r * Math.Sin(ang), true));
            }
        }
        Line(r, 0, w - r, 0); Arc(w - r, r, -Math.PI / 2);
        Line(w, r, w, h - r); Arc(w - r, h - r, 0);
        Line(w - r, h, r, h); Arc(r, h - r, Math.PI / 2);
        Line(0, h - r, 0, r); Arc(r, r, Math.PI);

        int n = path.Count;
        var dist = new double[n];
        for (int i = 1; i < n; i++) dist[i] = dist[i - 1] + Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Z - path[i - 1].Z, 2));
        double total = dist[^1] + 2;
        // 다음 코너 시작까지 남은 거리 (뒤에서부터)
        var toCorner = new double[n];
        double next = double.PositiveInfinity;
        for (int i = n - 1; i >= 0; i--)
        {
            if (path[i].Corner && (i == 0 || !path[i - 1].Corner)) next = dist[i];
            toCorner[i] = next - dist[i];
        }
        var raw = new List<TraceSample>();
        double t = 0;
        for (int i = 0; i < n; i++)
        {
            float speed = path[i].Corner ? cornerKmh : 250;
            float brake = !path[i].Corner && toCorner[i] <= brakeM ? 1 : 0;
            raw.Add(new TraceSample((float)(dist[i] / total), (int)Math.Round(t), (float)path[i].X, (float)path[i].Z, speed, brake > 0 || path[i].Corner ? 0 : 1, brake));
            if (i + 1 < n) t += (dist[i + 1] - dist[i]) / (speed / 3.6) * 1000;
        }
        int lapMs = (int)Math.Round(t + 2 / (250 / 3.6) * 1000);
        return LapTrace.Build(raw, lapMs)!;
    }

    [Fact]
    public void CornerCompare_FindsSpeedBrakeAndTime()
    {
        var a = Rect(cornerKmh: 90, brakeM: 40);     // 코너를 더 빨리, 브레이크는 20m 늦게
        var b = Rect(cornerKmh: 80, brakeM: 60);
        var corners = Corners.Detect(a);
        Assert.Equal(4, corners.Count);

        var rows = CornerCompare.Compare(a, b, corners);

        Assert.Equal(4, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.InRange(r.MinSpeedA, 89, 91);
            Assert.InRange(r.MinSpeedB, 79, 81);
            Assert.True(r.DeltaMs < 0);                       // 랩 A가 빠름
            Assert.InRange(r.BrakeLaterM!.Value, 12, 28);     // A가 약 20m 늦게
        });
        // 구간끼리 겹치지 않는다
        for (int i = 1; i < rows.Count; i++) Assert.True(rows[i].From >= rows[i - 1].To);
    }

    [Fact]
    public void TimingBoard_LiveDeltaAgainstTarget()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var board = new TimingBoard(store);
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        var trace = Circle(108000);                          // 일정한 속도: 절반 지점 = 54초
        store.InsertLap(new LapRecord(now, "monza", "car", "PRACTICE", "p", 1, 108000, [36000, 36000, 36000], true, false, trace, 1), sid, true);

        LiveState Live(int ms, float pos) => new(GameState.Live, "monza", "car", "PRACTICE", "", 2, ms, 1, [], true, SessionId: sid, Position: pos);
        board.Update(Live(100, 0.001f), now);
        var v = board.Update(Live(53800, 0.5f), now);

        Assert.Equal(108000, v.TargetMs);
        Assert.NotNull(v.DeltaMs);
        Assert.InRange(v.DeltaMs!.Value, -260, -140);       // 0.2초 앞섬
        // 피트를 거친 랩(차고에 서 있거나 아웃 랩)은 델타를 내지 않는다
        var pit = board.Update(Live(53800, 0.5f) with { PitLap = true }, now);
        Assert.Null(pit.DeltaMs);
    }
}
