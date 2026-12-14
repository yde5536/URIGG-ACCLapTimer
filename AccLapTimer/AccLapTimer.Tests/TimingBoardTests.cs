using AccLapTimer.Core;

namespace AccLapTimer.Tests;

public class TimingBoardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-timing-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapRecord Lap(int n, int[] sectors, bool valid = true) =>
        new(DateTime.Now, "monza", "car", "PRACTICE", "p", n, sectors.Sum(), sectors, valid, false, null, 1);

    private static LiveState Live(long? session, int lap, int ms, float pos, int[] splits, bool valid = true) =>
        new(GameState.Live, "monza", "car", "PRACTICE", "", lap, ms, splits.Length, splits, valid, SessionId: session, Position: pos);

    [Fact]
    public void ColorsSectorsAgainstSessionBestAndPreviousLap()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var board = new TimingBoard(store);
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        var l1 = Lap(1, [30000, 40000, 35000]);
        store.InsertLap(l1, sid, false);
        var l2 = Lap(2, [29500, 40500, 35500]);         // 세션 최고 S1 = 29500, 직전 랩 = 2랩
        store.InsertLap(l2, sid, false);

        // 3랩: S1 29700 → 세션 최고(29500)보다 느리지만 직전 랩(29500)보다도 느림 → 노랑
        board.Update(Live(sid, 3, 100, 0.001f, []), now);
        var v = board.Update(Live(sid, 3, 29800, 0.34f, [29700]), now);
        Assert.Equal(Pace.Yellow, v.SectorPace[0]);
        // S2 40200: 세션 최고(40000)보다 느리고 직전 랩(40500)보다 빠름 → 초록
        v = board.Update(Live(sid, 3, 70000, 0.7f, [29700, 69900]), now);
        Assert.Equal(Pace.Green, v.SectorPace[1]);

        // 랩 저장: S3 34000 → 세션 최고(35000)보다 빠름 → 보라, 랩도 세션 최고 → 보라. 잠시 그 결과를 보여 준다.
        var l3 = Lap(3, [29700, 40200, 34000]);
        long id3 = store.InsertLap(l3, sid, false);
        board.Update(Live(sid, 4, 50, 0.001f, []), now);
        board.OnLapSaved(new LapSaved(l3, id3, sid, 105000, true), now);
        v = board.Update(Live(sid, 4, 300, 0.003f, []), now.AddSeconds(1));
        Assert.False(v.Running);
        Assert.Equal(Pace.Purple, v.SectorPace[2]);
        Assert.Equal(Pace.Purple, v.LapPace);
        Assert.Equal(103900, v.TargetMs);                 // 목표 기록도 새 세션 최고로

        // 몇 초 뒤에는 다시 진행 중인 랩
        v = board.Update(Live(sid, 4, 9000, 0.1f, []), now.AddSeconds(10));
        Assert.True(v.Running);
        Assert.Equal(4, v.LapNumber);
    }

    [Fact]
    public void InvalidLapHasNoColors()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var board = new TimingBoard(store);
        long sid = store.CreateSession(DateTime.Now, "monza", "car", "PRACTICE");
        store.InsertLap(Lap(1, [30000, 40000, 35000]), sid, false);
        board.Update(Live(sid, 2, 100, 0.001f, []), DateTime.Now);
        var v = board.Update(Live(sid, 2, 29000, 0.34f, [28000], valid: false), DateTime.Now);
        Assert.Equal(Pace.None, v.SectorPace[0]);
    }
}

public class TimingBoardMiniTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-timing-mini-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { LapStore.ReleaseFiles(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void FinishedLapKeepsMiniSectorTimes()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var board = new TimingBoard(store);
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        // 0.1초마다, 랩 100초 동안 위치가 고르게 늘어난다
        for (int ms = 0; ms <= 99900; ms += 100)
            board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 2, ms, 0, [], false, SessionId: sid, Position: ms / 100000f), now);
        board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 3, 50, 0, [], true, SessionId: sid, Position: 0.0005f), now);
        var rec = new LapRecord(now, "monza", "car", "PRACTICE", "p", 2, 100000, [33000, 33000, 34000], false, false, null, 1);
        long id = store.InsertLap(rec, sid, false);
        board.OnLapSaved(new LapSaved(rec, id, sid, null, false), now);
        var v = board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 3, 150, 0, [], true, SessionId: sid, Position: 0.0015f), now);
        Assert.All(v.Minis, m => Assert.Equal(Pace.Yellow, m));    // 무효 랩: 잰 칸은 모두 노랑
    }

    [Fact]
    public void SavedBeforeLapChangeIsSeen_StillKeepsMiniTimes()
    {
        var store = new LapStore(Path.Combine(_dir, "laps2.db"));
        var board = new TimingBoard(store);
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        for (int ms = 0; ms <= 99900; ms += 100)
            board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 2, ms, 0, [], false, SessionId: sid, Position: ms / 100000f), now);
        // 랩 번호가 바뀐 상태를 보기 전에 저장 알림이 먼저 온다
        var rec = new LapRecord(now, "monza", "car", "PRACTICE", "p", 2, 100000, [33000, 33000, 34000], false, false, null, 1);
        long id = store.InsertLap(rec, sid, false);
        board.OnLapSaved(new LapSaved(rec, id, sid, null, false), now);
        var v = board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 3, 50, 0, [], true, SessionId: sid, Position: 0.0005f), now);
        Assert.False(v.Running);
        Assert.All(v.Minis, m => Assert.Equal(Pace.Yellow, m));
    }

    [Fact]
    public void PitLapResult_HasNoDeltaToTarget()
    {
        var store = new LapStore(Path.Combine(_dir, "laps3.db"));
        var now = DateTime.Now;
        long old = store.CreateSession(now.AddHours(-1), "monza", "car", "PRACTICE");
        store.InsertLap(new LapRecord(now.AddHours(-1), "monza", "car", "PRACTICE", "p", 2, 107499, [35000, 37000, 35499], true, false, null, 1), old, false);
        var board = new TimingBoard(store);
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 1, 1000, 0, [], true, SessionId: sid, Position: 0.5f), now);
        // 차고에서 나온 아웃 랩(125초)이 끝났다: 개인 최고 107.499와 비교한 +17.501을 보여 주면 안 된다
        var outLap = new LapRecord(now, "monza", "car", "PRACTICE", "p", 1, 125000, [45000, 40000, 40000], true, true, null, 1);
        board.OnLapSaved(new LapSaved(outLap, store.InsertLap(outLap, sid, false), sid, null, false), now);
        var v = board.Update(new LiveState(GameState.Live, "monza", "car", "PRACTICE", "", 2, 500, 0, [], true, SessionId: sid, Position: 0.01f), now);
        Assert.False(v.Running);
        Assert.Null(v.DeltaMs);
    }
}
