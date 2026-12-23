using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AccLapTimer.Core;

/// <summary>
/// 가짜 방송용 연결: 20대가 도는 레이스를 ACC와 같은 형식(UDP)으로 보낸다.
/// 내 차는 FakeAcc의 주행을 따라가고, 나머지는 저마다 다른 랩타임으로 달린다. 한 대는 한 바퀴 뒤져 있고, 한 대는 피트에 들어간다.
/// </summary>
sealed class FakeRace : IDisposable
{
    public const int Me = 1008;
    private const int Cars = 20, PitCar = 11, LappedCar = 15;
    private static readonly string[] Names = ["Marco|Rossi", "Lukas|Becker", "Theo|Moreau", "Jin|Park", "Ana|Costa", "Rob|Haas", "Pedro|Silva", "Test|Driver", "Kim|Wells", "Dan|Novak",
        "Sho|Tanaka", "Bo|Iversen", "Gus|Lindqvist-Andersson", "Fran|Ortega", "Hana|Choi", "Cyril|Durand", "길동|홍", "Will|Ng", "Zoe|Zimmer", "Al|"];
    private static readonly int[] Models = [32, 25, 30, 33, 35, 34, 31, 32, 36, 20, 21, 8, 15, 16, 32, 25, 30, 22, 6, 12];

    private readonly UdpClient _udp;
    private readonly double _speed;
    private readonly bool _practice;
    private readonly CancellationTokenSource _cts = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly LapProfile[] _profile = new LapProfile[Cars];
    private readonly List<IPEndPoint> _clients = [];
    public double MyU;
    public volatile int MyPosition = 8;

    public FakeRace(int port, double speed, bool practice)
    {
        (_speed, _practice) = (speed, practice);
        for (int i = 0; i < Cars; i++) _profile[i] = LapProfile.Build(108000 + (i - 7) * 90 + (i % 3 - 1) * 700, _ => 1);
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        if (OperatingSystem.IsWindows()) _udp.Client.IOControl(unchecked((int)0x9800000C), [0], null);
        new Thread(Listen) { IsBackground = true }.Start();
        new Thread(Send) { IsBackground = true }.Start();
        Console.WriteLine($"방송용 연결 {port}번에서 기다리는 중");
    }

    /// <summary>i번 차가 달린 바퀴 수. 내 차가 출발하는 순간(0)을 기준으로 앞뒤에 늘어놓는다.</summary>
    private double U(int i)
    {
        if (i == 7) return Volatile.Read(ref MyU);
        var p = _profile[i];
        double t = _clock.Elapsed.TotalMilliseconds * _speed + (7 - i) * 1900 + 200000;    // 200초 = 늘 0보다 크게
        if (i + 1 == PitCar && t > 330000) t -= Math.Min(t - 330000, 25000);                // 피트에 25초 서 있기
        double u = Math.Floor(t / p.LapMs) + p.PositionAt((int)(t % p.LapMs)) - Offset(i);
        return i + 1 == LappedCar ? u - 1 + 0.10 : u;
    }
    private double Offset(int i) { double t = 200000; return Math.Floor(t / _profile[i].LapMs) + _profile[i].PositionAt((int)(t % _profile[i].LapMs)); }

    private void Listen()
    {
        while (!_cts.IsCancellationRequested)
            try
            {
                IPEndPoint? from = null;
                var b = _udp.Receive(ref from);
                using var r = new BinaryReader(new MemoryStream(b));
                using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
                string S() => System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
                switch (r.ReadByte())
                {
                    case 1:
                        byte version = r.ReadByte(); string name = S(); bool ok = S() == "test" && version == BcWire.Version;
                        Console.WriteLine($"등록: {name}, 간격 {r.ReadInt32()} ms, {(ok ? "받음" : "거절")}");
                        w.Write((byte)1); w.Write(77); w.Write((byte)(ok ? 1 : 0)); w.Write((byte)0); BcWire.Str(w, ok ? "" : "Handshake failed");
                        if (ok) lock (_clients) if (!_clients.Contains(from)) _clients.Add(from);
                        _udp.Send(ms.ToArray(), from);
                        break;
                    case 9: Console.WriteLine("등록 해제"); lock (_clients) _clients.Remove(from); break;
                    case 10:
                        w.Write((byte)4); w.Write(77); w.Write((ushort)Cars); for (int i = 0; i < Cars; i++) w.Write((ushort)(1001 + i));
                        _udp.Send(ms.ToArray(), from);
                        for (int i = 0; i < Cars; i++)
                        {
                            ms.SetLength(0);
                            var n = Names[i].Split('|');
                            w.Write((byte)6); w.Write((ushort)(1001 + i)); w.Write((byte)Models[i]); BcWire.Str(w, "Team " + i); w.Write(i + 1);
                            w.Write((byte)0); w.Write((byte)0); w.Write((ushort)0); w.Write((byte)1);
                            BcWire.Str(w, n[0]); BcWire.Str(w, n[1]); BcWire.Str(w, "ABC"); w.Write((byte)1); w.Write((ushort)0);
                            _udp.Send(ms.ToArray(), from);
                        }
                        break;
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private void Send()
    {
        using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
        void Lap(int t) { w.Write(t); w.Write((ushort)0); w.Write((ushort)0); w.Write((byte)3); for (int k = 0; k < 3; k++) w.Write(int.MaxValue); w.Write(0); }
        double last = 0;
        while (!_cts.IsCancellationRequested)
        {
            var u = Enumerable.Range(0, Cars).Select(U).ToArray();
            var order = Enumerable.Range(0, Cars).OrderByDescending(i => u[i]).ToList();
            MyPosition = order.IndexOf(7) + 1;
            // 진짜 간격(내 앞차)을 가끔 적어, 화면에 나온 값과 견줄 수 있게 한다
            if (_clock.Elapsed.TotalSeconds - last > 5) { last = _clock.Elapsed.TotalSeconds; Console.WriteLine($"내 순위 {MyPosition}, 위치 {u[7]:0.000}"); }
            var packets = new List<byte[]>();
            ms.SetLength(0);
            w.Write((byte)2); w.Write((ushort)0); w.Write((ushort)0); w.Write((byte)(_practice ? 0 : 10)); w.Write((byte)5); w.Write(1000f); w.Write(2000f); w.Write(Me);
            packets.Add(ms.ToArray());
            for (int i = 0; i < Cars; i++)
            {
                ms.SetLength(0);
                double v = Math.Max(0, u[i]);
                double t = _clock.Elapsed.TotalMilliseconds * _speed + (7 - i) * 1900 + 200000;
                bool pit = i + 1 == PitCar && t is > 325000 and < 360000;
                w.Write((byte)3); w.Write((ushort)(1001 + i)); w.Write((ushort)0); w.Write((byte)1); w.Write((byte)5); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write((byte)(pit ? 2 : 1)); w.Write((ushort)(pit && t is > 330000 and < 355000 ? 0 : 160)); w.Write((ushort)(order.IndexOf(i) + 1)); w.Write((ushort)1); w.Write((ushort)1);
                w.Write((float)(u[i] - Math.Floor(u[i]))); w.Write((ushort)Math.Floor(v)); w.Write(0);
                int lap = _profile[i].LapMs; Lap(lap - 200); Lap(v < 1 ? int.MaxValue : lap); Lap(1);
                packets.Add(ms.ToArray());
            }
            lock (_clients) foreach (var c in _clients) foreach (var b in packets) try { _udp.Send(b, c); } catch (SocketException) { }
            Thread.Sleep(100);
        }
    }

    public void Dispose() { _cts.Cancel(); _udp.Dispose(); }
}
