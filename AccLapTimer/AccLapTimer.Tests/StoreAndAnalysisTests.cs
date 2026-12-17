using System.Buffers.Binary;
using System.Text;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;
using Microsoft.Data.Sqlite;

namespace AccLapTimer.Tests;

public class StoreAndAnalysisTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-laptimer-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapTrace MakeTrace(int lapMs, Func<float, float>? speedAt = null)
    {
        // 위치 p에서의 시간을 직접 정해 원본 샘플을 만든다 (speedAt이 크면 그 구간을 빨리 지난다)
        var raw = new List<TraceSample>();
        double t = 0;
        int steps = 2000;
        var dt = new double[steps];
        for (int i = 0; i < steps; i++) dt[i] = 1.0 / (speedAt?.Invoke((float)i / steps) ?? 1f);
        double scale = lapMs / dt.Sum();
        for (int i = 0; i < steps; i++)
        {
            float p = (float)i / steps;
            raw.Add(new TraceSample(p, (int)Math.Round(t), MathF.Cos(p * 6.283f) * 100, MathF.Sin(p * 6.283f) * 100, 200, 1, 0));
            t += dt[i] * scale;
        }
        return LapTrace.Build(raw, lapMs)!;
    }

    private static LapRecord Lap(int n, int ms, bool valid = true, bool pit = false, int[]? sectors = null, LapTrace? trace = null,
        string track = "monza", DateTime? at = null) =>
        new(at ?? DateTime.Now, track, "ferrari_296_gt3", "PRACTICE", "p", n, ms, sectors, valid, pit, trace, 1);

    [Fact]
    public void WebData_BuildsScreensFromStore()
    {
        var store = new LapStore(Path.Combine(_dir, "web.db"));
        long sid = store.CreateSession(DateTime.Now, "monza", "ferrari_296_gt3", "PRACTICE");
        long a = store.InsertLap(Lap(1, 108000, sectors: [35000, 40000, 33000], trace: MakeTrace(108000)), sid, true);
        long b = store.InsertLap(Lap(2, 107000, sectors: [34500, 39500, 33000], trace: MakeTrace(107000, p => p < 0.5f ? 1.1f : 1f)), sid, true);
        store.InsertLap(Lap(3, 106000, valid: false), sid, true);

        using var combos = System.Text.Json.JsonDocument.Parse(WebData.Combos(store));
        Assert.Equal(0, combos.RootElement.GetProperty("compare").GetInt32());
        Assert.Equal("monza", combos.RootElement.GetProperty("list")[0].GetProperty("track").GetString());

        using var drive = System.Text.Json.JsonDocument.Parse(WebData.Drive(store, "", "", null));   // 게임 전: 가장 최근 세션
        Assert.Equal(sid, drive.RootElement.GetProperty("sessionId").GetInt64());
        Assert.Equal(107000, drive.RootElement.GetProperty("best").GetInt32());
        Assert.Equal(3, drive.RootElement.GetProperty("laps").GetArrayLength());
        Assert.Equal("무효 (트랙 이탈)", drive.RootElement.GetProperty("laps")[0].GetProperty("status").GetString());

        using var rec = System.Text.Json.JsonDocument.Parse(WebData.Records(store, "monza", "ferrari_296_gt3", false));
        Assert.Equal(2, rec.RootElement.GetProperty("laps").GetArrayLength());     // 무효 랩은 빼고

        using var list0 = System.Text.Json.JsonDocument.Parse(WebData.CompareList(store, "monza", "ferrari_296_gt3"));
        Assert.Equal("Monza", list0.RootElement.GetProperty("sessions")[0].GetProperty("trackName").GetString());

        using var list = System.Text.Json.JsonDocument.Parse(WebData.CompareList(store, "monza", "ferrari_296_gt3"));
        Assert.Equal(2, list.RootElement.GetProperty("laps").GetArrayLength());
        Assert.Equal(1, list.RootElement.GetProperty("sessions").GetArrayLength());

        using var cmp = System.Text.Json.JsonDocument.Parse(WebData.Compare(store, a, b));
        var r = cmp.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean());
        Assert.Equal(1000, r.GetProperty("dom").GetProperty("lapDiff").GetInt32());
        Assert.Equal(LapTrace.DefaultPoints, r.GetProperty("ta").GetProperty("x").GetArrayLength());
        Assert.Equal(2, r.GetProperty("sectorIdx").GetArrayLength());
        Assert.False(System.Text.Json.JsonDocument.Parse(WebData.Compare(store, a, 999)).RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Trace_IgnoresSinglePositionSpike()
    {
        // 게임이 한 번 엉뚱하게 앞선 위치(0.25 → 0.88)를 보내도 그 뒤 실제 점들이 버려지면 안 된다
        var raw = new List<TraceSample>();
        for (int i = 0; i < 2000; i++)
        {
            float p = i / 2000f;
            raw.Add(new TraceSample(i == 500 ? 0.88f : p, (int)(p * 120000), MathF.Cos(p * 6.283f) * 100, MathF.Sin(p * 6.283f) * 100, 200, 1, 0));
        }
        var t = LapTrace.Build(raw, 120000)!;
        Assert.NotNull(t);
        Assert.False(t.LooksBroken);
        Assert.InRange(t.TimeAt(0.5f), 59500, 60500);   // 절반 지점 = 60초 (예전에는 약 30초에 멈춰 있었다)
    }

    [Fact]
    public void Store_SetsAsideBrokenTracesOnce()
    {
        string path = Path.Combine(_dir, "broken.db");
        var store = new LapStore(path);
        long sid = store.CreateSession(DateTime.Now, "monza", "ferrari_296_gt3", "HOTLAP");
        long good = store.InsertLap(Lap(1, 108000, trace: MakeTrace(108000)), sid, true);
        long bad = store.InsertLap(Lap(2, 107000, trace: MakeTrace(107000)), sid, true);

        // 예전 버전이 저장한 망가진 기록 흉내: 25% 지점부터 88%까지 시간이 멈춤
        var broken = MakeTrace(107000);
        for (int i = 250; i < 880; i++) broken.Time[i] = broken.Time[250];
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE lap_traces SET data=$d WHERE lap_id=$id; PRAGMA user_version = 0;";
            cmd.Parameters.AddWithValue("$d", broken.Serialize());
            cmd.Parameters.AddWithValue("$id", bad);
            cmd.ExecuteNonQuery();
        }
        LapStore.ReleaseFiles();

        store = new LapStore(path);          // 다시 열 때 한 번 훑는다
        Assert.Null(store.LoadTrace(bad));
        Assert.NotNull(store.LoadTrace(good));
        Assert.Equal(good, store.BestLapWithTrace("monza", "ferrari_296_gt3")!.Id);   // 더 빠르지만 망가진 랩은 기준에서 빠짐
        Assert.False(store.Lap(bad)!.HasTrace);
        store.DeleteSession(sid);
    }

    [Fact]
    public void Store_SavesLapsSessionsAndTraces()
    {
        var store = new LapStore(Path.Combine(_dir, "sub", "laps.db"));   // 없는 폴더도 만든다
        long sid = store.CreateSession(DateTime.Now, "monza", "ferrari_296_gt3", "PRACTICE");
        var trace = MakeTrace(108000);
        long id1 = store.InsertLap(Lap(1, 108000, sectors: [35000, 40000, 33000], trace: trace), sid, saveTrace: true);
        store.InsertLap(Lap(2, 107500, valid: false), sid, true);
        store.InsertLap(Lap(3, 109000, pit: true), sid, true);

        Assert.Equal(108000, store.BestLap("monza", "ferrari_296_gt3")!.LapTimeMs);   // 무효·피트 랩은 제외
        Assert.Equal(id1, store.BestLapWithTrace("monza", "ferrari_296_gt3")!.Id);
        var loaded = store.LoadTrace(id1)!;
        Assert.Equal(trace.Time, loaded.Time);
        Assert.Equal(108000, loaded.LapTimeMs);

        var s = Assert.Single(store.Sessions(null, null));
        Assert.Equal((3, 1, 108000), (s.Laps, s.ValidLaps, s.BestMs!.Value));
        Assert.Equal(3, store.SessionLaps(sid).Count);
        Assert.Single(store.LapsWithTrace("monza", "ferrari_296_gt3"));

        Assert.True(store.SessionExists(sid));
        store.DeleteSession(sid);
        Assert.False(store.SessionExists(sid));
        Assert.Empty(store.Sessions(null, null));
        Assert.Null(store.LoadTrace(id1));
    }

    [Fact]
    public void Store_MigratesPythonDatabase()
    {
        // 파이썬 버전이 만든 DB (session_id 없음)
        string path = Path.Combine(_dir, "py.db");
        Directory.CreateDirectory(_dir);
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE laps (id INTEGER PRIMARY KEY AUTOINCREMENT, recorded_at TEXT NOT NULL, track TEXT NOT NULL,
                  car_model TEXT NOT NULL, session_type TEXT, player TEXT, lap_number INTEGER, lap_time_ms INTEGER NOT NULL,
                  sector1_ms INTEGER, sector2_ms INTEGER, sector3_ms INTEGER, is_valid INTEGER NOT NULL, is_pit_lap INTEGER NOT NULL);
                INSERT INTO laps VALUES (1,'2026-12-13T22:45:59','monza','ferrari_296_gt3','PRACTICE','Test',1,124236,NULL,NULL,NULL,1,1);
                INSERT INTO laps VALUES (2,'2026-12-13T22:46:03','monza','ferrari_296_gt3','PRACTICE','Test',2,107915,35468,40258,32189,1,0);
                INSERT INTO laps VALUES (3,'2026-12-14T09:00:00','monza','ferrari_296_gt3','PRACTICE','Test',1,108100,NULL,NULL,NULL,1,0);
                """;
            cmd.ExecuteNonQuery();
        }
        LapStore.ReleaseFiles();
        var store = new LapStore(path);
        var sessions = store.Sessions(null, null);
        Assert.Equal(2, sessions.Count);                       // 30분 넘게 떨어진 랩은 다른 세션
        Assert.Equal([1, 2], sessions.Select(s => s.Laps).OrderBy(x => x));
        Assert.Equal(107915, store.BestLap("monza", "ferrari_296_gt3")!.LapTimeMs);
    }

    [Fact]
    public void Stats_MatchHandCalculation()
    {
        // 파이썬 버전 가짜 ACC 테스트 때 검산한 값과 같은 데이터
        var laps = new[] { 107915, 107880, 107822 }.Select((t, i) => new LapRow(i, 1, DateTime.Now, "monza", "c", "P", i, t,
            new[] { 35468, 35814, 35516 }[i], new[] { 40258, 39876, 40022 }[i], new[] { 32189, 32190, 32284 }[i], true, false, false)).ToList();
        laps.Add(new LapRow(9, 1, DateTime.Now, "monza", "c", "P", 9, 100000, 1, 1, 1, false, false, false));  // 무효 랩은 제외
        var s = Stats.Summarize(laps);
        Assert.Equal(107822, s.BestMs);
        Assert.Equal(107872.33, s.MeanMs!.Value, 2);
        Assert.Equal(46.98, s.StdevMs!.Value, 1);
        Assert.Equal(107533, s.IdealMs);
        Assert.Equal((4, 3), (s.Count, s.CleanCount));
    }

    [Fact]
    public void Dominance_FindsFasterRegion()
    {
        // 랩 B는 트랙 앞 절반(0~0.5)에서 더 빠르고, 랩 A는 뒤 절반에서 더 빠르다. 전체는 A가 0.5초 빠름.
        var a = MakeTrace(107500, p => p < 0.5f ? 1.0f : 1.2f);
        var b = MakeTrace(108000, p => p < 0.5f ? 1.2f : 1.0f);
        var r = Dominance.Compare(a, b, 100);
        Assert.Equal(-500, r.LapDiffMs);
        Assert.True(r.AFaster.Skip(55).Take(40).All(x => x));     // 뒤 절반은 A
        Assert.True(r.AFaster.Skip(5).Take(40).All(x => !x));     // 앞 절반은 B
        Assert.InRange(r.ShareA, 0.45, 0.55);
        Assert.InRange(r.DeltaMs.Sum(), -510, -490);              // 구간 차이의 합 = 전체 차이
    }

    [Fact]
    public void SharedMemory_ParsesFieldsAtVerifiedOffsets()
    {
        var phy = new byte[AccLayout.PhysicsSize];
        var gfx = new byte[AccLayout.GraphicsSize];
        var st = new byte[AccLayout.StaticSize];
        void I(byte[] b, int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off), v);
        void F(byte[] b, int off, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(off), v);
        void W(byte[] b, int off, string v) => Encoding.Unicode.GetBytes(v).CopyTo(b, off);

        I(phy, AccLayout.Physics.PacketId, 77); F(phy, AccLayout.Physics.SpeedKmh, 201.5f);
        I(gfx, AccLayout.Graphics.Status, 2); I(gfx, AccLayout.Graphics.CompletedLaps, 10);
        I(gfx, AccLayout.Graphics.ICurrentTime, 19600); I(gfx, AccLayout.Graphics.ILastTime, 124832);
        W(gfx, AccLayout.Graphics.TyreCompound, "dry_compound"); F(gfx, AccLayout.Graphics.NormalizedCarPosition, 0.8307f);
        I(gfx, AccLayout.Graphics.ActiveCars, 2); I(gfx, AccLayout.Graphics.PlayerCarId, 5);
        I(gfx, AccLayout.Graphics.CarId + 4, 5);   // 플레이어는 1번 칸
        F(gfx, AccLayout.Graphics.CarCoordinates + 12, -131.1f); F(gfx, AccLayout.Graphics.CarCoordinates + 20, 668.7f);
        I(gfx, AccLayout.Graphics.IsValidLap, 1); I(gfx, AccLayout.Graphics.RacePosition, 4);
        W(st, AccLayout.Static.PlayerSurname, "Kim");
        W(st, AccLayout.Static.Track, "monza"); W(st, AccLayout.Static.CarModel, "ferrari_296_gt3"); I(st, AccLayout.Static.SectorCount, 3);

        var s = AccSharedMemory.Parse(phy, gfx, st);
        Assert.Equal((77, 2, 10, 19600, 124832), (s.PhysicsPacket, s.Status, s.CompletedLaps, s.CurrentTimeMs, s.LastTimeMs));
        Assert.Equal(("dry_compound", "monza", "ferrari_296_gt3", 3), (s.Tyre, s.Track, s.Car, s.SectorCount));
        Assert.Equal((-131.1f, 668.7f, 0.8307f, 201.5f), (s.X, s.Z, s.Position, s.SpeedKmh));
        Assert.True(s.IsValidLap);
        Assert.Equal((4, "Kim"), (s.RacePosition, s.Surname));
    }
}
