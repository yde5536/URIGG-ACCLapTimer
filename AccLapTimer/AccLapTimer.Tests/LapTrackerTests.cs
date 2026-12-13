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
            bool valid = true, bool pit = false, float pos = 0, string track = "monza")
        {
            Now += 0.05;
            Records.AddRange(Tracker.Update(new Sample(AccLayout.StatusLive, "PRACTICE", laps, t, last, sector, lastSector,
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
