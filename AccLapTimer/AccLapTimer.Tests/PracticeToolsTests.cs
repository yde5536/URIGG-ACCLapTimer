using System.Text.Json;
using AccLapTimer.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AccLapTimer.Tests;

/// <summary>목표 랩타임 · 세션 메모 · 한 주 요약 · CSV 내보내기.</summary>
public class PracticeToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-tools-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapRecord L(DateTime at, string car, int n, int ms, bool valid = true, bool pit = false) =>
        new(at, "monza", car, "PRACTICE", "p", n, ms, [ms / 3, ms / 3, ms - 2 * (ms / 3)], valid, pit, null, 1);

    [Theory]
    [InlineData("2:03.500", 123500)]
    [InlineData("123.5", 123500)]
    [InlineData("1:02:03.25", 3723250)]
    [InlineData("2:03,5", 123500)]
    [InlineData("abc", null)]
    [InlineData("2:-3", null)]
    public void ParseLap_ReadsCommonForms(string text, int? ms) => Assert.Equal(ms, Format.ParseLap(text));

    [Fact]
    public void TargetsAndNotes_AreKeptAndDeletedWithTheSession()
    {
        var store = new LapStore(Path.Combine(_dir, "a.db"));
        Assert.Null(store.Target("monza", "car"));
        store.SetTarget("monza", "car", 107500);
        Assert.Equal(107500, store.Target("monza", "car"));
        store.SetTarget("monza", "car", null);
        Assert.Null(store.Target("monza", "car"));

        long sid = store.CreateSession(DateTime.Now, "monza", "car", "PRACTICE");
        store.InsertLap(L(DateTime.Now, "car", 1, 108000), sid, false);
        store.SetNote(sid, "  브레이크 밸런스 56%  ");
        Assert.Equal("브레이크 밸런스 56%", store.Notes([sid])[sid]);
        using (var day = JsonDocument.Parse(WebData.Day(store, "monza", "car")))
            Assert.Equal("브레이크 밸런스 56%", day.RootElement.GetProperty("notes").GetProperty(sid.ToString()).GetString());
        store.SetNote(sid, " ");
        Assert.Empty(store.Notes([sid]));
        store.SetNote(sid, "메모");
        store.DeleteSession(sid);
        Assert.Empty(store.Notes([sid]));
    }

    [Fact]
    public void AbortedLaps_ShowInDayAndAreDeletedWithTheSession()
    {
        var store = new LapStore(Path.Combine(_dir, "ab.db"));
        var now = DateTime.Now;
        long sid = store.CreateSession(now.AddMinutes(-5), "monza", "car", "HOTLAP");
        store.InsertLap(L(now.AddMinutes(-3), "car", 1, 108000), sid, false);
        store.InsertAbort(new AbortedLap(now.AddMinutes(-1), "monza", "car", "HOTLAP", "p", 2, 50000, new OffTrack(0.42f, 10, 20), 1), sid);
        store.InsertAbort(new AbortedLap(now, "monza", "other", "HOTLAP", "p", 1, 9000, null, 1), sid);
        var a = Assert.Single(store.Aborts("monza", "car"));
        Assert.Equal((2, 50000, "HOTLAP"), (a.LapNumber, a.ReachedMs, a.SessionType));
        Assert.Equal(0.42f, a.Off!.Position, 3);
        Assert.Null(store.Aborts("monza", "other")[0].Off);
        Assert.Single(store.Laps("monza", "car", includeInvalid: true));   // 랩 표에는 섞이지 않는다
        using (var day = JsonDocument.Parse(WebData.Day(store, "monza", "car")))
        {
            var ab = Assert.Single(day.RootElement.GetProperty("aborts").EnumerateArray());
            Assert.Equal(2, ab.GetProperty("lap").GetInt32());
            Assert.Equal(sid, ab.GetProperty("sessionId").GetInt64());
            Assert.Equal("핫랩", ab.GetProperty("session").GetString());
        }
        store.DeleteSession(sid);
        Assert.Empty(store.Aborts("monza", "car"));
    }

    /// <summary>벗어나지 않고 다시 시작한 랩은 유효로 남고, 주행 탭 세션 표에도 나온다.</summary>
    [Fact]
    public void ValidRestart_IsKeptAndShownInDrive()
    {
        var store = new LapStore(Path.Combine(_dir, "vr.db"));
        var now = DateTime.Now;
        long sid = store.CreateSession(now.AddMinutes(-5), "monza", "car", "HOTLAP");
        store.InsertLap(L(now.AddMinutes(-3), "car", 1, 108000), sid, false);
        store.InsertAbort(new AbortedLap(now.AddMinutes(-2), "monza", "car", "HOTLAP", "p", 2, 50000, new OffTrack(0.42f, 10, 20), 1), sid);
        store.InsertAbort(new AbortedLap(now.AddMinutes(-1), "monza", "car", "HOTLAP", "p", 2, 30000, null, 1, IsValid: true), sid);
        Assert.Equal([false, true], store.Aborts("monza", "car").Select(a => a.Valid));
        using var drive = JsonDocument.Parse(WebData.Drive(store, "monza", "car", sid));
        var ab = drive.RootElement.GetProperty("aborts").EnumerateArray().ToList();
        Assert.Equal(2, ab.Count);
        Assert.Equal([false, true], ab.Select(a => a.GetProperty("valid").GetBoolean()));
        Assert.Equal(1, drive.RootElement.GetProperty("laps").GetArrayLength());
        using var other = JsonDocument.Parse(WebData.Drive(store, "monza", "car", sid + 1));
        Assert.Equal(0, other.RootElement.GetProperty("aborts").GetArrayLength());
    }

    /// <summary>예전 DB의 다시 시작한 랩: ACC는 무효였던 것만 남겼으니 무효로, 랠리는 유효로 읽는다.</summary>
    [Fact]
    public void OldAborts_MigrateValidity()
    {
        string path = Path.Combine(_dir, "old.db");
        var store = new LapStore(path);
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "HOTLAP");
        store.InsertAbort(new AbortedLap(now, "monza", "car", "HOTLAP", "p", 2, 50000, null, 1), sid);
        store.InsertAbort(new AbortedLap(now, "rally:s", "rally:c", "RALLY", "p", 1, 50000, null, 1), sid);
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "ALTER TABLE lap_aborts DROP COLUMN is_valid";
            cmd.ExecuteNonQuery();
        }
        store = new LapStore(path);
        Assert.False(Assert.Single(store.Aborts("monza", "car")).Valid);
        Assert.True(Assert.Single(store.Aborts("rally:s", "rally:c")).Valid);
    }

    [Fact]
    public void TrackCars_ListsEachCarFastestFirst()
    {
        var store = new LapStore(Path.Combine(_dir, "tc.db"));
        var t = DateTime.Now.AddHours(-2);
        long sid = store.CreateSession(t, "monza", "a", "PRACTICE");
        store.InsertLap(L(t.AddMinutes(1), "a", 1, 109000), sid, false);
        store.InsertLap(L(t.AddMinutes(2), "a", 2, 100000, valid: false), sid, false);   // 무효는 최고가 아니다
        store.InsertLap(L(t.AddMinutes(3), "b", 1, 107000), sid, false);
        store.InsertLap(L(t.AddMinutes(4), "b", 2, 108000), sid, false);
        store.InsertLap(L(t.AddMinutes(5), "c", 1, 120000, pit: true), sid, false);       // 유효 랩 없는 차는 맨 뒤
        store.InsertLap(new LapRecord(t.AddMinutes(6), "spa", "a", "PRACTICE", "p", 1, 140000, null, true, false, null, 1), sid, false);
        using var d = JsonDocument.Parse(WebData.TrackCars(store, "monza"));
        var cars = d.RootElement.GetProperty("cars").EnumerateArray().ToList();
        Assert.Equal(["b", "a", "c"], cars.Select(c => c.GetProperty("car").GetString()));
        Assert.Equal(107000, cars[0].GetProperty("best").GetInt32());
        Assert.Equal(107500, cars[0].GetProperty("top5").GetInt32());
        Assert.Equal(109000, cars[1].GetProperty("best").GetInt32());
        Assert.Equal((1, 2), (cars[1].GetProperty("clean").GetInt32(), cars[1].GetProperty("laps").GetInt32()));
        Assert.Equal(JsonValueKind.Null, cars[2].GetProperty("best").ValueKind);
        using var cb = JsonDocument.Parse(WebData.Combos(store));
        Assert.Contains(cb.RootElement.GetProperty("list").EnumerateArray(), c => c.GetProperty("car").GetString() == "b" && c.GetProperty("best").GetInt32() == 107000);
    }

    [Fact]
    public void Home_SummarizesLastSessionGoalsAndFavorites()
    {
        var store = new LapStore(Path.Combine(_dir, "home.db"));
        var t = DateTime.Now.AddDays(-2);
        long s1 = store.CreateSession(t, "monza", "a", "PRACTICE");
        store.InsertLap(L(t.AddMinutes(2), "a", 1, 110000), s1, false);
        store.InsertLap(L(t.AddMinutes(4), "a", 2, 109000), s1, false);
        store.InsertLap(L(t.AddMinutes(6), "a", 3, 108500), s1, false);
        var t2 = DateTime.Now.AddHours(-1);
        long s2 = store.CreateSession(t2, "spa", "b", "HOTLAP");
        store.InsertLap(L(t2.AddMinutes(1), "b", 1, 140000, pit: true) with { Track = "spa" }, s2, false);
        store.InsertLap(L(t2.AddMinutes(3), "b", 2, 138000) with { Track = "spa" }, s2, false);
        store.InsertLap(L(t2.AddMinutes(5), "b", 3, 137000, valid: false) with { Track = "spa" }, s2, false);
        store.InsertAbort(new AbortedLap(t2.AddMinutes(6), "spa", "b", "HOTLAP", "p", 4, 40000, null, 1), s2);
        store.SetNote(s2, "타이어 압 낮춤");
        store.SetTarget("monza", "a", 108000);
        store.SetTarget("spa", "b", 139000);

        using var d = JsonDocument.Parse(WebData.Home(store));
        var last = d.RootElement.GetProperty("last");
        Assert.Equal(s2, last.GetProperty("id").GetInt64());
        Assert.Equal((2, 1, 138000, 1), (last.GetProperty("laps").GetInt32(), last.GetProperty("clean").GetInt32(), last.GetProperty("best").GetInt32(), last.GetProperty("aborts").GetInt32()));
        Assert.True(last.GetProperty("newPb").GetBoolean());   // 이 조합의 첫 세션이라 새 개인 최고
        Assert.Equal("타이어 압 낮춤", last.GetProperty("note").GetString());

        // 목표: 아직 못 이룬 것이 먼저
        var goals = d.RootElement.GetProperty("goals").EnumerateArray().ToList();
        Assert.Equal(["monza", "spa"], goals.Select(g => g.GetProperty("track").GetString()));
        Assert.Equal(108500, goals[0].GetProperty("pb").GetInt32());
        Assert.Equal(138000, goals[1].GetProperty("pb").GetInt32());

        // 자주 달린 조합: 아웃·인 랩을 뺀 랩 수가 많은 순
        var fav = d.RootElement.GetProperty("favorites").EnumerateArray().ToList();
        Assert.Equal([("monza", 3), ("spa", 2)], fav.Select(f => (f.GetProperty("track").GetString(), f.GetProperty("laps").GetInt32())));
    }

    [Fact]
    public void AbortOnlySession_ShowsInCombosSessionsDayAndHome()
    {
        // 핫랩에서 결승선을 지나 트랙을 벗어나고 다시 시작한 뒤 바로 끈 세션: 완주한 랩 없이 다시 시작한 랩만 있다
        var store = new LapStore(Path.Combine(_dir, "abortonly.db"));
        var t = DateTime.Now.AddDays(-3);
        long s1 = store.CreateSession(t, "monza", "a", "PRACTICE");
        store.InsertLap(L(t.AddMinutes(2), "a", 1, 110000), s1, false);
        var t2 = DateTime.Now.AddDays(-1);
        long s2 = store.CreateSession(t2, "imola", "b", "HOTLAP");
        store.InsertAbort(new AbortedLap(t2.AddMinutes(1), "imola", "b", "HOTLAP", "p", 1, 40000, new OffTrack(0.3f, 1, 2), 1), s2);

        Assert.Equal(("imola", "b"), store.Combos()[0]);
        var ss = store.Sessions(null, null);
        Assert.Equal([s2, s1], ss.Select(x => x.Id));
        Assert.Equal((0, null), (ss[0].Laps, ss[0].BestMs));

        using (var cb = JsonDocument.Parse(WebData.Combos(store)))
        {
            var list = cb.RootElement.GetProperty("list").EnumerateArray().ToList();
            Assert.Equal(JsonValueKind.Null, list[0].GetProperty("best").ValueKind);
            Assert.Equal(110000, list[1].GetProperty("best").GetInt32());
        }
        using (var day = JsonDocument.Parse(WebData.Day(store, "imola", "b")))
        {
            var dt = Assert.Single(day.RootElement.GetProperty("dates").EnumerateArray());
            Assert.Equal((t2.ToString("yyyy-MM-dd"), 0, 1), (dt.GetProperty("date").GetString(), dt.GetProperty("laps").GetInt32(), dt.GetProperty("aborts").GetInt32()));
            Assert.Single(day.RootElement.GetProperty("aborts").EnumerateArray());   // 날짜를 안 줘도 마지막으로 달린 그날
        }
        using (var h = JsonDocument.Parse(WebData.Home(store)))
        {
            var last = h.RootElement.GetProperty("last");
            Assert.Equal(s2, last.GetProperty("id").GetInt64());
            Assert.Equal((0, 1), (last.GetProperty("laps").GetInt32(), last.GetProperty("aborts").GetInt32()));
        }
    }

    [Fact]
    public void Week_CountsLapsAndPersonalBestsFromMonday()
    {
        var store = new LapStore(Path.Combine(_dir, "w.db"));
        var wed = new DateTime(2026, 12, 16);                     // 수요일 → 그 주는 14일(월)~20일(일)
        long s0 = store.CreateSession(wed.AddDays(-9), "monza", "car", "PRACTICE");
        store.InsertLap(L(wed.AddDays(-9).AddHours(20), "car", 1, 110000), s0, false);   // 지난주: 1:50.000
        long s1 = store.CreateSession(wed.AddDays(-2), "monza", "car", "PRACTICE");
        store.InsertLap(L(wed.AddDays(-2).AddHours(20), "car", 1, 111000), s1, false);   // 월: 느림
        store.InsertLap(L(wed.AddDays(-2).AddHours(20.1), "car", 2, 109000), s1, false); // 월: 개인 최고 1
        store.InsertLap(L(wed.AddDays(-2).AddHours(20.2), "car", 3, 108000, valid: false), s1, false);   // 무효는 빼고
        store.InsertLap(L(wed.AddHours(20), "car", 4, 108500), s1, false);              // 수: 개인 최고 2
        store.InsertLap(L(wed.AddHours(20.1), "car", 5, 130000, pit: true), s1, false);  // 피트 랩은 랩 수에서 빼고
        long s2 = store.CreateSession(wed, "monza", "other", "PRACTICE");
        store.InsertLap(L(wed.AddHours(21), "other", 1, 112000), s2, false);              // 처음 달린 차

        using var doc = JsonDocument.Parse(WebData.Week(store, 0, wed));
        var r = doc.RootElement;
        Assert.Equal("2026-12-14", r.GetProperty("from").GetString());
        Assert.Equal("2026-12-20", r.GetProperty("to").GetString());
        Assert.Equal(5, r.GetProperty("sum").GetProperty("laps").GetInt32());
        Assert.Equal(4, r.GetProperty("sum").GetProperty("clean").GetInt32());
        Assert.Equal(2, r.GetProperty("sum").GetProperty("days").GetInt32());
        Assert.Equal(1, r.GetProperty("prev").GetProperty("laps").GetInt32());
        Assert.Equal(2, r.GetProperty("pbs").GetInt32());
        var c = r.GetProperty("combos")[0];
        Assert.Equal("car", c.GetProperty("car").GetString());
        Assert.Equal(108500, c.GetProperty("best").GetInt32());
        Assert.Equal(110000, c.GetProperty("before").GetInt32());
        Assert.True(r.GetProperty("combos")[1].GetProperty("first").GetBoolean());
        Assert.True(r.GetProperty("older").GetBoolean());

        using var last = JsonDocument.Parse(WebData.Week(store, 1, wed));
        Assert.Equal("2026-12-07", last.RootElement.GetProperty("from").GetString());
        Assert.Equal(1, last.RootElement.GetProperty("sum").GetProperty("laps").GetInt32());
        Assert.False(last.RootElement.GetProperty("older").GetBoolean());
    }

    [Fact]
    public void Csv_HasHeaderAndOneLinePerLap()
    {
        var store = new LapStore(Path.Combine(_dir, "c.db"));
        long sid = store.CreateSession(DateTime.Now, "monza", "car", "PRACTICE");
        store.InsertLap(L(new DateTime(2026, 12, 16, 20, 0, 5), "car", 1, 123456), sid, false);
        store.InsertLap(L(new DateTime(2026, 12, 16, 20, 2, 9), "car", 2, 125000, valid: false), sid, false);
        store.SetNote(sid, "세팅, \"공격적\"");
        var lines = WebData.Csv(store, "monza", "car", "몬차", "페라리").Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("날짜,시각,서킷,차량", lines[0]);
        Assert.Equal("2026-12-16,20:00:05,몬차,페라리,연습,1,2:03.456,123.456,41.152,41.152,41.152,O,,유효,\"세팅, \"\"공격적\"\"\"", lines[1]);
        Assert.Contains(",X,", lines[2]);
    }
}
