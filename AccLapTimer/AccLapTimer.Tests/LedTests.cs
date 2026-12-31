using System.Buffers.Binary;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Tests;

/// <summary>LED 패널: 옆 차 판정, 무엇을 먼저 보일지, 패널로 보내는 순서.</summary>
public class LedTests
{
    private static readonly DateTime At = new(2026, 12, 23, 21, 34, 0);

    /// <summary>한 방향으로 달리며 옆 차를 놓고 판정한다. ahead·side는 내 차 기준 (side + = 오른쪽).</summary>
    private static (Side L, Side R) Run(double heading, double ahead, double side, double y = 0, double kmh = 180, bool active = true, bool onlyBeside = false)
    {
        var sp = new Spotter();
        double dx = Math.Cos(heading), dz = Math.Sin(heading);
        for (int i = 0; i < 20; i++)
        {
            double x = 500 + dx * i, z = -300 + dz * i;
            var c = new CarSpot((float)(x + dx * ahead - dz * side), (float)y, (float)(z + dz * ahead + dx * side));
            sp.Update([c], (float)x, 0, (float)z, (float)kmh, active, onlyBeside, i * 0.02);
        }
        return (sp.Left, sp.Right);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2.5)] [InlineData(-1.7)] [InlineData(Math.PI)]
    public void Spotter_SideDoesNotDependOnHeading(double h)
    {
        Assert.Equal((Side.Clear, Side.Beside), Run(h, 0, 3));
        Assert.Equal((Side.Beside, Side.Clear), Run(h, 0, -3));
        Assert.Equal((Side.Near, Side.Clear), Run(h, -8, -3));
    }

    [Fact]
    public void Spotter_NorthIsUp_EastIsRight()
    {
        // 지도와 같은 좌표: 북쪽(Z가 줄어드는 쪽)으로 달릴 때 X가 큰 차는 오른쪽
        var sp = new Spotter();
        for (int i = 0; i < 20; i++) sp.Update([new CarSpot(3, 0, -i)], 0, 0, -i, 150, true, false, i * 0.02);
        Assert.Equal((Side.Clear, Side.Beside), (sp.Left, sp.Right));
    }

    [Fact]
    public void Spotter_IgnoresCarsThatAreNotBesideMe()
    {
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, -6, 0.3));       // 바로 뒤에 붙은 차
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, 8, 3));           // 앞에 보이는 차
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, 0, 9));           // 옆 도로
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, 0, 3, y: 7));     // 다리 위
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, 0, 3, kmh: 20));  // 서 있을 때 (출발 그리드)
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, 0, 3, active: false));
        Assert.Equal((Side.Clear, Side.Clear), Run(0.4, -8, 3, onlyBeside: true));   // 출발 직후
        Assert.Equal((Side.Clear, Side.Beside), Run(0.4, 0, 3, onlyBeside: true));
    }

    [Fact]
    public void Spotter_HoldsBrieflyThenClears()
    {
        var sp = new Spotter();
        for (int i = 0; i < 20; i++) sp.Update([new CarSpot(i, 0, 3)], i, 0, 0, 180, true, false, i * 0.02);
        Assert.Equal(Side.Beside, sp.Right);
        sp.Update([], 21, 0, 0, 180, true, false, 0.45);
        Assert.Equal(Side.Beside, sp.Right);
        sp.Update([], 40, 0, 0, 180, true, false, 0.9);
        Assert.Equal(Side.Clear, sp.Right);
    }

    /// <summary>미리보기 상황을 t초까지 돌린다.</summary>
    private static List<LedImage> Play(string name, double until = LedDemo.Seconds)
    {
        var p = new LedPanel();
        var res = new List<LedImage>();
        for (double t = 0; t < until; t += 0.033) res.Add(p.Next(LedDemo.Input(name, t, At), t));
        return res;
    }

    [Fact]
    public void EveryDemoShowsWhatItSays()
    {
        void Has(string name, string label) => Assert.Contains(Play(name), i => i.Label.Contains(label));
        Has("left", "왼쪽 차 붙는 중"); Has("left", "왼쪽 차 나란히"); Has("right", "오른쪽 차 나란히"); Has("both", "양쪽에 차");
        Has("yellow", "노란 깃발"); Has("yellow", "초록 깃발"); Has("yellowcar", "노란 깃발 + 왼쪽 차 나란히"); Has("blue", "파란 깃발 + 기어");
        Has("checkered", "체커"); Has("invalid", "랩 무효"); Has("shift", "변속"); Has("sector", "섹터 빠름"); Has("sector", "섹터 느림");
        Has("pit", "피트"); Has("fuel", "연료"); Has("clock", "시계 21:34");
        Assert.DoesNotContain(Play("left"), i => i.Label.Contains("오른쪽") || i.Label.Contains("양쪽"));
        foreach (var n in LedDemo.Names) Assert.All(Play(n), i => Assert.Contains(i.Rgb, b => b > 0));
    }

    [Fact]
    public void NewSignals_ShowWhatTheySay()
    {
        void Has(string name, string label) => Assert.Contains(Play(name), i => i.Label.Contains(label));
        Has("yellowsector", "섹터 2 노란 깃발 + 기어"); Has("yellowsector", "섹터 1·3 노란 깃발"); Has("red", "빨간 깃발"); Has("pitspeed", "리미터 꺼짐");
        Has("pitexit", "피트 출구 · 뒤에 빠른 차"); foreach (var s in new[] { "앞", "뒤", "왼쪽", "오른쪽" }) Has("damage", "손상: " + s);
        Assert.DoesNotContain(Play("shift"), i => i.Label.Contains("손상") || i.Label.Contains("출구"));
    }

    [Fact]
    public void FlagWave_GoesFromNearlyOffToFull()
    {
        // 새 깃발은 화면 가득 물결친다: 골은 거의 꺼지고 띠는 최대로 켜져야 전류 제한 안에서 또렷하다
        var p = new LedPanel();
        for (double t = 0; t < 0.5; t += 0.05)
        {
            var img = p.Next(LedDemo.Input("red", 1, At), t);
            var r = Enumerable.Range(0, 64).Select(i => (int)img.At(i % 8, i / 8).Item1).ToArray();
            Assert.InRange(r.Max(), 235, 255);
            Assert.InRange(r.Min(), 1, 20);
        }
    }

    [Fact]
    public void GearInsideFlagFrame_DoesNotMergeWithFrame()
    {
        // 하얀 깃발 테두리 안의 하얀 숫자가 한 덩어리로 보이던 문제: 숫자는 켜져 있되 테두리와 다른 색이어야 한다
        var p = new LedPanel();
        LedImage img = new();
        for (double t = 0; t < 4; t += 0.05) img = p.Next(LedDemo.Input("white", t, At), t);
        Assert.Contains("하얀 깃발 + 기어 5", img.Label);
        Assert.Equal(((byte)255, (byte)255, (byte)255), img.At(0, 0));
        Assert.Equal(((byte)153, (byte)153, (byte)153), img.At(1, 1));
        Assert.Equal(((byte)0, (byte)0, (byte)0), img.At(4, 2));
        // 최대 회전수에 가까워 숫자가 노래져도 노란 테두리와 섞이지 않는다
        var i = LedDemo.Input("yellow", 4, At);
        i = i with { Tele = i.Tele! with { Rpm = 7200 } };
        p = new LedPanel(); p.Next(i, 0); img = p.Next(i, 4);
        Assert.Contains("노란 깃발 + 기어", img.Label);
        Assert.NotEqual(img.At(0, 0), img.At(1, 1));
        Assert.NotEqual(((byte)0, (byte)0, (byte)0), img.At(1, 1));
    }

    [Fact]
    public void GearStyles()
    {
        LedImage Draw(string demo, int rpm, GearStyle style)
        {
            var i = LedDemo.Input(demo, 4, At);
            i = i with { Tele = i.Tele! with { Rpm = rpm }, Opt = LedOptions.Default with { Gear = style } };
            var p = new LedPanel(); p.Next(i, 0);
            return p.Next(i, 4);
        }
        // 5 = 맨 윗줄과 맨 아랫줄의 가운데가 모두 켜지는 숫자. 최대 8000rpm
        var solid = Draw("blue", 5000, GearStyle.Solid);
        Assert.Equal(solid.At(3, 1), solid.At(3, 6));
        var fade = Draw("blue", 5000, GearStyle.Fade);
        Assert.Equal(((byte)255, (byte)255, (byte)255), fade.At(3, 1));
        Assert.InRange(fade.At(3, 6).R, 60, 80);
        for (int y = 2; y <= 6; y++)      // 아래로 갈수록 어두워지고, 켜진 칸은 빠지지 않는다
            Assert.True(Row(fade, y) < Row(fade, y - 1) && Row(fade, y) > 0);
        // 회전수만큼 차오르기: 낮으면 흐린 흰색, 높으면 아래부터 색
        Assert.Equal(((byte)56, (byte)56, (byte)56), Draw("blue", 3000, GearStyle.Fill).At(3, 6));
        var high = Draw("blue", 7600, GearStyle.Fill);
        Assert.Equal(((byte)0, (byte)255, (byte)40), high.At(3, 6));
        Assert.Equal(((byte)255, (byte)0, (byte)0), high.At(3, 1));
        // 테두리와 같은 색일 때는 그라데이션 없이 통째로 어둡게
        var white = Draw("white", 5000, GearStyle.Fade);
        Assert.Equal(white.At(3, 1), white.At(3, 6));
        Assert.Equal((byte)153, white.At(3, 1).R);

        static int Row(LedImage img, int y) => Enumerable.Range(1, 6).Max(x => (int)img.At(x, y).R);
    }

    [Fact]
    public void ModulesCanBeTurnedOff()
    {
        (string Demo, string Module, string Label)[] all = [("left", "spotter", "차"), ("shift", "gear", "기어"), ("sector", "sector", "섹터"), ("invalid", "invalid", "무효"),
            ("pit", "limiter", "리미터"), ("pitspeed", "pitspeed", "꺼짐"), ("pitexit", "pitexit", "출구"), ("damage", "damage", "손상"), ("fuel", "fuel", "연료")];
        Assert.Equal(LedOptions.Modules.Order(), all.Select(a => a.Module).Order());
        foreach (var (demo, module, label) in all)
        {
            var p = new LedPanel();
            var opt = LedOptions.Default with { Off = new HashSet<string> { module } };
            for (double t = 0; t < LedDemo.Seconds; t += 0.05) Assert.DoesNotContain(label, p.Next(LedDemo.Input(demo, t, At) with { Opt = opt }, t).Label);
        }
        var q = new LedPanel();                                             // 기어를 꺼도 깃발은 나오고 이름에 "+"가 남지 않는다
        for (double t = 0; t < 5; t += 0.05) Assert.False(q.Next(LedDemo.Input("blue", t, At) with { Opt = LedOptions.Default with { Off = new HashSet<string> { "gear" } } }, t).Label.Contains('+'));
    }

    [Fact]
    public void Damage_IgnoresOldDamageAndRepairs()
    {
        var p = new LedPanel();
        var i = LedDemo.Input("none", 0, At);
        string At_(float[] d, double t) => p.Next(i with { Tele = i.Tele! with { Damage = d } }, t).Label;
        Assert.DoesNotContain("손상", At_([50, 0, 0, 0], 0));                // 처음부터 있던 손상
        Assert.DoesNotContain("손상", At_([0, 0, 0, 0], 1));                 // 고침
        Assert.Contains("손상: 왼쪽", At_([0, 0, 20, 5], 2));
        Assert.DoesNotContain("손상", At_([0, 0, 20, 5], 6));
    }

    [Fact]
    public void EveryArtKey_StartsFromBuiltIn_AndOwnArtReplacesIt()
    {
        string only = string.Concat(Enumerable.Repeat("010203", 64));
        foreach (var key in LedPanel.ArtKeys)
        {
            var a = LedPanel.BuiltIn(key);
            Assert.True(a.Ok, key);
            Assert.Contains(a.Frames, f => f.Any(c => c != '0'));
            Assert.Contains(key, LedDemo.Names);
            if (a.Frames.Count > 1) Assert.True(a.Frames.Distinct().Count() > 1, key);
            var opt = LedOptions.Default with { Art = new Dictionary<string, LedArt> { [key] = new() { Frames = [only] } } };
            var p = new LedPanel(); bool shown = false;
            for (double t = 0; t < LedDemo.Seconds; t += 0.05) shown |= Convert.ToHexString(p.Next(LedDemo.Input(key, t, At) with { Opt = opt }, t).Rgb) == only;
            Assert.True(shown, key);
        }
        Assert.False(new LedArt { Frames = ["zz"] }.Ok);
        Assert.False(new LedArt { Frames = [] }.Ok);
        Assert.False(new LedArt { Fps = 0, Frames = [only] }.Ok);
    }

    [Fact]
    public void SharedMemory_ReadsFlagsAndDamage()
    {
        var phy = new byte[AccLayout.PhysicsSize]; var gfx = new byte[AccLayout.GraphicsSize]; var st = new byte[AccLayout.StaticSize];
        BinaryPrimitives.WriteInt32LittleEndian(gfx.AsSpan(1508), 1);        // globalYellow2
        BinaryPrimitives.WriteInt32LittleEndian(gfx.AsSpan(1528), 1);        // globalRed
        BinaryPrimitives.WriteSingleLittleEndian(phy.AsSpan(232), 12.5f);    // carDamage[2]
        var t = AccSharedMemory.Parse(phy, gfx, st).Tele!;
        Assert.Equal((2, true, 12.5f), (t.YellowSectors, t.RedFlag, t.Damage![2]));
    }

    [Theory]
    [InlineData("left", -1)] [InlineData("right", 1)]
    public void ArrowMovesTowardTheCar(string name, int dir)
    {
        // 가운데 줄에서 가장 밝은 점이 움직이는 쪽을 센다
        var frames = Play(name).Where(i => i.Label.Contains("나란히")).ToList();
        int toward = 0, away = 0; int? last = null;
        foreach (var f in frames)
        {
            int[] on = Enumerable.Range(0, 8).Where(x => f.At(x, 3).R == 255).ToArray();
            if (on.Length != 1) { last = null; continue; }
            if (last is int l && on[0] != l) { if (Math.Sign(on[0] - l) == dir && Math.Abs(on[0] - l) <= 2) toward++; else if (Math.Abs(on[0] - l) <= 2) away++; }
            last = on[0];
        }
        Assert.True(toward > 10 && away == 0, $"차 쪽 {toward}, 반대쪽 {away}");
        // 화살표 끝(가운데 줄)이 차 쪽으로 가장 앞서 있다
        var g = frames.First(f => Enumerable.Range(0, 8).Count(x => f.At(x, 3).R == 255) == 1 && Enumerable.Range(0, 8).Count(x => f.At(x, 1).R == 255) == 1
            && Math.Abs(X(f, 3) - X(f, 1)) == 2);
        Assert.Equal(dir, Math.Sign(X(g, 3) - X(g, 1)));
        static int X(LedImage i, int y) => Enumerable.Range(0, 8).First(x => i.At(x, y).R == 255);
    }

    [Fact]
    public void InvalidLap_OnlyWhenItTurnsInvalidOnTrack()
    {
        var p = new LedPanel();
        LedInput In(bool valid, int lap, bool pit = false) => LedDemo.Input("pitless", 0, At) with
        { State = new LiveState(GameState.Live, "monza", "", "RACE", LapNumber: lap, CurrentMs: 60000, LapValid: valid, PitLap: pit) };
        Assert.DoesNotContain("무효", p.Next(In(false, 3), 0).Label);        // 처음부터 무효였던 랩
        Assert.DoesNotContain("무효", p.Next(In(true, 4), 1).Label);
        Assert.Contains("무효", p.Next(In(false, 4), 2).Label);
        Assert.DoesNotContain("무효", p.Next(In(false, 4), 5).Label);        // 잠깐만
        p.Next(In(true, 5, pit: true), 6);
        Assert.DoesNotContain("무효", p.Next(In(false, 5, pit: true), 7).Label);
    }

    [Fact]
    public void NotDriving_ClockOrDark()
    {
        var p = new LedPanel();
        var menu = new LedInput(new LiveState(GameState.Waiting), null, null, At, false);
        Assert.All(p.Next(menu, 0).Rgb, b => Assert.Equal(0, b));
        Assert.Contains(p.Next(menu with { ShowClock = true }, 0).Rgb, b => b > 0);
    }

    [Fact]
    public void Wire_RotateZigzagBrightnessAndPacket()
    {
        var img = new LedImage();
        img.Set(0, 0, (200, 0, 0)); img.Set(7, 0, (0, 200, 0)); img.Set(0, 1, (0, 0, 200));
        int Pos(byte[] w, int ch) => Enumerable.Range(0, 64).Single(i => w[i * 3 + ch] > 0);
        var a = LedWire.Map(img, 0, false, 50);
        Assert.Equal((0, 7, 8), (Pos(a, 0), Pos(a, 1), Pos(a, 2)));
        Assert.Equal(100, a[0]);
        Assert.Equal(15, Pos(LedWire.Map(img, 0, true, 50), 2));           // 둘째 줄은 거꾸로
        Assert.Equal((7, 63), (Pos(LedWire.Map(img, 1, false, 50), 0), Pos(LedWire.Map(img, 1, false, 50), 1)));   // 시계 방향 90도
        Assert.Equal(63, Pos(LedWire.Map(img, 2, false, 50), 0));
        Assert.Equal(56, Pos(LedWire.Map(img, 3, false, 50), 0));
        var p = LedWire.Packet(a);
        Assert.Equal((195, 0xA5, 0x5A), (p.Length, p[0], p[1]));
        Assert.Equal((byte)a.Sum(b => b), p[^1]);
    }

    [Fact]
    public void SharedMemory_ReadsOtherCars()
    {
        var phy = new byte[AccLayout.PhysicsSize]; var gfx = new byte[AccLayout.GraphicsSize]; var st = new byte[AccLayout.StaticSize];
        void I(int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(gfx.AsSpan(off), v);
        void F(int off, float v) => BinaryPrimitives.WriteSingleLittleEndian(gfx.AsSpan(off), v);
        I(AccLayout.Graphics.ActiveCars, 3); I(AccLayout.Graphics.PlayerCarId, 8);
        for (int i = 0; i < 3; i++) I(AccLayout.Graphics.CarId + i * 4, 7 + i);
        F(AccLayout.Graphics.CarCoordinates, 10); F(AccLayout.Graphics.CarCoordinates + 4, 1); F(AccLayout.Graphics.CarCoordinates + 8, 20);
        F(AccLayout.Graphics.CarCoordinates + 12, 13); F(AccLayout.Graphics.CarCoordinates + 16, 2); F(AccLayout.Graphics.CarCoordinates + 20, 21);
        var t = AccSharedMemory.Parse(phy, gfx, st).Tele!;
        Assert.Equal((13f, 2f, 21f), (t.X, t.Y, t.Z));
        Assert.Equal([new CarSpot(10, 1, 20, 7)], t.Others!);                  // 나와 빈 칸(0,0)은 뺀다
    }
}
