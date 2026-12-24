using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Text;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;
using Microsoft.Data.Sqlite;

namespace AccLapTimer.Tests;

/// <summary>기록기 전체를 가짜 공유 메모리로 돌려 본다. 이름이 시험마다 달라 켜져 있는 게임과 섞이지 않는다.</summary>
public class RecorderTests : IDisposable
{
    [ModuleInitializer]
    internal static void OwnSharedMemory() => Environment.SetEnvironmentVariable("ACC_SHM_SUFFIX", $"_unit{Environment.ProcessId}");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-recorder-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class Game : IDisposable
    {
        private readonly MemoryMappedFile[] _maps = [
            MemoryMappedFile.CreateNew(AccLayout.PhysicsName, AccLayout.PhysicsSize),
            MemoryMappedFile.CreateNew(AccLayout.GraphicsName, AccLayout.GraphicsSize),
            MemoryMappedFile.CreateNew(AccLayout.StaticName, AccLayout.StaticSize)];
        private readonly byte[][] _buf = [new byte[AccLayout.PhysicsSize], new byte[AccLayout.GraphicsSize], new byte[AccLayout.StaticSize]];
        private int _packet;

        public Game()
        {
            Encoding.Unicode.GetBytes("monza").CopyTo(_buf[2], AccLayout.Static.Track);
            Encoding.Unicode.GetBytes("ferrari_296_gt3").CopyTo(_buf[2], AccLayout.Static.CarModel);
            G(AccLayout.Graphics.IsValidLap, 1);
        }

        public void G(int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(_buf[1].AsSpan(off), v);

        public void Send(int status, int completed, int cur, int last)
        {
            G(AccLayout.Graphics.Status, status); G(AccLayout.Graphics.CompletedLaps, completed);
            G(AccLayout.Graphics.ICurrentTime, cur); G(AccLayout.Graphics.ILastTime, last);
            G(AccLayout.Graphics.PacketId, ++_packet);
            BinaryPrimitives.WriteInt32LittleEndian(_buf[0].AsSpan(AccLayout.Physics.PacketId), _packet);
            for (int i = 0; i < 3; i++) { using var v = _maps[i].CreateViewAccessor(); v.WriteArray(0, _buf[i], 0, _buf[i].Length); }
        }

        public void Dispose() { foreach (var m in _maps) m.Dispose(); }
    }

    private static void Until(Func<bool> ok, int ms, string what)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!ok()) { Assert.True(DateTime.UtcNow < end, what); Thread.Sleep(20); }
    }

    private void Sql(string db, string sql)
    {
        using var c = new SqliteConnection($"Data Source={db}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>랩을 저장하다 오류가 나도 버리지 않고 다시 저장한다. 일시정지 중에 게임이 꺼지면 "일시정지"에 머물지 않는다.</summary>
    [Fact]
    public void FailedSaveIsRetried_AndGameClosedWhilePausedIsNoticed()
    {
        string db = Path.Combine(_dir, "laps.db");
        var store = new LapStore(db);
        using var game = new Game();
        using var rec = new Recorder(store);
        int errors = 0;
        rec.Error += _ => Interlocked.Increment(ref errors);
        game.Send(AccLayout.StatusLive, 0, 500, AccLayout.InvalidTime);
        rec.Start();
        Until(() => rec.State.State == GameState.Live, 5000, "주행을 알아채지 못함");
        game.Send(AccLayout.StatusLive, 0, 100000, AccLayout.InvalidTime);
        Thread.Sleep(150);

        Sql(db, "ALTER TABLE laps RENAME TO laps_hidden");
        game.Send(AccLayout.StatusLive, 1, 100, 101234);
        Until(() => errors > 0, 5000, "저장 오류가 나지 않음");
        Sql(db, "ALTER TABLE laps_hidden RENAME TO laps");
        Until(() => store.Laps("monza", "ferrari_296_gt3", includeInvalid: true).Count > 0, 5000, "랩이 사라짐");
        Thread.Sleep(300);
        Assert.Equal(101234, Assert.Single(store.Laps("monza", "ferrari_296_gt3", includeInvalid: true)).LapTimeMs);

        // 켜져 있는 게임의 일시정지는 오래 지나도 그대로
        game.Send(AccLayout.StatusPause, 1, 200, 101234);
        Until(() => rec.State.State == GameState.Pause, 3000, "일시정지를 알아채지 못함");
        Thread.Sleep((int)(Recorder.StaleSeconds * 1000) + 1500);
        Assert.Equal(GameState.Pause, rec.State.State);
        game.Dispose();
        Until(() => rec.State.State == GameState.Waiting, (int)(Recorder.StaleSeconds * 2000) + 3000, "게임이 꺼진 것을 알아채지 못함");
    }
}
