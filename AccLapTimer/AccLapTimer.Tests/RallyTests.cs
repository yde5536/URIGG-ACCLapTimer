using System.Buffers.Binary;
using System.Text;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;
using Xunit;

namespace AccLapTimer.Tests;

/// <summary>
/// 아세토코르사 랠리: 실제 측정(엘라티아, 2026-12)에서 본 모양을 흉내 낸다.
/// 상태·완주 수·숫자 시간은 0이고, 시간 글자 · 달린 거리 · 차 좌표만 바뀐다.
/// </summary>
public class RallyTests
{
    private sealed class Game
    {
        private readonly byte[] _phy = new byte[4096], _gfx = new byte[4096], _st = new byte[4096];
        private int _phyPacket, _gfxPacket;
        public double Now;
        public float Dist;
        public readonly Dictionary<string, float> Lengths = [];
        public readonly RallyAdapter Adapter;
        public readonly LapTracker Tracker = new() { RallyMode = true };
        public readonly List<LapRecord> Laps = [];
        public readonly List<AbortedLap> Aborts = [];
        public readonly List<int> Statuses = [];

        public Game()
        {
            Adapter = new RallyAdapter(k => Lengths.TryGetValue(k, out var v) ? v : null, (k, v) => Lengths[k] = v);
            Str(_st, AccLayout.Static.CarModel, "Hyundai i20N Rally2");
            Str(_st, AccLayout.Static.Track, "그리스 엘라티아");
            Str(_st, AccLayout.Static.PlayerName, "p");
        }

        private static void Str(byte[] b, int off, string s, int chars = 33)
        {
            Array.Clear(b, off, chars * 2);
            Encoding.Unicode.GetBytes(s).CopyTo(b, off);
        }

        /// <summary>0.05초 한 번: 시간 글자, 속도(km/h). gfx=false면 화면 값이 멈춘다(일시정지).</summary>
        public void Tick(string text, float kmh, bool gfx = true)
        {
            Now += 0.05;
            _phyPacket++;
            if (gfx) _gfxPacket++;
            Dist += kmh / 3.6f * 0.05f;
            BinaryPrimitives.WriteInt32LittleEndian(_phy.AsSpan(0), _phyPacket);
            BinaryPrimitives.WriteSingleLittleEndian(_phy.AsSpan(AccLayout.Physics.SpeedKmh), kmh);
            BinaryPrimitives.WriteInt32LittleEndian(_gfx.AsSpan(0), _gfxPacket);
            Str(_gfx, AccLayout.Graphics.CurrentTimeText, text, 15);
            BinaryPrimitives.WriteSingleLittleEndian(_gfx.AsSpan(AccLayout.Graphics.DistanceTraveled), Dist);
            BinaryPrimitives.WriteSingleLittleEndian(_gfx.AsSpan(256), Dist);   // 차 좌표 x
            var snap = Adapter.Convert(AccSharedMemory.Parse(_phy, _gfx, _st), Now);
            Statuses.Add(snap.Status);
            if (snap.Status is AccLayout.StatusLive or AccLayout.StatusPause)
                Laps.AddRange(Tracker.Update(Sample.From(snap), Now));
            else { Laps.AddRange(Tracker.Flush()); Tracker.Reset(); }
            Aborts.AddRange(Tracker.TakeAborted());
        }

        public static string T(int ms) => $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";

        /// <summary>stage 시간을 ms만큼 흘리며 달린다 (km/h 일정).</summary>
        public int Run(int fromMs, int ms, float kmh)
        {
            int t = fromMs;
            for (int i = 0; i < ms / 50; i++) { t += 50; Tick(T(t), kmh); }
            return t;
        }
    }

    [Fact]
    public void ParseTime_ReadsGameClock()
    {
        Assert.Equal(264273, Rally.ParseTime("04:24.273"));
        Assert.Equal(0, Rally.ParseTime("00:00.000"));
        Assert.Equal(3723456, Rally.ParseTime("1:02:03.456"));
        Assert.Null(Rally.ParseTime(""));
        Assert.Null(Rally.ParseTime("--:--"));
    }

    [Fact]
    public void Stage_RestartIsKept_PauseAndFinishAreDetected_LengthIsLearned()
    {
        var g = new Game();
        for (int i = 0; i < 20; i++) g.Tick("", 0);                          // 메뉴
        Assert.All(g.Statuses, s => Assert.Equal(AccLayout.StatusOff, s));

        g.Dist = 104;
        for (int i = 0; i < 40; i++) g.Tick("00:00.000", 20);               // 출발선으로 굴러감
        int t = g.Run(0, 20000, 108);                                         // 20초 달리다
        g.Dist = 104;
        for (int i = 0; i < 40; i++) g.Tick("00:00.000", 0);                // 재시작: 처음으로
        Assert.Empty(g.Laps);
        var ab = Assert.Single(g.Aborts);
        Assert.Equal(20000, ab.ReachedMs);
        Assert.Equal("rally:그리스 엘라티아", ab.Track);
        Assert.Equal("rally:Hyundai i20N Rally2", ab.Car);
        Assert.Equal("RALLY", ab.Session);

        float start = g.Dist;
        t = g.Run(0, 30000, 108);                                             // 30초
        for (int i = 0; i < 40; i++) g.Tick(Game.T(t), 0, gfx: false);      // 2초 일시정지: 시간도 멈춤, 화면 값도 멈춤
        Assert.Equal(AccLayout.StatusPause, g.Statuses[^1]);
        Assert.Empty(g.Laps);                                                 // 일시정지는 결승이 아니다
        t = g.Run(t, 30000, 108);                                             // 30초 더 → 60초에 결승
        float finish = g.Dist;
        for (int i = 0; i < 60; i++) g.Tick(Game.T(t), 90);                  // 결승 뒤: 시간 글자는 멈추고 차는 달린다

        var lap = Assert.Single(g.Laps);
        Assert.Equal(60000, lap.LapTimeMs);
        Assert.True(lap.IsValid);
        Assert.False(lap.IsPitLap);
        Assert.NotNull(lap.Trace);                                            // 처음 달린 스테이지도 주행 기록이 남는다 (진행률을 결승 거리로 맞춤)
        Assert.InRange(lap.Trace!.TimeAt(0.5f), 28000, 32000);                // 속도가 일정하니 절반 지점은 약 30초
        Assert.Null(lap.SectorsMs);                                           // 길이를 몰랐던 첫 완주: 섹터는 저장할 때 주행 기록으로 구한다
        Assert.Single(g.Aborts);                                              // 결승은 재시작이 아니다
        Assert.InRange(g.Lengths["rally:그리스 엘라티아"], finish - start - 5, finish - start + 5);

        // 두 번째 완주: 길이를 알아서 섹터(거리 3등분)를 달리며 잰다
        g.Dist = 104;
        for (int i = 0; i < 40; i++) g.Tick("00:00.000", 0);
        t = g.Run(0, 57000, 108 * 60 / 57f);
        for (int i = 0; i < 60; i++) g.Tick(Game.T(t), 90);
        Assert.Equal(2, g.Laps.Count);
        Assert.Equal(57000, g.Laps[1].LapTimeMs);
        Assert.NotNull(g.Laps[1].SectorsMs);
        Assert.All(g.Laps[1].SectorsMs!, s => Assert.InRange(s, 18000, 20000));
        Assert.Single(g.Aborts);
    }

    [Fact]
    public void Names_ShowStageAndCarWithoutPrefix()
    {
        Assert.Equal("그리스 엘라티아 (랠리)", Format.Track("rally:그리스 엘라티아"));
        Assert.Equal("스테이지", Format.Session("RALLY"));
        Assert.True(Rally.IsRally("rally:x"));
        Assert.False(Rally.IsRally("monza"));
    }
}
