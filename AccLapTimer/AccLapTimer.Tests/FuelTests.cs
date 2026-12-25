using AccLapTimer.Core;

namespace AccLapTimer.Tests;

/// <summary>레이스 연료 계산.</summary>
public class FuelTests
{
    private static LapRecord Rec(int n, int ms, int gen = 1, bool pit = false) => new(DateTime.Now, "monza", "car", "RACE", "p", n, ms, null, true, pit, null, gen);
    private static LapConditions Used(float? u) => new(22, 30, 2, "dry_compound", 50, u, null, null);

    [Fact]
    public void Plan_CountsLapsStartedBeforeTheClockRunsOut()
    {
        // 100초 랩, 반 바퀴 남기고 10분: 50초 뒤 통과, 남은 550초 동안 6바퀴를 더 시작한다
        var p = FuelPlan.Build(20, 3, 100_000, 600_000, 0.5, 1)!;
        Assert.Equal(6.5, p.Laps, 6); Assert.Equal(19.5, p.Need, 6); Assert.Equal(0.5, p.End, 6);
        Assert.Equal(3, p.Add);                                                              // 여유 1랩: 22.5 − 20 = 2.5 → 3
        Assert.Equal(0, FuelPlan.Build(20, 3, 100_000, 600_000, 0.5, 0)!.Add);
        // 시간이 다 됐으면 지금 랩만, 딱 떨어지면 한 바퀴를 더 세지 않는다
        Assert.Equal(0.25, FuelPlan.Build(20, 3, 100_000, 0, 0.75, 1)!.Laps, 6);
        Assert.Equal(5, FuelPlan.Build(20, 3, 100_000, 500_000, 0, 1)!.Laps, 6);
        Assert.True(FuelPlan.Build(5, 3, 100_000, 600_000, 0.5, 1)!.End < 0);
    }

    [Fact]
    public void Plan_IsEmptyWithoutUsableValues()
    {
        Assert.Null(FuelPlan.Build(20, 0, 100_000, 600_000, 0, 1));
        Assert.Null(FuelPlan.Build(20, float.NaN, 100_000, 600_000, 0, 1));
        Assert.Null(FuelPlan.Build(20, 3, 0, 600_000, 0, 1));
        Assert.Null(FuelPlan.Build(20, 3, 100_000, float.MaxValue, 0, 1));
        Assert.Null(FuelPlan.Build(20, 3, 100_000, double.NaN, 0, 1));
    }

    [Fact]
    public void Meter_PrefersThisSessionAndIgnoresOddLaps()
    {
        var m = new FuelMeter();
        Assert.Equal((2.5f, 101_000), (m.PerLap(1, 0, 2.5f), m.LapMs(1, 101_000, 99_000)));  // 첫 랩: 지난 기록
        Assert.Equal((3.1f, 99_000), (m.PerLap(1, 3.1f, 2.5f), m.LapMs(1, null, 99_000)));    // 게임 값, 예상 랩타임
        Assert.Equal(0, m.LapMs(1, null, int.MaxValue));
        m.Add(Rec(1, 130_000), Used(3.4f));
        Assert.Equal((3.4f, 130_000), (m.PerLap(1, 3.1f, 2.5f), m.LapMs(1, null, 0)));
        Assert.Equal(101_000, m.LapMs(1, 101_000, 0));                                       // 느린 첫 랩보다 지난 기록
        m.Add(Rec(2, 100_000), Used(3f)); m.Add(Rec(3, 160_000), Used(2f)); m.Add(Rec(4, 100_400), Used(3.1f));
        m.Add(Rec(5, 190_000, pit: true), Used(9f)); m.Add(Rec(6, 100_200), null);
        Assert.Equal(3.05f, m.PerLap(1, 9, 9), 3);
        Assert.Equal(100_300, m.LapMs(1, 1, 1));
        Assert.Equal((2.5f, 101_000), (m.PerLap(2, 0, 2.5f), m.LapMs(2, 101_000, 0)));       // 새 세션
    }

    [Fact]
    public void Store_FuelBaseSkipsPitLapsAndOldLaps()
    {
        string dir = Path.Combine(Path.GetTempPath(), "acc-fuel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LapStore(Path.Combine(dir, "f.db"));
            long sid = store.CreateSession(DateTime.Now, "monza", "car", "RACE");
            Assert.Equal((null, null), store.FuelBase("monza", "car"));
            for (int i = 0; i < 5; i++) store.InsertLap(Rec(i + 1, 90_000), sid, false, Used(9));          // 옛 랩
            for (int i = 0; i < 10; i++) store.InsertLap(Rec(i + 6, 100_000 + i), sid, false, Used(3));
            store.InsertLap(Rec(16, 150_000, pit: true), sid, false, Used(8));
            var (per, ms) = store.FuelBase("monza", "car");
            Assert.Equal(3f, per!.Value, 3); Assert.Equal(100_004, ms!.Value);
            Assert.Equal((null, null), store.FuelBase("spa", "car"));
        }
        finally { LapStore.ReleaseFiles(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
