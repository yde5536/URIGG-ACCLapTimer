using System.Buffers.Binary;
using System.Text;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;
using Microsoft.Data.Sqlite;

namespace AccLapTimer.Tests;

/// <summary>원래 아세토코르사(AC1): 공유 메모리 읽기, 게임 폴더의 차·서킷 이름.</summary>
public class AcTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-ac-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static void I(byte[] b, int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off), v);
    private static void F(byte[] b, int off, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(off), v);
    private static void W(byte[] b, int off, string v) => Encoding.Unicode.GetBytes(v).CopyTo(b, off);

    private static AccSnapshot Ac(Action<byte[], byte[], byte[]> fill)
    {
        var phy = new byte[AccLayout.PhysicsSize];
        var gfx = new byte[AccLayout.GraphicsSize];
        var st = new byte[AccLayout.StaticSize];
        fill(phy, gfx, st);
        return AccSharedMemory.ParseAc(phy, gfx, st);
    }

    [Fact]
    public void ParseAc_ReadsAc1Layout()
    {
        var s = Ac((phy, gfx, st) =>
        {
            I(gfx, AccLayout.Graphics.Status, AccLayout.StatusLive);
            I(gfx, AccLayout.Graphics.CompletedLaps, 3);
            I(gfx, AccLayout.Graphics.ICurrentTime, 45000);
            I(gfx, AccLayout.Graphics.ILastTime, 118500);
            I(gfx, AccLayout.Graphics.CurrentSectorIndex, 1);
            F(gfx, AccLayout.Graphics.NormalizedCarPosition, 0.4f);
            F(gfx, AcLayout.Graphics.CarCoordinates, 120.5f); F(gfx, AcLayout.Graphics.CarCoordinates + 8, -33.25f);
            I(gfx, AcLayout.Graphics.IsInPitLane, 1);
            I(gfx, AcLayout.Graphics.Flag, 2);
            I(phy, AcLayout.Physics.NumberOfTyresOut, 3);
            F(phy, AccLayout.Physics.SpeedKmh, 201);
            W(st, AccLayout.Static.Track, "ks_silverstone");
            W(st, AcLayout.Static.TrackConfiguration, "gp");
            W(st, AccLayout.Static.CarModel, "ks_porsche_911_gt3_r_2016");
            I(st, AccLayout.Static.SectorCount, 3);
            I(st, AccLayout.Static.MaxRpm, 9250);
        });
        Assert.Equal(Game.Ac, s.Game);
        Assert.Equal("ac:ks_silverstone/gp", s.Track);
        Assert.Equal("ac:ks_porsche_911_gt3_r_2016", s.Car);
        Assert.Equal((3, 45000, 118500, 1), (s.CompletedLaps, s.CurrentTimeMs, s.LastTimeMs, s.SectorIndex));
        Assert.Equal((120.5f, -33.25f), (s.X, s.Z));
        Assert.True(s.InPitLane);
        Assert.Equal(3, s.TyresOut);
        Assert.False(s.IsValidLap);   // 두 바퀴까지는 허용, 세 바퀴부터 무효
        Assert.Equal(2, s.Tele!.Flag);
        Assert.Equal(9250, s.Tele.MaxRpm);
        Assert.Equal(201f, s.Tele.Kmh);
    }

    [Fact]
    public void ParseAc_TwoTyresOut_IsStillValid_NoConfigMeansNoSlash()
    {
        var s = Ac((phy, gfx, st) =>
        {
            I(phy, AcLayout.Physics.NumberOfTyresOut, 2);
            W(st, AccLayout.Static.Track, "monza");
            W(st, AccLayout.Static.CarModel, "bmw_m3_e30");
        });
        Assert.True(s.IsValidLap);
        Assert.Equal("ac:monza", s.Track);
    }

    [Fact]
    public void ContentNames_ReadFromGameFolder_EvenBrokenModFiles()
    {
        var root = Path.Combine(_dir, "assettocorsa");
        var carUi = Path.Combine(root, "content", "cars", "my_mod_car", "ui");
        var trackUi = Path.Combine(root, "content", "tracks", "ks_silverstone", "ui", "national");
        var plainUi = Path.Combine(root, "content", "tracks", "monza", "ui");
        Directory.CreateDirectory(carUi); Directory.CreateDirectory(trackUi); Directory.CreateDirectory(plainUi);
        // 모드 파일에 흔한 것: 끝 쉼표, 따옴표 안 줄바꿈 (정식 JSON이 아니다)
        File.WriteAllText(Path.Combine(carUi, "ui_car.json"), "{\n \"name\": \"Mod Racer GT\",\n \"description\": \"line1\nline2\",\n}");
        File.WriteAllText(Path.Combine(trackUi, "ui_track.json"), "{ \"name\": \"Silverstone National\", \"tags\": [\"uk\",], }");
        File.WriteAllText(Path.Combine(plainUi, "ui_track.json"), "{ \"name\": \"Monza\" }");

        var store = new LapStore(Path.Combine(_dir, "n.db"));
        Assert.True(ContentNames.Learn(store, root, "ac:ks_silverstone/national", "ac:my_mod_car"));
        Assert.True(ContentNames.Learn(store, root, "ac:monza", "ac:no_such_car"));
        Assert.Equal("Mod Racer GT", ContentNames.Get("ac:my_mod_car"));
        Assert.Equal("Silverstone National", Format.Track("ac:ks_silverstone/national"));
        Assert.Equal("Monza", ContentNames.Get("ac:monza"));
        Assert.Null(ContentNames.Get("ac:no_such_car"));
        Assert.Equal("Black cat county", Format.Track("ac:ks_black_cat_county"));   // 모르는 서킷은 폴더 이름을 다듬어서

        // DB에 남아 다음 실행에서도 보인다
        ContentNames.Set("ac:my_mod_car", "바뀜");
        ContentNames.Load(store);
        Assert.Equal("Mod Racer GT", ContentNames.Get("ac:my_mod_car"));
    }

    [Fact]
    public void RaceByLaps_CountsRemainingLaps()
    {
        var s = Ac((phy, gfx, st) => I(gfx, AcLayout.Graphics.NumberOfLaps, 10));
        Assert.Equal(10, s.Tele!.RaceLaps);
        // 10랩 가운데 4랩을 마치고 다섯 번째 랩의 절반: 5.5랩 남음
        var p = FuelPlan.ForLaps(12, 3, 120000, 10 - 4, 0.5, 1)!;
        Assert.Equal(5.5, p.Laps, 3);
        Assert.Equal(16.5, p.Need, 3);
        Assert.Equal(8, p.Add);     // 16.5 + 여유 3 − 12 = 7.5 → 올림
        Assert.Null(FuelPlan.ForLaps(12, 3, 120000, 0, 0.5, 1));
    }

    [Fact]
    public void LapWithOtherSectorCount_KeepsNoSectors()
    {
        var store = new LapStore(Path.Combine(_dir, "s.db"));
        long sid = store.CreateSession(DateTime.Now, "ac:ks_nordschleife/tourist", "ac:car", "PRACTICE");
        store.InsertLap(new LapRecord(DateTime.Now, "ac:ks_nordschleife/tourist", "ac:car", "PRACTICE", "p", 1, 480000,
            [100000, 120000, 130000, 130000], true, false, null, 1), sid, false);
        var lap = Assert.Single(store.Laps("ac:ks_nordschleife/tourist", "ac:car", true));
        Assert.Equal(480000, lap.LapTimeMs);
        Assert.Equal([null, null, null], lap.Sectors);
    }
}
