using System.Text.Json;
using System.Text.Json.Nodes;
using AccLapTimer.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AccLapTimer.Tests;

/// <summary>클로드가 기록을 물어볼 때의 답.</summary>
public class ClaudeToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-claude-tests-" + Guid.NewGuid().ToString("N"));
    private readonly LapStore _store;
    private readonly ClaudeTools _tools;
    private static readonly DateTime Day = new(2026, 12, 20, 20, 0, 0);

    public ClaudeToolsTests()
    {
        _store = new LapStore(Path.Combine(_dir, "a.db"));
        _tools = new ClaudeTools(LapStore.OpenReadOnly(Path.Combine(_dir, "a.db")), Wiki());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Web(string file)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(d.FullName, "AccLapTimer.App", "Web"))) d = d.Parent!;
        return File.ReadAllText(Path.Combine(d.FullName, "AccLapTimer.App", "Web", file));
    }

    private static WikiBook Wiki() => new(Web("wiki-tracks.js"), Web("wiki-cars.js"));

    private void Add(string track, string car, int n, int ms, bool valid = true) =>
        _store.InsertLap(new(Day.AddMinutes(n * 2), track, car, "PRACTICE", "p", n, ms, [ms / 3, ms / 3, ms - 2 * (ms / 3)], valid, false, null, 1), _store.CreateSession(Day.AddMinutes(n * 2), track, car, "PRACTICE"), false);

    [Fact]
    public void Laps_CountOnlyValidLapsAndSpellTimesOut()
    {
        Add("monza", "bmw_m4_gt3", 1, 109000);
        Add("monza", "bmw_m4_gt3", 2, 107000, valid: false);
        Add("monza", "bmw_m4_gt3", 3, 108123);
        var o = JsonNode.Parse(_tools.Laps("몬차", "m4", null, null, null, false, 40))!;
        Assert.Equal("1:48.123", (string?)o["best"]);
        Assert.Equal(2, (int)o["shown"]!);
        Assert.Equal(3, (int)o["totalLaps"]!);
        Assert.Equal(3, (int)JsonNode.Parse(_tools.Laps(null, null, null, null, null, true, 40))!["shown"]!);
        Assert.Equal(0, (int)JsonNode.Parse(_tools.Laps(null, null, null, "2026-12-21", null, true, 40))!["shown"]!);
    }

    [Fact]
    public void Pick_FindsByNameAndSaysWhatExists()
    {
        Add("monza", "bmw_m4_gt3", 1, 109000);
        Add("spa", "ferrari_296_gt3", 2, 139000);
        Assert.Equal(("spa", "ferrari_296_gt3"), _tools.Pick(null, null));
        Assert.Equal(("monza", "bmw_m4_gt3"), _tools.Pick("Monza", ""));
        Assert.Contains("몬차", Assert.Throws<ArgumentException>(() => _tools.Pick("스즈카", null)).Message);
        Assert.Throws<ArgumentException>(() => _tools.Pick("monza", "296"));
    }

    [Fact]
    public void Ac1_IsKeptApartFromAcc()
    {
        Add("monza", "bmw_m4_gt3", 1, 109000);
        Add("ac:monza", "ac:ks_porsche_cayman_gt4_std", 2, 125000);
        Assert.Equal("monza", _tools.Pick("몬차", null).Track);
        Assert.Equal("ac:monza", _tools.Pick("몬차 (AC1)", null).Track);
        var w = Wiki();
        Assert.Equal("뉘르부르크링 · GP (GT) (AC1)", w.Track("ac:ks_nurburgring/layout_gp_b"));
        Assert.Equal("노르트슐라이페 (AC1)", w.Track("ac:ks_nordschleife/nordschleife"));
        Assert.Contains("(AC1)", w.Track("ac:my_mod_track"));
        var corner = w.TrackDoc("monza")!["corners"]![0]!;
        var one = new[] { (1, corner["apex"]!.GetValue<double>() / 1000, corner["left"]!.GetValue<bool>()) };
        Assert.Equal(w.CornerNames("monza", one), w.CornerNames("ac:monza", one));
        Assert.NotEmpty(w.CornerNames("ac:monza", one));
        Assert.Empty(w.CornerNames("ac:ks_monza66/road", one));
    }

    [Fact]
    public void Reading_NeverChangesTheRecords()
    {
        Add("monza", "bmw_m4_gt3", 1, 109000);
        var ro = LapStore.OpenReadOnly(Path.Combine(_dir, "a.db"));
        Assert.Throws<SqliteException>(() => ro.SetTarget("monza", "bmw_m4_gt3", 100000));
        Assert.Null(_store.Target("monza", "bmw_m4_gt3"));
    }

    [Fact]
    public void Wiki_IsReadFromTheAppsOwnFiles()
    {
        var w = Wiki();
        Assert.Equal(25, w.TrackIds.Count());
        foreach (var id in w.TrackIds) Assert.NotEmpty(JsonNode.Parse(_tools.TrackGuide(id))!["corners"]!.AsArray());
        Assert.Contains("1.20.1", WikiBook.Changes(Web("changelog.js")));
    }

    [Fact]
    public void Fuel_UsesGivenNumbers()
    {
        Add("monza", "bmw_m4_gt3", 1, 120000);
        var o = JsonNode.Parse(_tools.Fuel(null, null, 60, "2:00", 3, 1))!;
        Assert.Equal("2:00.000", (string?)o["lapTime"]);
        Assert.InRange((double)o["fillL"]!, 90, 99);
        Assert.Throws<ArgumentException>(() => _tools.Fuel(null, null, -1, null, 3, 1));
    }
}
