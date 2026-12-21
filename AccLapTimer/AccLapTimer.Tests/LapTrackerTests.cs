using AccLapTimer.Core;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Tests;

/// <summary>파이썬 버전(test_lap_tracker.py)과 같은 상황을 그대로 옮긴 테스트 + 주행 기록 테스트.</summary>
public class LapTrackerTests
{
    private const int Invalid = AccLayout.InvalidTime;

    private sealed class Driver
    {
        public readonly LapTracker Tracker = new();
        public double Now;
        public readonly List<LapRecord> Records = [];

        public void Feed(int laps = 0, int t = 0, int last = Invalid, int sector = 0, int lastSector = 0,
            bool valid = true, bool pit = false, float pos = 0, string track = "monza",
            string session = "PRACTICE", int status = AccLayout.StatusLive)
        {
            Now += 0.05;
            Records.AddRange(Tracker.Update(new Sample(status, session, laps, t, last, sector, lastSector,
                pit, valid, track, "car", "p", 3, pos, pos * 1000, 0, 200, 1, 0), Now));
        }

        /// <summary>랩 하나를 step(ms) 간격으로 흉내 내고 결승선 통과 샘플까지 넣는다.</summary>
        public int RunLap(int lapsBefore, int[] sectors, bool cumulative = false, int? invalidAt = null,
            bool pit = false, int last = Invalid, int step = 500)
        {
            var cums = new int[3];
            for (int i = 0; i < 3; i++) cums[i] = sectors.Take(i + 1).Sum();
            int lapMs = cums[2], sector = 0, lsec = 0;
            bool valid = true;
            for (int t = 0; t < lapMs; t += step)
            {
                while (sector < 2 && t >= cums[sector]) { lsec = cumulative ? cums[sector] : sectors[sector]; sector++; }
                if (invalidAt.HasValue && t >= invalidAt) valid = false;
                Feed(lapsBefore, t, last, sector, lsec, valid, pit && t < 5000, (float)t / lapMs);
            }
            Feed(lapsBefore + 1, 50, lapMs, 0, sectors[2], true, false, 0.0005f);
            return lapMs;
        }
    }

    [Fact]
    public void FullLap_IndividualSectors()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.RunLap(0, [35000, 40000, 33000]);
        var r = Assert.Single(d.Records);
        Assert.Equal(108000, r.LapTimeMs);
        Assert.Equal([35000, 40000, 33000], r.SectorsMs!);
        Assert.True(r.IsValid);
        Assert.False(r.IsPitLap);
    }

    [Fact]
    public void CumulativeSectorInterpretation()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.RunLap(0, [35123, 40456, 33321], cumulative: true);
        Assert.Equal([35123, 40456, 33321], d.Records[0].SectorsMs!);
    }

    [Fact]
    public void InvalidLap_ThenNextLapValid()
    {
        var d = new Driver();
        d.Feed(0, 0);
        int t1 = d.RunLap(0, [35000, 40000, 33000], invalidAt: 50000);
        d.RunLap(1, [35000, 40000, 33500], last: t1);
        Assert.Equal([false, true], d.Records.Select(r => r.IsValid));
    }

    /// <summary>핫랩 준비 구간(파라볼리카 → 출발선)에서 트랙을 벗어나 자동으로 되돌아간 뒤, 첫 랩은 유효해야 한다.</summary>
    [Fact]
    public void Hotlap_OffTrackBeforeStartLine_FirstLapStaysValid()
    {
        var d = new Driver();
        for (int t = 0; t <= 6000; t += 500) d.Feed(0, t, valid: t < 4000, pos: 0.9f + t / 100000f);    // 출발 전 이탈
        Assert.False(d.Tracker.CurrentLapValid);
        for (int t = 0; t <= 9000; t += 500) d.Feed(0, t, valid: true, pos: 0.9f + t / 100000f);        // 되돌아가 다시 출발
        Assert.True(d.Tracker.CurrentLapValid);
        d.RunLap(0, [35000, 40000, 33000], step: 100);
        var r = Assert.Single(d.Records);
        Assert.True(r.IsValid);
        Assert.Null(r.OffTrack);
        Assert.Equal([35000, 40000, 33000], r.SectorsMs!);
        Assert.InRange(r.Trace!.TimeAt(0.5f), 53900, 54100);
        Assert.Empty(d.Tracker.TakeAborted());   // 출발 전 구간은 랩이 아니라 포기한 랩으로 남기지 않는다
    }

    /// <summary>되돌아간 뒤 출발선까지 무효 표시가 남아 있어도 첫 랩은 유효해야 한다.</summary>
    [Fact]
    public void Hotlap_InvalidFlagUntilStartLine_FirstLapStaysValid()
    {
        var d = new Driver();
        for (int t = 0; t <= 9000; t += 500) d.Feed(0, t, valid: t < 4000, pos: 0.9f + t / 100000f);
        d.RunLap(0, [35000, 40000, 33000]);
        Assert.True(Assert.Single(d.Records).IsValid);
    }

    /// <summary>랩 중간(섹터 2)에 이탈하고 차고로 돌아간 뒤 돈 랩은 유효해야 한다. 새 랩에서 벗어나면 그건 무효.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(60000, false)]
    public void Hotlap_ReturnToGarageMidLap_NextLapJudgedOnItsOwn(int? invalidAt, bool expected)
    {
        var d = new Driver();
        d.Feed(0, 0);
        int t1 = d.RunLap(0, [35000, 40000, 33000]);
        for (int t = 500; t <= 50000; t += 500)
            d.Feed(1, t, t1, t < 35000 ? 0 : 1, t < 35000 ? 0 : 35000, valid: t < 45000, pos: t / 108000f);
        for (int t = 0; t <= 9000; t += 500) d.Feed(1, t, t1, pos: 0.9f + t / 100000f);
        d.RunLap(1, [35000, 40000, 33500], last: t1, invalidAt: invalidAt);
        Assert.Equal(2, d.Records.Count);
        Assert.Equal(expected, d.Records[1].IsValid);
        Assert.Equal([35000, 40000, 33500], d.Records[1].SectorsMs!);
        if (!expected) Assert.InRange(d.Records[1].OffTrack!.Position, 0.54f, 0.56f);

        // 벗어난 뒤 차고로 돌아간 랩 2는 시간 없이 "포기한 랩"으로 남는다
        var a = Assert.Single(d.Tracker.TakeAborted());
        Assert.Equal(2, a.LapNumber);
        Assert.Equal(50000, a.ReachedMs);
        Assert.InRange(a.OffTrack!.Position, 0.41f, 0.43f);
        Assert.False(a.IsValid);
        Assert.Empty(d.Tracker.TakeAborted());   // 한 번 꺼내면 비워진다
    }

    /// <summary>트랙을 벗어나지 않고 다시 시작한 랩도 유효인 채로 남긴다.</summary>
    [Fact]
    public void Restart_WithoutOffTrack_IsKeptAsValid()
    {
        var d = new Driver();
        d.Feed(0, 0);
        for (int t = 500; t <= 40000; t += 500) d.Feed(0, t, pos: t == 40000 ? 0.9f : t / 108000f);   // 시간보다 위치가 먼저 튄다
        for (int t = 0; t <= 5000; t += 500) d.Feed(0, t, pos: 0.9f + t / 100000f);   // 차고로 돌아가 다시 출발
        for (int t = 5000; t <= 15000; t += 500) d.Feed(0, t, pos: t / 108000f);
        var a = Assert.Single(d.Tracker.TakeAborted());
        Assert.True(a.IsValid);
        Assert.Null(a.OffTrack);
        Assert.Equal(39500, a.ReachedMs);   // 순간 이동 직전까지

        // 주행 기록은 출발선부터 순간 이동 직전까지만
        var tr = a.Trace!;
        Assert.InRange(tr.Covered, 365, 367);
        Assert.InRange(tr.Time[200], 21500, 21700);
        Assert.Equal((0f, 0f), (tr.Gas[tr.Covered], tr.Brake[tr.Covered]));
        var back = LapTrace.Deserialize(tr.Serialize(), tr.Points, tr.Covered);
        Assert.Equal(tr.Time, back.Time);
        Assert.Equal(tr.Speed, back.Speed);
    }

    /// <summary>
    /// 실제 핫랩: 차고로 돌아가면 차는 출발 자리(0.9)로 옮겨지고, 랩 시간은 출발선까지 계속 흐르다가 0이 된다.
    /// 버린 랩은 옮겨진 순간까지만이고, 출발 전 구간에서 벗어난 것도 그 랩의 무효가 아니다.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Hotlap_TimeRunsOnUntilTheLine_AbortEndsAtTheJump(bool valid)
    {
        var d = new Driver();
        d.Feed(0, 0);
        for (int t = 250; t <= 20000; t += 250) d.Feed(0, t, valid: valid || t < 18000, pos: t / 108000f);
        Assert.False(d.Tracker.OnRunUp);
        for (int t = 20250; t <= 48000; t += 250) d.Feed(0, t, valid: t < 40000, pos: 0.9f + (t - 20250) / 280000f);
        Assert.True(d.Tracker.OnRunUp);
        for (int t = 0; t <= 15000; t += 250) d.Feed(0, t, pos: t / 108000f);
        Assert.False(d.Tracker.OnRunUp);
        var a = Assert.Single(d.Tracker.TakeAborted());
        Assert.Equal((20000, valid), (a.ReachedMs, a.IsValid));
        if (valid) Assert.Null(a.OffTrack); else Assert.InRange(a.OffTrack!.Position, 0.16f, 0.17f);
        Assert.InRange(a.Trace!.Covered, 185, 187);
        Assert.Equal(20000, a.Trace.LapTimeMs);
    }

    /// <summary>게임이 끊겼다가 차가 한꺼번에 나아간 건 순간 이동이 아니다.</summary>
    [Fact]
    public void GameStutter_IsNotAJump()
    {
        var d = new Driver();
        d.Feed(0, 0);
        for (int t = 250; t <= 40000; t += 250) if (t is < 20000 or > 28000) d.Feed(0, t, pos: t / 108000f);   // 74m가 한 번에
        Assert.False(d.Tracker.OnRunUp);
    }

    /// <summary>위치 값이 한 번 튀었다가 돌아온 건 순간 이동이 아니다.</summary>
    [Fact]
    public void PositionSpike_IsNotAJump()
    {
        var d = new Driver();
        d.Feed(0, 0);
        for (int t = 250; t <= 40000; t += 250) d.Feed(0, t, pos: t == 20000 ? 0.88f : t / 108000f);
        Assert.False(d.Tracker.OnRunUp);
        for (int t = 0; t <= 15000; t += 250) d.Feed(0, t, pos: t / 108000f);
        Assert.Equal(40000, Assert.Single(d.Tracker.TakeAborted()).ReachedMs);
    }

    /// <summary>레이스에서 무효가 아닌데 시간이 되돌아간 것(포메이션 랩 등)과 메뉴로 나가며 0이 된 것은 다시 시작이 아니다. 레이스라도 무효였으면 남긴다.</summary>
    [Theory]
    [InlineData("RACE", true, false, 0)]
    [InlineData("RACE", false, false, 1)]
    [InlineData("PRACTICE", true, true, 0)]
    [InlineData("PRACTICE", false, true, 0)]
    public void Restart_InRaceOrToMenu(string session, bool valid, bool toMenu, int kept)
    {
        var d = new Driver();
        d.Feed(0, 0, session: session);
        for (int t = 500; t <= 40000; t += 500) d.Feed(0, t, valid: valid || t < 20000, pos: t / 108000f, session: session);
        if (toMenu) d.Feed(0, 0, pos: 0.37f, session: session, status: AccLayout.StatusOff);
        else for (int t = 0; t <= 15000; t += 500) d.Feed(0, t, pos: t / 108000f, session: session);
        d.Tracker.Flush();
        Assert.Equal(kept, d.Tracker.TakeAborted().Count);
    }

    /// <summary>아웃 랩, 잠깐 튄 시간은 다시 시작한 랩으로 남기지 않는다.</summary>
    [Theory]
    [InlineData("outlap")]
    [InlineData("short")]
    public void Restart_OnOutLap_OrShort_IsNotKept(string kind)
    {
        var d = new Driver();
        d.Feed(0, 0, pit: kind == "outlap");
        int end = kind == "short" ? 2500 : 40000;
        for (int t = 500; t <= end; t += 500)
            d.Feed(0, t, valid: t < 1500, pit: kind == "outlap" && t < 5000, pos: t / 108000f);
        for (int t = 0; t <= 5000; t += 500) d.Feed(0, t, pos: 0.9f + t / 100000f);   // 차고로 돌아가 다시 출발
        Assert.Empty(d.Tracker.TakeAborted());
    }

    /// <summary>되돌아간 직후 게임을 나가도(메뉴) 포기한 랩은 남는다.</summary>
    [Fact]
    public void Restart_ThenMenu_StillKept()
    {
        var d = new Driver();
        d.Feed(0, 0);
        for (int t = 500; t <= 30000; t += 500) d.Feed(0, t, valid: t < 20000, pos: t / 108000f);
        d.Feed(0, 0, pos: 0.9f);
        d.Tracker.Flush();
        Assert.Single(d.Tracker.TakeAborted());
    }

    /// <summary>완주할 때 랩 시간이 랩 수보다 먼저 0이 되어도, 그 랩의 무효와 섹터를 잃으면 안 된다.</summary>
    [Fact]
    public void TimeResetsBeforeLapCount_KeepsFinishedLapState()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.Feed(0, 34900);
        d.Feed(0, 35050, sector: 1, lastSector: 35000);
        d.Feed(0, 74950, sector: 1, lastSector: 35000);
        d.Feed(0, 75050, sector: 2, lastSector: 40000, valid: false, pos: 0.7f);
        d.Feed(0, 107900, sector: 2, lastSector: 40000, valid: false, pos: 0.99f);
        d.Feed(0, 10, lastSector: 40000);
        d.Feed(1, 60, 108000, lastSector: 33000);
        var r = Assert.Single(d.Records);
        Assert.False(r.IsValid);
        Assert.NotNull(r.OffTrack);
        Assert.Equal([35000, 40000, 33000], r.SectorsMs!);
        Assert.True(d.Tracker.CurrentLapValid);
    }

    /// <summary>랩 시간이 한 프레임 0으로 튀었다가 돌아오면 재시작이 아니다.</summary>
    [Fact]
    public void TimeGlitch_DoesNotClearInvalid()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.Feed(0, 50000, valid: false, pos: 0.5f);
        d.Feed(0, 0, pos: 0.5f);
        d.Feed(0, 50050, pos: 0.5f);
        Assert.False(d.Tracker.CurrentLapValid);
        for (int i = 0; i < 40; i++) d.Feed(0, 50100 + i * 50, pos: 0.5f);
        Assert.Empty(d.Tracker.TakeAborted());
    }

    [Fact]
    public void PitLapFlag()
    {
        var d = new Driver();
        d.Feed(0, 0, pit: true);
        d.RunLap(0, [40000, 40000, 40000], pit: true);
        Assert.True(d.Records[0].IsPitLap);
    }

    [Fact]
    public void StartedMidLap_HasNoSectorsOrTrace()
    {
        var d = new Driver();
        d.Feed(3, 50000, 110000, sector: 1, pos: 0.5f);
        d.Feed(3, 80000, 110000, sector: 2, lastSector: 40000, pos: 0.75f);
        d.Feed(4, 10, 109000);
        var r = d.Records[0];
        Assert.Equal(109000, r.LapTimeMs);
        Assert.Null(r.SectorsMs);
        Assert.Null(r.Trace);
    }

    [Fact]
    public void LastTimeUpdatesOneFrameLate()
    {
        var d = new Driver();
        d.Feed(1, 100000, 111111, sector: 2);
        d.Feed(2, 10, 111111);              // 아직 옛 값
        Assert.Empty(d.Records);
        d.Feed(2, 60, 108500);              // 갱신됨
        Assert.Equal(108500, d.Records[0].LapTimeMs);
    }

    [Fact]
    public void LastTimeNeverChanges_UsesTimeout()
    {
        var d = new Driver();
        d.Feed(1, 100000, 108000);
        d.Feed(2, 10, 108000);              // 우연히 같은 시간
        for (int i = 0; i < 40; i++) d.Feed(2, 500, 108000);  // 2초 경과
        Assert.Single(d.Records);
        Assert.Equal(108000, d.Records[0].LapTimeMs);
    }

    [Fact]
    public void SessionRestart_Resets()
    {
        var d = new Driver();
        d.Feed(5, 30000);
        int gen = d.Tracker.SessionGeneration;
        d.Feed(0, 100);                     // 세션 재시작
        d.Feed(1, 10, 120000);
        Assert.Equal([1], d.Records.Select(r => r.LapNumber));
        Assert.Equal(gen + 1, d.Records[0].SessionGeneration);
    }

    [Fact]
    public void NoLapTime_IsSkipped()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.Feed(1, 10, Invalid);
        for (int i = 0; i < 40; i++) d.Feed(1, 500, Invalid);
        Assert.Empty(d.Records);
    }

    [Fact]
    public void FullLap_HasTraceMatchingLapTime()
    {
        var d = new Driver();
        d.Feed(0, 0);
        d.RunLap(0, [35000, 40000, 33000], step: 100);
        var trace = d.Records[0].Trace;
        Assert.NotNull(trace);
        Assert.Equal(LapTrace.DefaultPoints, trace!.Points);
        // 위치가 시간에 비례하도록 흉내 냈으므로, 절반 지점은 랩타임의 절반 근처여야 한다
        Assert.InRange(trace.TimeAt(0.5f), 53900, 54100);
        Assert.InRange(trace.TimeAt(0.999f), 107700, 108000);
    }

    [Fact]
    public void TraceOff_NoTrace()
    {
        var d = new Driver();
        d.Tracker.CollectTrace = false;
        d.Feed(0, 0);
        d.RunLap(0, [35000, 40000, 33000], step: 100);
        Assert.Null(d.Records[0].Trace);
    }

    [Fact]
    public void FormatLap()
    {
        Assert.Equal("1:48.234", Format.Lap(108234));
        Assert.Equal("35.012", Format.Lap(35012));
        Assert.Equal("−0.214", Format.Delta(-214));
        Assert.Equal("+0.079", Format.Delta(79));
    }
}
