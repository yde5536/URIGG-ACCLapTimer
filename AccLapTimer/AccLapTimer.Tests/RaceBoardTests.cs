using System.Text;
using AccLapTimer.Core;

namespace AccLapTimer.Tests;

public class RaceBoardTests
{
    /// <summary>시험용 레이스: 차마다 출발 위치(바퀴)와 랩타임(초)을 주면 일정한 속도로 달린다. 0.1초마다 보낸다.</summary>
    private sealed class Sim
    {
        public readonly RaceBoard Board = new();
        public readonly Dictionary<int, (double Start, double Lap)> Cars = [];
        public readonly Dictionary<int, int> Loc = [];
        public double T, Wall;
        public int Type = 10, Phase = 5;
        public bool Paused;
        public List<int>? Final;               // 끝난 뒤의 순위 (게임은 더 바꾸지 않는다)

        public double U(int id) => Cars[id].Start + T / Cars[id].Lap;

        public void Run(double sec)
        {
            for (int i = 0; i < Math.Round(sec * 10); i++)
            {
                if (!Paused) T += 0.1;
                Wall += 0.1;
                Board.OnSession(new BcSession(0, 0, Type, Phase, 1), Wall);
                var order = Final ?? Cars.Keys.OrderByDescending(U).ToList();
                foreach (var (id, (_, lap)) in Cars)
                {
                    double u = U(id), laps = Math.Max(0, Math.Floor(u));
                    Board.OnCar(new BcCar(id, 0, 1, Loc.GetValueOrDefault(id, 1), 150, order.IndexOf(id) + 1, (float)(u - Math.Floor(u)), (int)laps,
                        (int)(lap * 1000), (int)(lap * 1000)), Wall);
                }
            }
        }

        public Sim Add(int id, double start, double lap, string name = "")
        {
            Cars[id] = (start, lap);
            Board.OnEntry(new BcEntry(id, 32, "", id, 0, [name.Length > 0 ? name : "C" + id]));
            return this;
        }
    }

    private static double Num(string s) => double.Parse(s.Replace("−", "-"), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void ReusedCarNumber_AsksForTheNewName()
    {
        var b = new RaceBoard();
        bool Car(double wall) => b.OnCar(new BcCar(7, 0, 1, 1, 150, 1, 0.5f, 1, null, null), wall);
        void Name(string n) => b.OnEntry(new BcEntry(7, 32, "", 7, 0, [n]));
        Name("먼저 있던 사람");
        Assert.False(Car(0));                 // 처음 보는 차: 명단을 다시 받는다
        Name("먼저 있던 사람");
        Assert.True(Car(1));
        Assert.True(Car(4));
        Assert.False(Car(20));                // 나갔다가 같은 번호로 다시 나타남: 다른 사람일 수 있다
        Assert.False(Car(20.1));              // 새 명단이 올 때까지 계속 묻는다
        Name("새로 온 사람");
        Assert.True(Car(20.2));
    }

    [Fact]
    public void GapIsTimeBetweenPassingTheSamePoint()
    {
        // 100초짜리 랩에서 0.03바퀴 앞 = 3.0초
        var s = new Sim().Add(1, 0.50, 100).Add(2, 0.53, 100).Add(3, 0.48, 100);
        s.Run(30);
        var v = s.Board.View(1, 3);
        Assert.Equal(["", "C2", "나", "C3", ""], v.Rel.Select(r => r.Name));      // 한쪽에 다 몰려도 자리가 있게 빈 줄을 둔다
        Assert.Equal(-3.0, Num(v.Rel[1].Gap), 1);
        Assert.Equal(2.0, Num(v.Rel[3].Gap), 1);
        Assert.Equal(["", "+3.0", "+5.0"], v.Std.Select(r => r.Gap));
        Assert.Equal("2위 / 3", v.RelNote);
    }

    [Fact]
    public void GapHoldsAcrossTheStartLine()
    {
        var s = new Sim().Add(1, 0.90, 100).Add(2, 0.93, 100);
        s.Run(5);
        for (int i = 0; i < 80; i++)          // 앞차가 넘고, 내가 넘고, 그 뒤까지
        {
            s.Run(0.2);
            var v = s.Board.View(1, 2);
            Assert.InRange(Num(v.Rel[1].Me ? v.Rel[0].Gap : ""), -3.15, -2.85);
            Assert.Equal(0, v.Rel[0].Lap);
            Assert.Equal("+3.0", v.Std[1].Gap);
        }
    }

    [Fact]
    public void LappedCarsAreMarkedAndStandingsShowLaps()
    {
        var s = new Sim().Add(1, 5.50, 100).Add(2, 4.52, 100).Add(3, 6.48, 100);
        s.Run(10);
        var v = s.Board.View(1, 3);
        Assert.Equal(-1, v.Rel.Single(r => r.Name == "C2").Lap);      // 바로 앞에 있지만 한 바퀴 뒤진 차
        Assert.StartsWith("−2", v.Rel.Single(r => r.Name == "C2").Gap);
        Assert.Equal(1, v.Rel.Single(r => r.Name == "C3").Lap);       // 바로 뒤에 있지만 한 바퀴 앞선 차
        Assert.Equal("+1랩", v.Std.Single(r => r.Name == "C2").Gap);
    }

    [Fact]
    public void TrendAppearsAfterOneLapWithTheRightSign()
    {
        // 앞차는 한 바퀴에 1초 느리고(줄어듦 = 유리), 뒤차는 1초 빠르다(줄어듦 = 불리)
        var s = new Sim().Add(1, 0.5, 100).Add(2, 0.6, 101).Add(3, 0.4, 99);
        for (int i = 0; i < 40; i++) { s.Run(0.5); s.Board.View(1, 3); }
        Assert.All(s.Board.View(1, 3).Rel, r => Assert.Null(r.Trend));
        for (int i = 0; i < 220; i++) { s.Run(0.5); s.Board.View(1, 3); }
        var v = s.Board.View(1, 3);
        var (a, b) = (v.Rel.Single(r => r.Name == "C2"), v.Rel.Single(r => r.Name == "C3"));
        Assert.InRange(a.Trend!.Value, -1.25f, -0.8f); Assert.True(a.TrendGood);
        Assert.InRange(b.Trend!.Value, -1.25f, -0.8f); Assert.False(b.TrendGood);
    }

    [Fact]
    public void PauseDoesNotGrowGaps()
    {
        var s = new Sim().Add(1, 0.50, 100).Add(2, 0.53, 100);
        s.Run(20); s.Paused = true; s.Run(60);
        Assert.InRange(Num(s.Board.View(1, 2).Rel[0].Gap), -3.2, -2.8);
        s.Paused = false; s.Run(1);
        Assert.InRange(Num(s.Board.View(1, 2).Rel[0].Gap), -3.2, -2.8);
        s.Run(20);
        Assert.InRange(Num(s.Board.View(1, 2).Rel[0].Gap), -3.2, -2.8);
    }

    [Fact]
    public void RollingStartFromBehindTheLineDoesNotShowLappedCars()
    {
        var s = new Sim { Phase = 3 }.Add(1, -0.04, 100).Add(2, -0.02, 100).Add(3, -0.06, 100);
        s.Run(0.5);
        s.Phase = 5;
        for (int i = 0; i < 60; i++)
        {
            s.Run(0.2);
            var v = s.Board.View(1, 3);
            Assert.All(v.Rel, r => Assert.Equal(0, r.Lap));
            Assert.DoesNotContain(v.Std, r => r.Gap.Contains('랩'));
        }
        Assert.Equal(["", "C2", "나", "C3", ""], s.Board.View(1, 3).Rel.Select(r => r.Name));
    }

    [Fact]
    public void PitCarIsTaggedAndParkedCarIsHiddenInPractice()
    {
        var s = new Sim { Type = 0 }.Add(1, 0.50, 100).Add(2, 0.53, 100).Add(3, 0.55, 100);
        s.Loc[2] = 2;
        s.Run(5);
        Assert.True(s.Board.View(1, 3).Rel.Single(r => r.Name == "C2").Pit);
        s.Board.OnCar(new BcCar(3, 0, 1, 2, 0, 2, 0.6f, 0, null, null), s.Wall);
        Assert.DoesNotContain(s.Board.View(1, 3).Rel, r => r.Name == "C3");
        // 연습에서는 최고 랩의 차이
        Assert.All(s.Board.View(1, 3).Std.Skip(1), r => Assert.True(r.Gap is "" or "+0.000"));
    }

    [Fact]
    public void StandingsShowTopThreeAndNeighbours()
    {
        var s = new Sim();
        for (int i = 1; i <= 20; i++) s.Add(i, 2 - i * 0.01, 100);
        s.Run(10);
        var v = s.Board.View(10, 2);
        Assert.Equal([1, 2, 3, 8, 9, 10, 11, 12], v.Std.Select(r => r.Pos));
        Assert.Equal(8, v.Std.Single(r => r.Jump).Pos);
        Assert.Equal(5, v.Rel.Length);
        // 앞에 한 대도 없어도 내 줄은 가운데
        var one = new Sim().Add(1, 0.5, 100).Add(2, 0.45, 100);
        one.Run(1);
        Assert.Equal([false, true, false], one.Board.View(1, 3).Rel.Select(r => r.Me));
    }

    [Fact]
    public void RestartingTheRaceClearsLaps()
    {
        var s = new Sim().Add(1, 5.50, 100).Add(2, 5.52, 100);
        s.Run(10);
        s.Cars[1] = (0.10 - s.T / 100, 100); s.Cars[2] = (0.14 - s.T / 100, 100);
        s.Run(5);
        var v = s.Board.View(1, 3);
        Assert.All(v.Rel, r => Assert.Equal(0, r.Lap));
        Assert.InRange(Num(v.Rel[0].Gap), -4.2, -3.8);
        Assert.InRange(Num(v.Std[1].Gap), 3.8, 4.2);
    }

    [Fact]
    public void FinishedRaceKeepsTheFinishGaps()
    {
        var s = new Sim().Add(1, 2.95, 100).Add(2, 2.98, 100).Add(3, 1.97, 100);
        s.Run(1.9); s.Run(0.3);
        s.Phase = 6; s.Final = [2, 1, 3];
        s.Run(20);
        s.Loc[2] = 2;                       // 1위가 느려져도 간격은 그대로
        s.Cars[2] = (s.U(2) - s.T / 900, 900);
        s.Run(30);
        Assert.Equal(["", "+3.0", "+1랩"], s.Board.View(1, 3).Std.Select(r => r.Gap));
    }

    [Fact]
    public void NoTableWhenAlone() { var s = new Sim().Add(1, 0, 100); s.Run(1); Assert.Same(OverlayView.None, s.Board.View(1, 3)); }

    [Fact]
    public void ReadsCarAndEntryPackets()
    {
        using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
        void Lap(int t) { w.Write(t); w.Write((ushort)7); w.Write((ushort)0); w.Write((byte)3); for (int i = 0; i < 3; i++) w.Write(int.MaxValue); w.Write(0); }
        w.Write((byte)3); w.Write((ushort)7); w.Write((ushort)1); w.Write((byte)2); w.Write((byte)5); w.Write(1f); w.Write(2f); w.Write(3f);
        w.Write((byte)1); w.Write((ushort)211); w.Write((ushort)4); w.Write((ushort)4); w.Write((ushort)5); w.Write(0.25f); w.Write((ushort)9); w.Write(-120);
        Lap(107900); Lap(int.MaxValue); Lap(5000);
        Assert.Equal(new BcCar(7, 1, 2, 1, 211, 4, 0.25f, 9, 107900, null), BcWire.Parse(ms.ToArray()));
        Assert.Null(BcWire.Parse(ms.ToArray()[..40]));                 // 잘린 묶음

        ms.SetLength(0);
        w.Write((byte)6); w.Write((ushort)7); w.Write((byte)32); BcWire.Str(w, "팀"); w.Write(51); w.Write((byte)0); w.Write((byte)0); w.Write((ushort)2); w.Write((byte)2);
        foreach (var (f, l, s) in new[] { ("Marco", "Rossi", "ROS"), ("길동", "홍", "HON") })
        { BcWire.Str(w, f); BcWire.Str(w, l); BcWire.Str(w, s); w.Write((byte)3); w.Write((ushort)2); }
        var e = Assert.IsType<BcEntry>(BcWire.Parse(ms.ToArray()));
        Assert.Equal((7, 32, "팀", 51), (e.Id, e.Model, e.Team, e.Number));
        Assert.Equal(["M. Rossi", "홍길동"], e.Names);
    }

    [Fact]
    public void ReadsGameConfigInEitherEncoding()
    {
        const string j = "{\n  \"updListenerPort\": 9000,\n  \"connectionPassword\": \"asd\",\n  \"commandPassword\": \"\"\n}";
        Assert.Equal(new BcConfig(9000, "asd"), BcConfig.Parse(Encoding.Unicode.GetBytes(j)));
        Assert.Equal(new BcConfig(9000, "asd"), BcConfig.Parse(Encoding.UTF8.GetBytes(j)));
        Assert.Null(BcConfig.Parse(Encoding.UTF8.GetBytes(j.Replace("9000", "0"))));
        Assert.Null(BcConfig.Parse([1, 2, 3]));
    }
}
