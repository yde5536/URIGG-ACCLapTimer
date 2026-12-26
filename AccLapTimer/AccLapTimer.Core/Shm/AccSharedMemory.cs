using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace AccLapTimer.Core.Shm;

/// <summary>휴대폰 대시보드에 보여 줄 값 (차 상태·보조 장치·연료·날씨). 랩 기록에는 쓰지 않는다.</summary>
public sealed record AccTelemetry(
    int Gear, int Rpm, int MaxRpm, float Fuel, float MaxFuel, float FuelPerLap, float FuelLaps,
    float[] TyrePsi, float[] TyreTemp, float[] BrakeTemp, double BrakeBias,
    int Tc, int TcCut, int Abs, int EngineMap, bool PitLimiter,
    float AirTemp, float RoadTemp, int Grip, float Rain, int Flag, float Kmh,
    float SessionLeftMs, int GameDeltaMs, int EstimatedMs, int LastMs, int BestMs, int ActiveCars, float X, float Z,
    float Y = 0, CarSpot[]? Others = null, bool InPitLane = false,
    int YellowSectors = 0, bool RedFlag = false, float[]? Damage = null, int MyCarId = -1,
    int RaceLaps = 0);

/// <summary>다른 차 한 대의 위치 (m). 옆 차 알림에 쓴다.</summary>
public readonly record struct CarSpot(float X, float Y, float Z, int Id = 0);

/// <summary>한 번 읽은 공유 메모리 값 (필요한 것만).</summary>
public sealed record AccSnapshot(
    int PhysicsPacket, int GraphicsPacket, int Status, int Session,
    int CompletedLaps, int CurrentTimeMs, int LastTimeMs, int BestTimeMs,
    int SectorIndex, int LastSectorMs, bool InPit, bool InPitLane, bool IsValidLap,
    float Position, float X, float Z, float SpeedKmh, float Gas, float Brake,
    string Tyre, string Track, string Car, string Player, int SectorCount, int RacePosition = 0, string Surname = "",
    AccTelemetry? Tele = null, Game Game = Game.Acc, int TyresOut = 0);

/// <summary>
/// ACC 공유 메모리를 읽기 전용으로 연다.
/// OpenFileMappingW는 매핑이 "이미 있을 때만" 성공하므로, 실패하면 게임이 꺼져 있다는 뜻이다.
/// (CreateFileMapping 계열로 열면 게임이 꺼져 있어도 빈 매핑을 새로 만들어 버려서 구분이 안 된다.)
/// </summary>
public sealed class AccSharedMemory : IDisposable
{
    private const uint FileMapRead = 0x0004;

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);

    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr handle, uint access, uint offHigh, uint offLow, UIntPtr bytes);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr view);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private sealed class Page(IntPtr handle, IntPtr view, int size)
    {
        public readonly byte[] Buffer = new byte[size];

        // 게임이 계속 쓰는 메모리를 직접 보면 읽는 도중 값이 바뀔 수 있어, 한 번에 복사해서 쓴다.
        public byte[] Read() { Marshal.Copy(view, Buffer, 0, Buffer.Length); return Buffer; }

        public void Close() { UnmapViewOfFile(view); CloseHandle(handle); }
    }

    private Page? _physics, _graphics, _static;
    private int _outFrames;   // AC1: 바퀴가 트랙 밖으로 나간 채 이어진 읽기 횟수

    public bool IsOpen => _physics != null;

    public bool TryOpen()
    {
        if (IsOpen) return true;
        var p = OpenPage(AccLayout.PhysicsName, AccLayout.PhysicsSize);
        var g = p == null ? null : OpenPage(AccLayout.GraphicsName, AccLayout.GraphicsSize);
        var s = g == null ? null : OpenPage(AccLayout.StaticName, AccLayout.StaticSize);
        if (p == null || g == null || s == null)
        {
            // 일부만 열렸다면 모두 닫는다. 반쯤 열린 채로 두면 핸들이 샌다.
            p?.Close(); g?.Close(); s?.Close();
            return false;
        }
        (_physics, _graphics, _static) = (p, g, s);
        return true;
    }

    private static Page? OpenPage(string name, int size)
    {
        var handle = OpenFileMappingW(FileMapRead, false, name);
        if (handle == IntPtr.Zero) return null;
        // 길이 0 = 매핑 전체. 실제 ACC 매핑은 우리가 읽는 범위보다 크다.
        var view = MapViewOfFile(handle, FileMapRead, 0, 0, UIntPtr.Zero);
        if (view == IntPtr.Zero) { CloseHandle(handle); return null; }
        return new Page(handle, view, size);
    }

    /// <summary>
    /// 게임이 꺼져도 우리가 핸들을 쥐고 있으면 매핑이 남아 옛 값이 계속 보인다.
    /// 게임 종료를 감지했을 때 닫아 줘야 다음 TryOpen()으로 다시 켜졌는지 알 수 있다.
    /// </summary>
    public void Close()
    {
        _physics?.Close(); _graphics?.Close(); _static?.Close();
        _physics = _graphics = _static = null;
    }

    public void Dispose() => Close();

    public AccSnapshot Read(Game game = Game.Acc)
    {
        if (!IsOpen) throw new InvalidOperationException("공유 메모리가 열려 있지 않습니다.");
        if (game == Game.Acc) return Parse(_physics!.Read(), _graphics!.Read(), _static!.Read());
        var s = ParseAc(_physics!.Read(), _graphics!.Read(), _static!.Read());
        // 한 번 튄 값으로 랩을 무효로 만들지 않게, 두 번 연달아(약 40ms) 나가 있어야 무효로 본다
        _outFrames = s.TyresOut > AcLayout.TyresOutAllowed ? _outFrames + 1 : 0;
        return s with { IsValidLap = _outFrames < 2 };
    }

    /// <summary>AC1 바이트 배열에서 스냅샷을 만든다. 유효 랩은 바퀴 이탈 수로만 판단한다 (연속 여부는 Read가 본다).</summary>
    public static AccSnapshot ParseAc(byte[] phy, byte[] gfx, byte[] st)
    {
        int I(byte[] b, int off) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(off));
        float F(byte[] b, int off) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(off));
        float[] F4(byte[] b, int off) => [F(b, off), F(b, off + 4), F(b, off + 8), F(b, off + 12)];

        string track = WStr(st, AccLayout.Static.Track), config = WStr(st, AcLayout.Static.TrackConfiguration);
        string car = WStr(st, AccLayout.Static.CarModel);
        int sectors = I(st, AccLayout.Static.SectorCount);
        int tyresOut = I(phy, AcLayout.Physics.NumberOfTyresOut);
        float x = F(gfx, AcLayout.Graphics.CarCoordinates), z = F(gfx, AcLayout.Graphics.CarCoordinates + 8);
        int maxRpm = I(st, AccLayout.Static.MaxRpm);
        float bb = F(phy, AccLayout.Physics.BrakeBias);
        // AC1에는 없는 값(보조 장치 단계·랩당 연료·노면·비·게임 델타)은 0으로 둔다
        var tele = new AccTelemetry(
            Gear: I(phy, AccLayout.Physics.Gear), Rpm: I(phy, AccLayout.Physics.Rpm), MaxRpm: maxRpm,
            Fuel: F(phy, AccLayout.Physics.Fuel), MaxFuel: F(st, AccLayout.Static.MaxFuel), FuelPerLap: 0, FuelLaps: 0,
            TyrePsi: F4(phy, AccLayout.Physics.WheelsPressure), TyreTemp: F4(phy, AccLayout.Physics.TyreCoreTemp),
            BrakeTemp: F4(phy, AccLayout.Physics.BrakeTemp), BrakeBias: bb > 0 ? Math.Round(bb * 100, 1) : 0,
            Tc: 0, TcCut: 0, Abs: 0, EngineMap: 0, PitLimiter: I(phy, AccLayout.Physics.PitLimiterOn) != 0,
            AirTemp: F(phy, AccLayout.Physics.AirTemp), RoadTemp: F(phy, AccLayout.Physics.RoadTemp),
            Grip: -1, Rain: 0, Flag: I(gfx, AcLayout.Graphics.Flag), Kmh: F(phy, AccLayout.Physics.SpeedKmh),
            SessionLeftMs: F(gfx, AccLayout.Graphics.SessionTimeLeft), GameDeltaMs: 0, EstimatedMs: 0,
            LastMs: I(gfx, AccLayout.Graphics.ILastTime), BestMs: I(gfx, AccLayout.Graphics.IBestTime),
            ActiveCars: I(st, AccLayout.Static.NumCars), X: x, Z: z,
            InPitLane: I(gfx, AcLayout.Graphics.IsInPitLane) != 0 || I(gfx, AccLayout.Graphics.IsInPit) != 0,
            RaceLaps: I(gfx, AcLayout.Graphics.NumberOfLaps));
        return new AccSnapshot(
            PhysicsPacket: I(phy, AccLayout.Physics.PacketId),
            GraphicsPacket: I(gfx, AccLayout.Graphics.PacketId),
            Status: I(gfx, AccLayout.Graphics.Status),
            Session: I(gfx, AccLayout.Graphics.Session),
            CompletedLaps: I(gfx, AccLayout.Graphics.CompletedLaps),
            CurrentTimeMs: I(gfx, AccLayout.Graphics.ICurrentTime),
            LastTimeMs: I(gfx, AccLayout.Graphics.ILastTime),
            BestTimeMs: I(gfx, AccLayout.Graphics.IBestTime),
            SectorIndex: I(gfx, AccLayout.Graphics.CurrentSectorIndex),
            LastSectorMs: I(gfx, AccLayout.Graphics.LastSectorTime),
            InPit: I(gfx, AccLayout.Graphics.IsInPit) != 0,
            InPitLane: I(gfx, AcLayout.Graphics.IsInPitLane) != 0,
            IsValidLap: tyresOut <= AcLayout.TyresOutAllowed,
            Position: F(gfx, AccLayout.Graphics.NormalizedCarPosition),
            X: x, Z: z,
            SpeedKmh: F(phy, AccLayout.Physics.SpeedKmh),
            Gas: F(phy, AccLayout.Physics.Gas), Brake: F(phy, AccLayout.Physics.Brake),
            Tyre: WStr(gfx, AccLayout.Graphics.TyreCompound),
            Track: track.Length == 0 ? "" : AcLayout.Prefix + track + (config.Length > 0 ? "/" + config : ""),
            Car: car.Length == 0 ? "" : AcLayout.Prefix + car,
            Player: string.Join(" ", new[] { WStr(st, AccLayout.Static.PlayerName), WStr(st, AccLayout.Static.PlayerSurname) }
                .Where(v => v.Length > 0)),
            SectorCount: sectors is >= 1 and <= 10 ? sectors : 3,
            RacePosition: I(gfx, AccLayout.Graphics.RacePosition),
            Surname: WStr(st, AccLayout.Static.PlayerSurname),
            Tele: tele, Game: Game.Ac, TyresOut: tyresOut);
    }

    /// <summary>바이트 배열에서 스냅샷을 만든다. 테스트에서도 같은 함수를 쓴다.</summary>
    public static AccSnapshot Parse(byte[] phy, byte[] gfx, byte[] st)
    {
        int I(byte[] b, int off) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(off));
        float F(byte[] b, int off) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(off));

        // 플레이어 차의 좌표: carID 목록에서 playerCarID와 같은 칸을 찾는다. 없으면 0번(혼자 달릴 때).
        int player = I(gfx, AccLayout.Graphics.PlayerCarId);
        int active = Math.Clamp(I(gfx, AccLayout.Graphics.ActiveCars), 0, AccLayout.Graphics.MaxCars);
        int idx = 0;
        for (int i = 0; i < active; i++)
            if (I(gfx, AccLayout.Graphics.CarId + i * 4) == player) { idx = i; break; }
        int coord = AccLayout.Graphics.CarCoordinates + idx * 12;

        int sectors = I(st, AccLayout.Static.SectorCount);
        return new AccSnapshot(
            PhysicsPacket: I(phy, AccLayout.Physics.PacketId),
            GraphicsPacket: I(gfx, AccLayout.Graphics.PacketId),
            Status: I(gfx, AccLayout.Graphics.Status),
            Session: I(gfx, AccLayout.Graphics.Session),
            CompletedLaps: I(gfx, AccLayout.Graphics.CompletedLaps),
            CurrentTimeMs: I(gfx, AccLayout.Graphics.ICurrentTime),
            LastTimeMs: I(gfx, AccLayout.Graphics.ILastTime),
            BestTimeMs: I(gfx, AccLayout.Graphics.IBestTime),
            SectorIndex: I(gfx, AccLayout.Graphics.CurrentSectorIndex),
            LastSectorMs: I(gfx, AccLayout.Graphics.LastSectorTime),
            InPit: I(gfx, AccLayout.Graphics.IsInPit) != 0,
            InPitLane: I(gfx, AccLayout.Graphics.IsInPitLane) != 0,
            IsValidLap: I(gfx, AccLayout.Graphics.IsValidLap) != 0,
            Position: F(gfx, AccLayout.Graphics.NormalizedCarPosition),
            X: F(gfx, coord), Z: F(gfx, coord + 8),
            SpeedKmh: F(phy, AccLayout.Physics.SpeedKmh),
            Gas: F(phy, AccLayout.Physics.Gas), Brake: F(phy, AccLayout.Physics.Brake),
            Tyre: WStr(gfx, AccLayout.Graphics.TyreCompound),
            Track: WStr(st, AccLayout.Static.Track),
            Car: WStr(st, AccLayout.Static.CarModel),
            Player: string.Join(" ", new[] { WStr(st, AccLayout.Static.PlayerName), WStr(st, AccLayout.Static.PlayerSurname) }
                .Where(x => x.Length > 0)),
            // 가끔 0이 들어올 수 있어, 그때는 ACC 기본값 3을 쓴다.
            SectorCount: sectors is >= 1 and <= 10 ? sectors : 3,
            RacePosition: I(gfx, AccLayout.Graphics.RacePosition),
            Surname: WStr(st, AccLayout.Static.PlayerSurname),
            Tele: ParseTele(phy, gfx, st, F(gfx, coord), F(gfx, coord + 8)) with
            {
                MyCarId = player, Y = F(gfx, coord + 4), Others = OtherCars(gfx, active, idx),
                InPitLane = I(gfx, AccLayout.Graphics.IsInPitLane) != 0 || I(gfx, AccLayout.Graphics.IsInPit) != 0,
                YellowSectors = Enumerable.Range(0, 3).Sum(k => I(gfx, AccLayout.Graphics.GlobalYellow1 + k * 4) != 0 ? 1 << k : 0),
                RedFlag = I(gfx, AccLayout.Graphics.GlobalRed) != 0,
                Damage = [.. Enumerable.Range(0, 4).Select(k => F(phy, AccLayout.Physics.CarDamage + k * 4))],
            });
    }

    private static CarSpot[] OtherCars(byte[] gfx, int active, int me)
    {
        if (active <= 1) return [];
        var list = new List<CarSpot>(active - 1);
        for (int i = 0; i < active; i++)
        {
            if (i == me) continue;
            int at = AccLayout.Graphics.CarCoordinates + i * 12;
            float F(int off) => BinaryPrimitives.ReadSingleLittleEndian(gfx.AsSpan(at + off));
            var c = new CarSpot(F(0), F(4), F(8), BinaryPrimitives.ReadInt32LittleEndian(gfx.AsSpan(AccLayout.Graphics.CarId + i * 4)));
            if (c.X != 0 || c.Z != 0) list.Add(c);       // 0,0 = 빈 칸 (트랙에 없는 차)
        }
        return [.. list];
    }

    private static AccTelemetry ParseTele(byte[] phy, byte[] gfx, byte[] st, float x, float z)
    {
        int I(byte[] b, int off) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(off));
        float F(byte[] b, int off) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(off));
        float[] F4(byte[] b, int off) => [F(b, off), F(b, off + 4), F(b, off + 8), F(b, off + 12)];

        // 최대 rpm: 정적 값이 없으면 지금 차의 값
        int maxRpm = I(st, AccLayout.Static.MaxRpm);
        if (maxRpm <= 0) maxRpm = I(phy, AccLayout.Physics.CurrentMaxRpm);
        float bb = F(phy, AccLayout.Physics.BrakeBias);
        string car = WStr(st, AccLayout.Static.CarModel);
        return new AccTelemetry(
            Gear: I(phy, AccLayout.Physics.Gear), Rpm: I(phy, AccLayout.Physics.Rpm), MaxRpm: maxRpm,
            Fuel: F(phy, AccLayout.Physics.Fuel), MaxFuel: F(st, AccLayout.Static.MaxFuel),
            FuelPerLap: F(gfx, AccLayout.Graphics.FuelXLap), FuelLaps: F(gfx, AccLayout.Graphics.FuelEstimatedLaps),
            TyrePsi: F4(phy, AccLayout.Physics.WheelsPressure), TyreTemp: F4(phy, AccLayout.Physics.TyreCoreTemp),
            BrakeTemp: F4(phy, AccLayout.Physics.BrakeTemp),
            BrakeBias: bb > 0 ? Math.Round(bb * 100 + AccLayout.BrakeBiasOffset(car), 1) : 0,
            Tc: I(gfx, AccLayout.Graphics.Tc), TcCut: I(gfx, AccLayout.Graphics.TcCut), Abs: I(gfx, AccLayout.Graphics.Abs),
            EngineMap: I(gfx, AccLayout.Graphics.EngineMap) + 1, PitLimiter: I(phy, AccLayout.Physics.PitLimiterOn) != 0,
            AirTemp: F(phy, AccLayout.Physics.AirTemp), RoadTemp: F(phy, AccLayout.Physics.RoadTemp),
            Grip: I(gfx, AccLayout.Graphics.TrackGripStatus), Rain: F(gfx, AccLayout.Graphics.RainIntensity),
            Flag: I(gfx, AccLayout.Graphics.Flag), Kmh: F(phy, AccLayout.Physics.SpeedKmh),
            SessionLeftMs: F(gfx, AccLayout.Graphics.SessionTimeLeft),
            GameDeltaMs: I(gfx, AccLayout.Graphics.IDeltaLapTime), EstimatedMs: I(gfx, AccLayout.Graphics.IEstimatedLapTime),
            LastMs: I(gfx, AccLayout.Graphics.ILastTime), BestMs: I(gfx, AccLayout.Graphics.IBestTime),
            ActiveCars: Math.Max(I(gfx, AccLayout.Graphics.ActiveCars), I(st, AccLayout.Static.NumCars)),
            X: x, Z: z);
    }

    /// <summary>wchar_t[33] 문자열 읽기 (UTF-16, NUL에서 끊는다).</summary>
    public static string WStr(byte[] b, int off)
    {
        var s = Encoding.Unicode.GetString(b, off, AccLayout.Static.StringChars * 2);
        int nul = s.IndexOf('\0');
        return (nul >= 0 ? s[..nul] : s).Trim();
    }
}
