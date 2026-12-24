using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace AccLapTimer.Core;

/// <summary>차 한 대의 지금 상태 (REALTIME_CAR_UPDATE). Location: 1 트랙, 2 피트레인, 3 피트 입구, 4 피트 출구.</summary>
public sealed record BcCar(int Id, int Driver, int DriverCount, int Location, int Kmh, int Position, float Spline, int Laps, int? BestMs, int? LastMs);

/// <summary>참가 차 정보 (ENTRY_LIST_CAR). Model은 차 번호표의 숫자.</summary>
public sealed record BcEntry(int Id, int Model, string Team, int Number, int Driver, string[] Names);

/// <summary>세션 상태 (REALTIME_UPDATE). Type: 0 연습, 4 예선, 9 슈퍼폴, 10 레이스. Phase: 5 진행 중, 6부터 끝남.</summary>
public sealed record BcSession(int Event, int Index, int Type, int Phase, int Focused)
{
    public bool Race => Type == 10;
}

public sealed record BcRegistered(int ConnectionId, bool Ok, string Error);
public sealed record BcEntryList(int[] Ids);

/// <summary>
/// ACC 방송용 연결(UDP)의 데이터 형식, 4판. 게임이 모든 차의 순위·위치·랩타임을 보내 준다.
/// 숫자는 리틀 엔디언, 글자는 길이(ushort) + UTF-8. 공개된 구현 세 곳의 읽는 순서가 같은 것을 확인하고 옮겼다.
/// </summary>
public static class BcWire
{
    public const byte Version = 4;
    private const int None = int.MaxValue;

    public static byte[] Register(string name, string password, int intervalMs)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((byte)1); w.Write(Version);
        Str(w, name); Str(w, password); w.Write(intervalMs); Str(w, "");    // 조작용 비밀번호는 보내지 않는다 (보기만 한다)
        return ms.ToArray();
    }

    public static byte[] Unregister(int id) => Request(9, id);
    public static byte[] EntryList(int id) => Request(10, id);

    private static byte[] Request(byte type, int id)
    {
        var b = new byte[5];
        b[0] = type;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(1), id);
        return b;
    }

    public static void Str(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write((ushort)b.Length);
        w.Write(b);
    }

    /// <summary>받은 묶음 하나를 읽는다. 쓰지 않는 종류나 잘린 묶음은 null.</summary>
    public static object? Parse(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data));
            switch (r.ReadByte())
            {
                case 1:
                {
                    int id = r.ReadInt32();
                    bool ok = r.ReadByte() > 0;
                    r.ReadByte();                                   // 보기 전용인지
                    return new BcRegistered(id, ok, Str(r));
                }
                case 2:
                {
                    int ev = r.ReadUInt16(), index = r.ReadUInt16(), type = r.ReadByte(), phase = r.ReadByte();
                    r.ReadSingle(); r.ReadSingle();                 // 세션 시간
                    return new BcSession(ev, index, type, phase, r.ReadInt32());
                }
                case 3:
                {
                    int id = r.ReadUInt16(), driver = r.ReadUInt16(), drivers = r.ReadByte();
                    r.ReadByte();                                   // 기어
                    r.ReadSingle(); r.ReadSingle(); r.ReadSingle(); // x, y, 방향
                    int loc = r.ReadByte(), kmh = r.ReadUInt16(), pos = r.ReadUInt16();
                    r.ReadUInt16(); r.ReadUInt16();                 // 컵 순위, 트랙 순서
                    float spline = r.ReadSingle();
                    int laps = r.ReadUInt16();
                    r.ReadInt32();                                  // 델타
                    int? best = Lap(r), last = Lap(r);
                    return float.IsFinite(spline) ? new BcCar(id, driver, drivers, loc, kmh, pos, Math.Clamp(spline, 0, 1), laps, best, last) : null;
                }
                case 4:
                {
                    r.ReadInt32();
                    var ids = new int[r.ReadUInt16()];
                    for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadUInt16();
                    return new BcEntryList(ids);
                }
                case 6:
                {
                    int id = r.ReadUInt16(), model = r.ReadByte();
                    string team = Str(r);
                    int number = r.ReadInt32();
                    r.ReadByte();                                   // 컵 등급
                    int driver = r.ReadByte();
                    r.ReadUInt16();                                 // 나라
                    var names = new string[r.ReadByte()];
                    for (int i = 0; i < names.Length; i++)
                    {
                        string first = Str(r), last = Str(r), shortName = Str(r);
                        r.ReadByte(); r.ReadUInt16();               // 등급, 나라
                        names[i] = Name(first, last, shortName);
                    }
                    return new BcEntry(id, model, team, number, driver, names);
                }
                default: return null;
            }
        }
        catch (EndOfStreamException) { return null; }
    }

    /// <summary>"Marco Rossi" → "M. Rossi", "길동 홍" → "홍길동". 성이 없으면 이름, 둘 다 없으면 세 글자 약자.</summary>
    public static string Name(string first, string last, string shortName)
    {
        first = first.Trim(); last = last.Trim();
        if (last.Length == 0) return first.Length > 0 ? first : shortName.Trim();
        if (first.Length > 0 && last[0] is >= '가' and <= '힣') return last + first;
        return first.Length == 0 ? last : $"{Initial(first)}. {last}";
    }

    private static string Initial(string s) => System.Globalization.StringInfo.GetNextTextElement(s);

    private static string Str(BinaryReader r)
    {
        int n = r.ReadUInt16();
        var b = r.ReadBytes(n);
        return b.Length == n ? Encoding.UTF8.GetString(b) : throw new EndOfStreamException();
    }

    private static int? Lap(BinaryReader r)
    {
        int ms = r.ReadInt32();
        r.ReadUInt16(); r.ReadUInt16();                             // 차, 드라이버
        for (int n = r.ReadByte(); n > 0; n--) r.ReadInt32();       // 섹터
        r.ReadInt32();                                              // 무효, 최고 기록 인정, 아웃랩, 인랩 (1바이트씩)
        return ms is > 0 and < None ? ms : null;
    }
}

/// <summary>게임의 방송 설정 (문서\Assetto Corsa Competizione\Config\broadcasting.json). 읽기만 하고 고치지 않는다.</summary>
public sealed record BcConfig(int Port, string Password)
{
    /// <summary>
    /// 시험용: ACC_BROADCAST_CONFIG가 있으면 그 파일을 읽는다.
    /// 가짜 게임 시험(ACC_SHM_SUFFIX)인데 그 값이 없으면 진짜 게임에 붙지 않도록 연결하지 않는다.
    /// </summary>
    public static string? FilePath =>
        Environment.GetEnvironmentVariable("ACC_BROADCAST_CONFIG") is { Length: > 0 } f ? f
        : Environment.GetEnvironmentVariable("ACC_SHM_SUFFIX") is { Length: > 0 } ? null
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Assetto Corsa Competizione", "Config", "broadcasting.json");

    public static BcConfig? Load()
    {
        try { return FilePath is { } p && File.Exists(p) ? Parse(File.ReadAllBytes(p)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>게임은 UTF-16으로 저장하지만, 다른 프로그램이 UTF-8로 고쳐 놓기도 한다. 포트가 없거나 0이면 null.</summary>
    public static BcConfig? Parse(byte[] b)
    {
        bool utf16 = b.Length >= 2 && (b[1] == 0 || b[0] == 0xFF && b[1] == 0xFE);
        string text = (utf16 ? Encoding.Unicode : Encoding.UTF8).GetString(b).Trim('\uFEFF', '\0', ' ', '\r', '\n');
        try
        {
            using var doc = JsonDocument.Parse(text);
            int port = 0; string pass = "";
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                // 게임 파일의 이름은 "updListenerPort"(오타)인데, 바로 적힌 것도 받아 준다
                if (p.Name is "updListenerPort" or "udpListenerPort" && p.Value.TryGetInt32(out int v)) port = v;
                else if (p.Name == "connectionPassword") pass = p.Value.GetString() ?? "";
            }
            return port is > 0 and < 65536 ? new BcConfig(port, pass) : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// 방송용 연결: 필요할 때(오버레이나 대시보드를 쓰고, 다른 차가 있는 세션일 때)만 이 PC의 게임에 붙어 RaceBoard에 넘긴다.
/// 3초 동안 아무것도 안 오면 다시 등록한다.
/// </summary>
public sealed class BcClient : IDisposable
{
    private const int IntervalMs = 100;
    private const double SilentSec = 3, RefusedSec = 10, EntrySec = 1;

    private readonly RaceBoard _board;
    private readonly Func<bool> _wanted;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile string _status = "";

    /// <summary>연결 상태 한 줄 (설정 화면용). 쉬는 중이면 빈 글자.</summary>
    public string Status => _status;
    public bool Connected { get; private set; }

    public BcClient(RaceBoard board, Func<bool> wanted)
    {
        (_board, _wanted) = (board, wanted);
        _thread = new Thread(Run) { IsBackground = true, Name = "ACC 방송 연결" };
        _thread.Start();
    }

    private void Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            if (!_wanted()) { _status = ""; _cts.Token.WaitHandle.WaitOne(300); continue; }
            try { Session(); }
            // 이 스레드에서 새어 나간 오류는 프로그램 전체를 끝낸다 (랩 기록까지): 무엇이든 여기서 잡고 다시 연결한다
            catch (Exception ex) { Debug.WriteLine(ex); _cts.Token.WaitHandle.WaitOne(1000); }
            Connected = false;
        }
    }

    private void Session()
    {
        if (BcConfig.Load() is not { } cfg)
        {
            _status = "ACC 방송 설정(broadcasting.json)에 포트가 없습니다";
            _cts.Token.WaitHandle.WaitOne(3000);
            return;
        }
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        // 받을 곳이 없을 때(게임이 막 켜지는 중) Windows가 다음 받기에서 오류를 내지 않게 한다
        if (OperatingSystem.IsWindows()) udp.Client.IOControl(unchecked((int)0x9800000C), [0], null);
        udp.Client.ReceiveTimeout = 300;
        udp.Client.ReceiveBufferSize = 1 << 20;
        var to = new IPEndPoint(IPAddress.Loopback, cfg.Port);
        void Send(byte[] b) => udp.Send(b, b.Length, to);

        _status = "ACC에 연결하는 중";
        Send(BcWire.Register("URIGG LapNote", cfg.Password, IntervalMs));
        double heard = _clock.Elapsed.TotalSeconds, asked = 0;
        int? id = null;
        try
        {
            while (!_cts.IsCancellationRequested && _wanted())
            {
                byte[]? data = null;
                try { var from = new IPEndPoint(IPAddress.Any, 0); data = udp.Receive(ref from); }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut) { }
                double now = _clock.Elapsed.TotalSeconds;
                if (data == null)
                {
                    if (now - heard > SilentSec) return;             // 처음부터 다시
                    continue;
                }
                heard = now;
                switch (BcWire.Parse(data))
                {
                    case BcRegistered { Ok: false } bad:
                        _status = $"ACC가 연결을 거절했습니다 {bad.Error}".Trim();
                        _cts.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(RefusedSec));
                        return;
                    case BcRegistered ok:
                        id = ok.ConnectionId; Connected = true; _status = "ACC에 연결됨";
                        Send(BcWire.EntryList(ok.ConnectionId)); asked = now;
                        break;
                    case BcSession s: _board.OnSession(s, now); break;
                    case BcEntry e: _board.OnEntry(e); break;
                    case BcCar c:
                        // 모르는 차가 보이면 참가 명단을 다시 받는다 (중간에 들어온 사람)
                        if (!_board.OnCar(c, now) && id is int cid && now - asked > EntrySec) { Send(BcWire.EntryList(cid)); asked = now; }
                        break;
                }
            }
        }
        finally
        {
            if (id is int cid) try { Send(BcWire.Unregister(cid)); } catch (SocketException) { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _thread.Join(1000);
    }
}
