using System.Text.Json;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Tests;

/// <summary>코너별 무효 분석과 랩마다 저장하는 조건.</summary>
public class OffAndConditionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-off-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapTrace Rect(float kmh, double brakeM) => CornerAndIdealTests.Rect(kmh, brakeM);

    private static List<CornerOff> Why(LapTrace[] bad, LapTrace[] good, int extraAborts = 0)
    {
        var shape = good[0];
        var corners = Corners.Detect(shape);
        var ranges = CornerCompare.Compare(shape, shape, corners);
        float pos = (corners[1].End - 1) / (float)shape.Points;
        var offs = bad.Select(t => (pos, false, (LapTrace?)t)).Concat(Enumerable.Repeat((pos, true, (LapTrace?)null), extraAborts)).ToList();
        return Coach.WhyOff(offs, good, ranges, shape);
    }

    /// <summary>브레이크를 밟기 전에 벗어났으면, 벗어난 뒤에 밟은 곳이 아니라 벗어난 곳까지만 늦은 것으로 센다.</summary>
    [Fact]
    public void WhyOff_IgnoresBrakingAfterGoingOff()
    {
        var shape = Good[0];
        var corners = Corners.Detect(shape);
        double step = Corners.LengthM(shape) / shape.Points;
        int brake = Enumerable.Range(0, corners[1].Apex).Last(i => shape.Brake[i] < 0.05f && shape.Brake[i + 1] >= 0.05f) + 1;
        float pos = (brake + (int)Math.Round(20 / step)) / (float)shape.Points;
        var c = Assert.Single(Coach.WhyOff([.. Enumerable.Range(0, 3).Select(_ => (pos, false, (LapTrace?)Rect(80, 10)))], Good, CornerCompare.Compare(shape, shape, corners), shape));
        var m = System.Text.RegularExpressions.Regex.Match(string.Join(" ", c.Reasons), @"브레이크 (\d+)m 늦음");
        Assert.True(m.Success);
        Assert.InRange(int.Parse(m.Groups[1].Value), 14, 26);   // 실제로 밟은 곳은 50m 늦다
    }

    private static LapTrace[] Good => [Rect(80, 60), Rect(81, 60), Rect(80, 58), Rect(79, 60), Rect(80, 62)];

    [Fact]
    public void WhyOff_NamesWhatInvalidLapsRepeated()
    {
        var c = Assert.Single(Why([Rect(90, 40), Rect(90, 41), Rect(91, 40)], Good, extraAborts: 2));
        Assert.Equal((2, 5, 2, 3), (Assert.Single(c.Corners), c.Count, c.Aborted, c.Traced));
        Assert.Contains(c.Reasons, r => r.StartsWith("브레이크") && r.EndsWith("늦음"));
        Assert.Contains(c.Reasons, r => r.Contains("속도 10 km/h 높음"));
    }

    /// <summary>다시 시작한 랩도 벗어날 때까지의 주행으로 까닭을 찾고, 세션을 지우면 주행 기록도 지워진다.</summary>
    [Fact]
    public void AbortTraces_CountTowardReasons()
    {
        var shape = Good[0];
        int off = Corners.Detect(shape)[1].End - 1;
        float pos = off / (float)shape.Points;
        LapTrace Partial(LapTrace t) => LapTrace.BuildPartial([.. Enumerable.Range(0, off + 5).Select(i =>
            new TraceSample(i / (float)t.Points, (int)t.Time[i], t.X[i], t.Z[i], t.Speed[i], t.Gas[i], t.Brake[i]))], (int)t.Time[off + 5])!;

        var store = new LapStore(Path.Combine(_dir, "aborts.db"));
        var now = DateTime.Now;
        long sid = store.CreateSession(now.AddHours(-1), "monza", "car", "HOTLAP");
        for (int i = 0; i < Good.Length; i++)
            store.InsertLap(new LapRecord(now.AddMinutes(-30 + i), "monza", "car", "HOTLAP", "p", i + 1, Good[i].LapTimeMs, null, true, false, Good[i], 1), sid, true);
        var bad = new[] { Rect(90, 40), Rect(90, 41), Rect(91, 40) }.Select(Partial).ToArray();
        Assert.All(bad, b => Assert.InRange(b.Covered, off, off + 6));
        long id = 0;
        foreach (var b in bad)
            id = store.InsertAbort(new AbortedLap(now.AddMinutes(-5), "monza", "car", "HOTLAP", "p", 6, b.LapTimeMs, new OffTrack(pos, 1, 1), 1, false, b), sid);
        store.InsertAbort(new AbortedLap(now.AddMinutes(-4), "monza", "car", "HOTLAP", "p", 6, 9000, new OffTrack(pos, 1, 1), 1, false, bad[0]), sid, saveTrace: false);

        using (var day = JsonDocument.Parse(WebData.Day(store, "monza", "car")))
        {
            var w = Assert.Single(day.RootElement.GetProperty("offtrack").GetProperty("why").EnumerateArray());
            Assert.Equal((4, 4, 3), (w.GetProperty("count").GetInt32(), w.GetProperty("aborted").GetInt32(), w.GetProperty("traced").GetInt32()));
            var reasons = w.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!).ToList();
            Assert.Contains(reasons, r => r.StartsWith("브레이크") && r.EndsWith("늦음"));
            Assert.Contains(reasons, r => r.Contains("속도 10 km/h 높음"));
        }
        Assert.NotNull(store.LoadAbortTrace(id));
        store.DeleteSession(sid);
        Assert.Null(store.LoadAbortTrace(id));
    }

    [Fact]
    public void WhyOff_SaysNothingWithoutEvidence()
    {
        Assert.Empty(Why([Rect(90, 40), Rect(90, 40)], Good)[0].Reasons);                               // 무효 랩이 적다
        Assert.Empty(Why([Rect(90, 40), Rect(90, 40), Rect(90, 40)], Good[..4])[0].Reasons);            // 유효 랩이 적다
        Assert.Empty(Why([Rect(80, 60), Rect(81, 60), Rect(79, 59)], Good)[0].Reasons);                 // 똑같이 달렸다
        Assert.Empty(Why([Rect(90, 40), Rect(90, 40), Rect(75, 75), Rect(75, 75)], Good)[0].Reasons);   // 되풀이되지 않았다
        Assert.Empty(Why([Rect(70, 80), Rect(70, 80), Rect(70, 80)], Good)[0].Reasons);                 // 더 조심해서 달린 건 까닭이 아니다
    }

    private static AccSnapshot Snap(int laps, int ms, float fuel, float psi = 27, float road = 30, float kmh = 200, int status = AccLayout.StatusLive) =>
        new(1, 1, status, 0, laps, ms, 0, 0, 0, 0, false, false, true, 0.5f, 1, 1, kmh, 1, 0, "dry_compound", "monza", "car", "p", 3,
            Tele: new AccTelemetry(3, 5000, 8000, fuel, 100, 3, 10, [psi, psi + 1, psi - 1, psi], [80, 81, 82, 83], [1, 1, 1, 1], 60, 1, 1, 1, 1, false,
                22, road, 2, 0, 0, kmh, 0, 0, 0, 0, 0, 1, 1, 1));

    [Fact]
    public void Meter_AveragesTheFinishedLap()
    {
        var m = new ConditionMeter();
        m.Update(Snap(0, 100, 50, psi: 5, kmh: 0), 0);        // 서 있을 때의 공기압은 빼고, 출발 연료는 잡는다
        m.Update(Snap(0, 40000, 49, psi: 26, road: 30), 1);
        m.Update(Snap(0, 80000, 48, psi: 28, road: 33), 2);
        Assert.Null(m.For(1));
        m.Update(Snap(1, 50, 47.9f, psi: 40), 3);
        var c = m.For(1)!;
        Assert.Equal([27, 28, 26, 27], c.Psi!);
        Assert.Equal((22f, 31f, 2, "dry_compound"), (c.Air!.Value, c.Road!.Value, c.Grip!.Value, c.Tyre));
        Assert.Equal((50f, 2f), (c.Fuel!.Value, c.FuelUsed!.Value));
        Assert.Null(m.For(2));
    }

    [Fact]
    public void Meter_RestartEarlyResetAndRefuel()
    {
        var m = new ConditionMeter();
        m.Update(Snap(0, 0, 50, psi: 20), 0);
        m.Update(Snap(0, 40000, 49, psi: 20), 1);
        m.Update(Snap(0, 0, 60, psi: 27), 2);                 // 다시 시작: 버린 시도의 값은 섞이지 않는다
        m.Update(Snap(0, 90000, 58, psi: 27), 10);
        m.Update(Snap(0, 5, 58, psi: 35), 10.02);             // 랩 시간이 랩 수보다 먼저 0이 됐다
        m.Update(Snap(1, 30, 58, psi: 35), 10.04);
        Assert.Equal((27f, 60f, 2f), (m.For(1)!.Psi![0], m.For(1)!.Fuel!.Value, m.For(1)!.FuelUsed!.Value));
        m.Update(Snap(1, 60000, 70), 20);                     // 급유
        m.Update(Snap(2, 10, 69), 30);
        Assert.Null(m.For(2)!.FuelUsed);
    }

    [Fact]
    public void Conditions_AreStoredShownAndDeleted()
    {
        var store = new LapStore(Path.Combine(_dir, "c.db"));
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        LapRecord Rec(int n, LapTrace t) => new(now, "monza", "car", "PRACTICE", "p", n, t.LapTimeMs, null, true, false, t, 1);
        long a = store.InsertLap(Rec(1, Rect(80, 60)), sid, true, new LapConditions(21.44f, 30, 2, "dry_compound", 42.3f, null, [27.1f, 27.2f, 26.8f, 26.9f], null));
        long b = store.InsertLap(Rec(2, Rect(85, 60)), sid, true);   // 조건 없는 예전 랩

        var c = Assert.Single(store.Conditions([a, b])).Value;
        Assert.Equal(21.44f, c.Air!.Value, 2);
        Assert.Null(c.FuelUsed); Assert.Null(c.TyreTemp);
        using (var d = JsonDocument.Parse(WebData.Compare(store, a, b)))
        {
            Assert.Equal("최적", d.RootElement.GetProperty("a").GetProperty("cond").GetProperty("grip").GetString());
            Assert.Equal(JsonValueKind.Null, d.RootElement.GetProperty("b").GetProperty("cond").ValueKind);
        }
        using (var d = JsonDocument.Parse(WebData.Day(store, "monza", "car")))
            Assert.Contains(d.RootElement.GetProperty("day").GetProperty("laps").EnumerateArray(), l => l.GetProperty("cond").ValueKind == JsonValueKind.Object);
        var csv = WebData.Csv(store, "monza", "car").Split("\r\n");
        Assert.All(csv[..3], l => Assert.Equal(csv[0].Count(x => x == ','), l.Count(x => x == ',')));
        Assert.EndsWith("21.4,30.0,최적,드라이,42.3,,27.1,27.2,26.8,26.9,,,,", csv[1]);
        store.DeleteSession(sid);
        Assert.Empty(store.Conditions([a, b]));
    }
}
