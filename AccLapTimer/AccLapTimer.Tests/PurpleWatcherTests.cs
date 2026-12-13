using AccLapTimer.Core;

namespace AccLapTimer.Tests;

public class PurpleWatcherTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-purple-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapRecord Lap(int n, int[] sectors, bool valid = true, bool pit = false) =>
        new(DateTime.Now, "monza", "car", "PRACTICE", "p", n, sectors.Sum(), sectors, valid, pit, null, 1);

    private static LiveState Live(long? session, int lap, int[] splits, bool valid = true) =>
        new(GameState.Live, "monza", "car", "PRACTICE", "", lap, 0, splits.Length, splits, valid, SessionId: session);

    [Fact]
    public void AlertsOnlyWhenBeatingAnEarlierSessionSector()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var w = new PurpleWatcher(store);
        long sid = store.CreateSession(DateTime.Now, "monza", "car", "PRACTICE");

        // 세션 첫 랩: 비교할 기록이 없으니 울리지 않는다
        Assert.False(w.OnTick(Live(null, 1, [])));
        Assert.False(w.OnTick(Live(null, 1, [30000])));
        var first = Lap(1, [30000, 40000, 35000]);
        long id1 = store.InsertLap(first, sid, false);
        Assert.False(w.OnLapSaved(new LapSaved(first, id1, sid, null, true)));

        // 2랩: S1 더 빠름 → 울림, S2 더 느림 → 안 울림
        Assert.False(w.OnTick(Live(sid, 2, [])));
        Assert.True(w.OnTick(Live(sid, 2, [29900])));
        Assert.False(w.OnTick(Live(sid, 2, [29900])));                 // 같은 섹터로 두 번 울리지 않는다
        Assert.False(w.OnTick(Live(sid, 2, [29900, 29900 + 40100])));
        // 마지막 섹터는 랩 저장 때: 34900 < 35000 → 울림
        var second = Lap(2, [29900, 40100, 34900]);
        long id2 = store.InsertLap(second, sid, false);
        Assert.True(w.OnLapSaved(new LapSaved(second, id2, sid, 105000, false)));

        // 3랩: 무효 랩에서는 더 빨라도 울리지 않는다
        Assert.False(w.OnTick(Live(sid, 3, [])));
        Assert.False(w.OnTick(Live(sid, 3, [29000], valid: false)));
    }
}
