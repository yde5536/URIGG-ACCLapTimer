// 테스트용 가짜 ACC.
// ACC와 같은 이름의 공유 메모리를 만들고, 가상 서킷을 도는 주행 데이터를 흉내 낸다.
// 게임 없이 기록기의 대기 → 감지 → 랩 기록 → 주행 기록(도미넌스) → 게임 종료 감지 흐름을 확인하려고 만든 것이다.
//
//   dotnet run --project FakeAcc -- --laps 4 --speed 25
//   --ac : 원래 아세토코르사(AC1) 형식으로 쓴다 (좌표·피트 레인·깃발 위치가 다르고, 유효 랩 대신 트랙 밖 바퀴 수)
//   --config 레이아웃 : AC1 서킷 레이아웃 (예: gp)
//
// 실제 ACC가 켜져 있으면 같은 이름을 덮어쓰게 되므로 실행을 거부한다.
// 게임이 켜진 상태에서 테스트하려면 기록기와 가짜 ACC 모두에 ACC_SHM_SUFFIX=_test 를 설정한다.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AccLapTimer.Core.Shm;

int laps = 4; double speed = 25; bool cumulative = false; string track = "monza", car = "ferrari_296_gt3";
bool restarts = false, traffic = false; int udpPort = 0, session = 0; bool practice = false; bool ac = false; string config = "";
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--laps": laps = int.Parse(args[++i]); break;
        case "--speed": speed = double.Parse(args[++i]); break;
        case "--cumulative-sectors": cumulative = true; break;
        case "--track": track = args[++i]; break;
        case "--car": car = args[++i]; break;
        case "--traffic": traffic = true; break;     // 옆 차 알림 확인용: 왼쪽과 오른쪽으로 번갈아 붙는 차 한 대
        case "--race": udpPort = int.Parse(args[++i]); break;   // 이 포트로 방송용 연결을 받아 20대 레이스를 흉내 낸다 (비밀번호 "test")
        case "--session": session = int.Parse(args[++i]); break;   // 0 연습, 2 레이스 (다른 차 없이)
        case "--practice": practice = true; break;              // --race와 함께: 레이스 대신 연습 세션
        case "--restarts": restarts = true; break;   // 랩 2는 유효인 채로, 랩 3은 무효가 된 뒤 한 번씩 차고로 돌아가 다시 시작
        case "--ac": ac = true; break;
        case "--config": config = args[++i]; break;
    }
}

var phyPage = FakePage.Create(AccLayout.PhysicsName, AccLayout.PhysicsSize);
var gfxPage = FakePage.Create(AccLayout.GraphicsName, AccLayout.GraphicsSize);
var stPage = FakePage.Create(AccLayout.StaticName, AccLayout.StaticSize);
if (phyPage == null || gfxPage == null || stPage == null)
{
    Console.Error.WriteLine("ACC 공유 메모리가 이미 있습니다. 실제 ACC(또는 다른 가짜 ACC)가 켜져 있으면 데이터를 덮어쓰게 되므로 실행하지 않습니다.");
    Console.Error.WriteLine("게임이 켜진 채로 테스트하려면 ACC_SHM_SUFFIX=_test 를 설정하세요.");
    phyPage?.Dispose(); gfxPage?.Dispose(); stPage?.Dispose();
    return 1;
}

var phy = phyPage.Buffer; var gfx = gfxPage.Buffer; var st = stPage.Buffer;
int packet = 0;
void I(byte[] b, int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off), v);
void F(byte[] b, int off, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(off), v);
void W(byte[] b, int off, string v) { Array.Clear(b, off, 66); Encoding.Unicode.GetBytes(v).CopyTo(b, off); }
void Flush()
{
    packet++;
    I(phy, AccLayout.Physics.PacketId, packet); I(gfx, AccLayout.Graphics.PacketId, packet);
    phyPage.Write(); gfxPage.Write(); stPage.Write();
}
void Idle(double seconds, int status)
{
    I(gfx, AccLayout.Graphics.Status, status);
    var sw = Stopwatch.StartNew();
    while (sw.Elapsed.TotalSeconds < seconds) { Flush(); Thread.Sleep(50); }
}

// 게임마다 위치가 다른 필드
int gCoord = ac ? AcLayout.Graphics.CarCoordinates : AccLayout.Graphics.CarCoordinates;
int gPitLane = ac ? AcLayout.Graphics.IsInPitLane : AccLayout.Graphics.IsInPitLane;
int gFlag = ac ? AcLayout.Graphics.Flag : AccLayout.Graphics.Flag;
// AC1은 유효 랩 값이 없다: 트랙 밖으로 나간 바퀴 수를 쓴다 (나갔다가 게임 시간 5초 뒤 돌아온다)
void SetValid(bool valid) { if (ac) I(phy, AcLayout.Physics.NumberOfTyresOut, valid ? 0 : 3); else I(gfx, AccLayout.Graphics.IsValidLap, valid ? 1 : 0); }
// AC1 구조에 없는 ACC 전용 칸은 쓰지 않는다 (AC1에서는 다른 값의 자리라서)
void AccOnlyI(int off, int v) { if (!ac) I(gfx, off, v); }
void AccOnlyF(int off, float v) { if (!ac) F(gfx, off, v); }

var path = TrackPath.Build();
var rnd = new Random(7);
FakeRace? race = null;
try
{
    Console.WriteLine("메뉴 상태 (3초)");
    Idle(3, AccLayout.StatusOff);

    W(st, AccLayout.Static.Track, track); W(st, AccLayout.Static.CarModel, car);
    if (ac) W(st, AcLayout.Static.TrackConfiguration, config);
    W(st, AccLayout.Static.PlayerName, "Test"); W(st, AccLayout.Static.PlayerSurname, "Driver"); I(st, AccLayout.Static.SectorCount, 3);
    I(gfx, AccLayout.Graphics.Session, udpPort > 0 && !practice ? 2 : session);
    if (udpPort > 0) { I(gfx, AccLayout.Graphics.PlayerCarId, FakeRace.Me); I(gfx, AccLayout.Graphics.CarId, FakeRace.Me); race = new FakeRace(udpPort, speed, practice); }
    I(gfx, AccLayout.Graphics.ILastTime, AccLayout.InvalidTime); I(gfx, AccLayout.Graphics.IBestTime, AccLayout.InvalidTime);
    SetValid(true);
    AccOnlyI(AccLayout.Graphics.ActiveCars, 1);
    W(gfx, AccLayout.Graphics.TyreCompound, "dry_compound");
    // 대시보드용 고정 값 (보조 장치·날씨·연료)
    I(st, AccLayout.Static.MaxRpm, 8000); F(st, AccLayout.Static.MaxFuel, 120); I(st, AccLayout.Static.NumCars, 25);
    AccOnlyI(AccLayout.Graphics.Tc, 3); AccOnlyI(AccLayout.Graphics.TcCut, 2); AccOnlyI(AccLayout.Graphics.Abs, 2); AccOnlyI(AccLayout.Graphics.EngineMap, 0);
    F(phy, AccLayout.Physics.BrakeBias, 0.775f); F(phy, AccLayout.Physics.AirTemp, 22); F(phy, AccLayout.Physics.RoadTemp, 31);
    AccOnlyI(AccLayout.Graphics.TrackGripStatus, 2); AccOnlyF(AccLayout.Graphics.FuelXLap, 3.21f);
    var drive = Stopwatch.StartNew();
    // 기어·rpm은 속도에서 흉내 낸다: 40km/h마다 한 단, 단 안에서 4000→8000rpm (96% 넘으면 변속 표시)
    void Dash(double kmh, bool braking, int t, int lapMs, bool yellow)
    {
        double gameMs = drive.Elapsed.TotalMilliseconds * speed;
        int gear = Math.Clamp(1 + (int)((kmh - 60) / 40), 1, 6);
        double inBand = Math.Clamp((kmh - (60 + (gear - 1) * 40)) / 40, 0, 1);
        I(phy, AccLayout.Physics.Gear, gear + 1);
        I(phy, AccLayout.Physics.Rpm, (int)(4000 + 4000 * inBand));
        float fuel = (float)Math.Max(0, 42.3 - gameMs / 108000 * 3.21);
        F(phy, AccLayout.Physics.Fuel, fuel);
        AccOnlyF(AccLayout.Graphics.FuelEstimatedLaps, fuel / 3.21f);
        bool byLaps = ac && session == 2;      // AC1 레이스는 랩 수로 정한 것으로
        if (byLaps) I(gfx, AcLayout.Graphics.NumberOfLaps, laps);
        F(gfx, AccLayout.Graphics.SessionTimeLeft, byLaps ? 0 : (float)Math.Max(0, 25 * 60000 - gameMs));
        double wave = Math.Sin(gameMs / 9000);
        for (int k = 0; k < 4; k++)
        {
            F(phy, AccLayout.Physics.WheelsPressure + k * 4, (float)(27.2 + 0.3 * wave + (k < 2 ? 0.3 : -0.2)));
            F(phy, AccLayout.Physics.TyreCoreTemp + k * 4, (float)(82 + 9 * wave + (k == 3 ? 12 : k * 2)));
            F(phy, AccLayout.Physics.BrakeTemp + k * 4, (float)((k < 2 ? 420 : 320) + (braking ? 90 : 0) + 20 * wave));
        }
        I(gfx, gFlag, yellow ? 2 : 0);
        if (traffic)                             // 10초마다: 섹터 2 노란 깃발 3초, 그 뒤 왼쪽 손상
        {
            double u = drive.Elapsed.TotalSeconds;
            I(gfx, AccLayout.Graphics.GlobalYellow1 + 4, u % 10 < 3 ? 1 : 0);
            F(phy, AccLayout.Physics.CarDamage + 8, (int)((u + 5) / 10) * 15);
        }
        AccOnlyI(AccLayout.Graphics.IEstimatedLapTime, lapMs);
        AccOnlyI(AccLayout.Graphics.IDeltaLapTime, (int)(t * 0.002));
    }
    I(gfx, AccLayout.Graphics.Status, AccLayout.StatusLive);
    int completed = 0, best = AccLayout.InvalidTime;

    // 랩 0 = 피트에서 나가는 아웃랩, 이후 플라잉 랩. 랩마다 빠른 구간이 다르게 속도 분포를 바꾼다.
    for (int lap = 0; lap <= laps; lap++)
    {
        double target = lap == 0 ? 125000 : 108000 - lap * 60 + rnd.Next(-350, 350);
        double phase = rnd.NextDouble();
        var profile = LapProfile.Build(target, p => (lap == 0 && p < 0.15 ? 0.45 : 1.0) * (1 + 0.035 * Math.Sin(2 * Math.PI * (3 * p + phase))));
        int lapMs = profile.LapMs;
        int[] cums = [profile.TimeAt(0.33), profile.TimeAt(0.70), lapMs];
        int[] sectors = [cums[0], cums[1] - cums[0], cums[2] - cums[1]];
        int? invalidAt = lap == 2 ? rnd.Next(20000, 80000) : null;   // 2번 랩은 트랙 이탈
        Console.WriteLine($"랩 {lap + 1} 시작 (예정 {lapMs} ms, 섹터 [{string.Join(", ", sectors)}]{(invalidAt.HasValue ? ", 무효 예정" : "")})");

        int sector = 0;
        I(gfx, AccLayout.Graphics.CurrentSectorIndex, 0);
        int stopAt = !restarts ? -1 : lap == 1 ? lapMs * 2 / 5 : lap == 2 && invalidAt.HasValue ? invalidAt.Value + 8000 : -1;
        var sw = Stopwatch.StartNew();
        while (true)
        {
            int t = (int)(sw.Elapsed.TotalMilliseconds * speed);
            if (stopAt > 0 && t >= stopAt)
            {
                Console.WriteLine($"  {t} ms에서 차고로 돌아가 다시 시작");
                // 실제 핫랩처럼: 차는 출발 자리로 옮겨지고, 랩 시간은 출발선까지 계속 흐르다가 0이 된다
                for (int from = t; t < from + 20000; t = (int)(sw.Elapsed.TotalMilliseconds * speed))
                {
                    double rp = 0.9 + 0.099 * (t - from) / 20000;
                    var (rx, rz) = path.At(rp);
                    I(gfx, AccLayout.Graphics.ICurrentTime, t); F(gfx, AccLayout.Graphics.NormalizedCarPosition, (float)rp);
                    F(gfx, AccLayout.Graphics.CarCoordinates, (float)rx); F(gfx, AccLayout.Graphics.CarCoordinates + 8, (float)rz);
                    Flush();
                    Thread.Sleep(10);
                }
                I(gfx, AccLayout.Graphics.ICurrentTime, 0); I(gfx, AccLayout.Graphics.IsValidLap, 1);
                I(gfx, AccLayout.Graphics.CurrentSectorIndex, 0); F(gfx, AccLayout.Graphics.NormalizedCarPosition, 0);
                sector = 0; stopAt = -1;
                Flush();
                sw.Restart();
                continue;
            }
            if (t >= lapMs) break;
            double p = profile.PositionAt(t);
            if (race != null) { race.MyU = lap + p; I(gfx, AccLayout.Graphics.RacePosition, race.MyPosition); }
            var (x, z) = path.At(p);
            int sec = p < 0.33 ? 0 : p < 0.70 ? 1 : 2;
            if (sec != sector)
            {
                I(gfx, AccLayout.Graphics.LastSectorTime, cumulative ? cums[sec - 1] : sectors[sec - 1]);
                I(gfx, AccLayout.Graphics.CurrentSectorIndex, sec);
                sector = sec;
            }
            if (invalidAt.HasValue && t >= invalidAt) SetValid(ac && t > invalidAt + 5000);   // AC1: 5초(게임 시간) 뒤 트랙으로 돌아오면 바퀴 수가 0으로
            I(gfx, AccLayout.Graphics.ICurrentTime, t);
            I(gfx, gPitLane, lap == 0 && p < 0.12 ? 1 : 0);
            F(gfx, AccLayout.Graphics.NormalizedCarPosition, (float)p);
            F(gfx, gCoord, (float)x); F(gfx, gCoord + 8, (float)z);
            if (traffic)
            {
                // 5초 주기(실제 시간): 앞 절반은 왼쪽, 뒤 절반은 오른쪽에 나란히
                var (nx, nz) = path.At(Math.Min(1, p + 0.001));
                double hx = nx - x, hz = nz - z, hl = Math.Max(1e-6, Math.Sqrt(hx * hx + hz * hz));
                double side = drive.Elapsed.TotalSeconds % 5 < 2.5 ? -3 : 3;
                I(gfx, AccLayout.Graphics.ActiveCars, 2);
                I(gfx, AccLayout.Graphics.PlayerCarId, 1001); I(gfx, AccLayout.Graphics.CarId, 1001); I(gfx, AccLayout.Graphics.CarId + 4, 1002);
                F(gfx, AccLayout.Graphics.CarCoordinates + 12, (float)(x - hz / hl * side)); F(gfx, AccLayout.Graphics.CarCoordinates + 20, (float)(z + hx / hl * side));
            }
            double v = profile.SpeedAt(p);
            F(phy, AccLayout.Physics.SpeedKmh, (float)(120 + 140 * v));
            F(phy, AccLayout.Physics.Gas, v > 0.6 ? 1f : 0.4f); F(phy, AccLayout.Physics.Brake, v < 0.4 ? 0.8f : 0f);
            Dash(120 + 140 * v, v < 0.4, t, lapMs, lap == 2 && invalidAt.HasValue && t >= invalidAt);
            Flush();
            Thread.Sleep(15);
        }
        // 결승선 통과: 완주 랩 수와 직전 랩타임 갱신
        completed++;
        best = Math.Min(best, lapMs);
        I(gfx, AccLayout.Graphics.CompletedLaps, completed); I(gfx, AccLayout.Graphics.RacePosition, race?.MyPosition ?? 1);
        I(gfx, AccLayout.Graphics.ILastTime, lapMs); I(gfx, AccLayout.Graphics.IBestTime, best);
        I(gfx, AccLayout.Graphics.LastSectorTime, sectors[2]);
        I(gfx, AccLayout.Graphics.CurrentSectorIndex, 0);
        I(gfx, AccLayout.Graphics.ICurrentTime, 0);
        SetValid(true);
        F(gfx, AccLayout.Graphics.NormalizedCarPosition, 0);
        Flush();
    }

    Console.WriteLine("메뉴로 복귀 (3초) 후 종료");
    Idle(3, AccLayout.StatusOff);
}
finally
{
    race?.Dispose(); phyPage.Dispose(); gfxPage.Dispose(); stPage.Dispose();
    Console.WriteLine("가짜 ACC 종료 (기록기는 약 5초 뒤 게임 종료를 감지해야 함)");
}
return 0;

/// <summary>쓰기용 공유 메모리 한 장.</summary>
sealed class FakePage : IDisposable
{
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr attrs, uint protect, uint sizeHigh, uint sizeLow, string name);
    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr handle, uint access, uint offHigh, uint offLow, UIntPtr bytes);
    [DllImport("kernel32")] private static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);

    private readonly IntPtr _handle, _view;
    public byte[] Buffer { get; }

    private FakePage(IntPtr handle, IntPtr view, int size) { _handle = handle; _view = view; Buffer = new byte[size]; }

    public static FakePage? Create(string name, int size)
    {
        var h = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, 0x04 /*PAGE_READWRITE*/, 0, (uint)size, name);
        if (h == IntPtr.Zero) return null;
        // 같은 이름이 이미 있으면 "기존 것"을 돌려준다 = 실제 ACC가 켜져 있다는 뜻. 덮어쓰지 않도록 중단.
        if (Marshal.GetLastWin32Error() == 183 /*ERROR_ALREADY_EXISTS*/) { CloseHandle(h); return null; }
        var v = MapViewOfFile(h, 0xF001F /*FILE_MAP_ALL_ACCESS*/, 0, 0, (UIntPtr)size);
        if (v == IntPtr.Zero) { CloseHandle(h); return null; }
        return new FakePage(h, v, size);
    }

    public void Write() => Marshal.Copy(Buffer, 0, _view, Buffer.Length);

    public void Dispose() { UnmapViewOfFile(_view); CloseHandle(_handle); }
}

/// <summary>한 랩의 속도 분포: 위치 → 시간, 시간 → 위치 변환.</summary>
sealed class LapProfile
{
    private const int N = 4000;
    private readonly double[] _cum = new double[N + 1];   // 위치 i/N 까지 걸린 시간(ms)
    private readonly Func<double, double> _speed;
    public int LapMs { get; }

    private LapProfile(double targetMs, Func<double, double> speed)
    {
        _speed = speed;
        for (int i = 0; i < N; i++) _cum[i + 1] = _cum[i] + 1.0 / BaseSpeed((i + 0.5) / N);
        double scale = targetMs / _cum[N];
        for (int i = 0; i <= N; i++) _cum[i] *= scale;
        LapMs = (int)Math.Round(_cum[N]);
    }

    // 가상 서킷의 기본 속도: 코너(세 군데)에서 느려진다. 랩마다 다른 변화(speed)를 곱한다.
    private double BaseSpeed(double p) =>
        (0.55 + 0.45 * Math.Pow(Math.Cos(Math.PI * 3 * p), 2)) * _speed(p);

    public static LapProfile Build(double targetMs, Func<double, double> speed) => new(targetMs, speed);

    public int TimeAt(double p) => (int)Math.Round(_cum[Math.Clamp((int)(p * N), 0, N)]);

    public double PositionAt(int t)
    {
        int lo = 0, hi = N;
        while (lo < hi) { int mid = (lo + hi) / 2; if (_cum[mid] < t) lo = mid + 1; else hi = mid; }
        if (lo == 0) return 0;
        double a = _cum[lo - 1], b = _cum[lo];
        return (lo - 1 + (b > a ? (t - a) / (b - a) : 0)) / N;
    }

    /// <summary>0~1로 정규화한 상대 속도 (표시용).</summary>
    public double SpeedAt(double p) => Math.Clamp((BaseSpeed(p) - 0.5) / 0.6, 0, 1);
}

/// <summary>가상 서킷 모양 (실제 서킷 아님). 시안의 트랙 지도와 같은 제어점을 부드럽게 이은 것.</summary>
sealed class TrackPath
{
    private readonly List<(double x, double z)> _pts = [];
    private readonly List<double> _len = [0];

    public static TrackPath Build()
    {
        (double, double)[] c = [(90,330),(300,340),(470,335),(560,300),(585,240),(540,200),(470,210),(430,170),(470,120),(560,95),
            (590,60),(540,35),(380,40),(250,60),(200,110),(230,160),(180,205),(110,200),(65,250),(60,300)];
        var t = new TrackPath();
        int n = c.Length;
        for (int i = 0; i < n; i++)
        {
            var (p0, p1, p2, p3) = (c[(i - 1 + n) % n], c[i], c[(i + 1) % n], c[(i + 2) % n]);
            for (int k = 0; k < 10; k++)
            {
                double u = k / 10.0, u2 = u * u, u3 = u2 * u;
                double Cr(double a, double b, double cc, double d) => 0.5 * (2 * b + (-a + cc) * u + (2 * a - 5 * b + 4 * cc - d) * u2 + (-a + 3 * b - 3 * cc + d) * u3);
                // 미터 단위처럼 4배로 키우고, 화면 좌표(아래로 +)를 게임 좌표(z)로 쓴다
                t._pts.Add((Cr(p0.Item1, p1.Item1, p2.Item1, p3.Item1) * 4, Cr(p0.Item2, p1.Item2, p2.Item2, p3.Item2) * 4));
            }
        }
        t._pts.Add(t._pts[0]);
        for (int i = 1; i < t._pts.Count; i++)
            t._len.Add(t._len[^1] + Math.Sqrt(Math.Pow(t._pts[i].x - t._pts[i - 1].x, 2) + Math.Pow(t._pts[i].z - t._pts[i - 1].z, 2)));
        return t;
    }

    public (double x, double z) At(double p)
    {
        double d = Math.Clamp(p, 0, 1) * _len[^1];
        int i = _len.BinarySearch(d);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, _pts.Count - 1);
        double k = (d - _len[i - 1]) / Math.Max(1e-9, _len[i] - _len[i - 1]);
        return (_pts[i - 1].x + (_pts[i].x - _pts[i - 1].x) * k, _pts[i - 1].z + (_pts[i].z - _pts[i - 1].z) * k);
    }
}
