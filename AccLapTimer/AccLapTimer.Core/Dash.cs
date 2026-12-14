using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 대시보드 트랙 지도: 주행 기록 한 랩의 좌표를 가로로 눕힌 그림(가로 1000)으로 바꾼다.
/// 앱의 트랙 지도와 같은 방향에서 시작해, 세로로 길면 90도 돌려 가로 화면을 넓게 쓴다.
/// 차 위치도 같은 변환으로 옮겨 보낸다.
/// </summary>
public sealed class DashTrack
{
    public const double Width = 1000;
    private readonly bool _rotate;
    private readonly double _minU, _minV, _scale;

    public string Id { get; }
    public double Height { get; }
    public string Json { get; }

    private DashTrack(string id, LapTrace t)
    {
        Id = id;
        int n = t.Points;
        // 앱 지도와 같은 방향: 화면 x = -X, 화면 y = -Z
        double w0 = t.X.Max() - t.X.Min(), h0 = t.Z.Max() - t.Z.Min();
        _rotate = h0 > w0;
        var raw = new (double U, double V)[n];
        for (int i = 0; i < n; i++) raw[i] = Raw(t.X[i], t.Z[i]);
        _minU = raw.Min(p => p.U); _minV = raw.Min(p => p.V);
        double spanU = raw.Max(p => p.U) - _minU, spanV = raw.Max(p => p.V) - _minV;
        _scale = Width / Math.Max(1e-6, spanU);
        Height = Math.Round(spanV * _scale, 1);

        var sb = new StringBuilder();
        for (int i = 0; i < n; i += 2)
        {
            var (u, v) = Map(t.X[i], t.Z[i]);
            sb.Append(i == 0 ? 'M' : 'L').Append(F(u)).Append(',').Append(F(v)).Append(' ');
        }
        sb.Append('Z');

        // 코너 번호: 크게 꺾이는 코너부터 놓고, 이미 놓은 번호와 너무 가까우면 숨긴다
        var corners = Corners.Detect(t);
        var shown = new List<(int N, double X, double Y)>();
        foreach (var c in corners.OrderByDescending(c => c.AngleDeg))
        {
            var (x, y) = Map(t.X[c.Apex], t.Z[c.Apex]);
            if (shown.Any(s => Math.Abs(s.X - x) + Math.Abs(s.Y - y) < 55)) continue;
            shown.Add((c.Number, Math.Round(x, 1), Math.Round(y, 1)));
        }

        // 출발선: 첫 점에서 진행 방향에 수직인 짧은 선
        var (sx, sy) = Map(t.X[0], t.Z[0]);
        var (ax, ay) = Map(t.X[Math.Min(3, n - 1)], t.Z[Math.Min(3, n - 1)]);
        double dx = ax - sx, dy = ay - sy, len = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
        double nx = -dy / len * 26, ny = dx / len * 26;

        var info = Format.Circuit(id);
        double km = Corners.LengthM(t) / 1000;
        Json = DashJson.S(new
        {
            id,
            name = Format.Track(id),
            official = info?.Official ?? "",
            facts = string.Join(" · ", new[] { info?.Country ?? "", km > 0.5 ? $"{km:0.00} km" : "", corners.Count > 0 ? $"코너 {corners.Count}" : "" }
                .Where(s => s.Length > 0)),
            w = Width, h = Height, d = sb.ToString(),
            corners = shown.OrderBy(s => s.N).Select(s => new { n = s.N, x = s.X, y = s.Y }),
            start = new { x1 = R(sx - nx), y1 = R(sy - ny), x2 = R(sx + nx), y2 = R(sy + ny) },
        });
    }

    public static DashTrack? Build(string id, LapTrace? t) =>
        t == null || t.Points < 20 || Corners.LengthM(t) < 100 ? null : new DashTrack(id, t);

    private (double U, double V) Raw(double x, double z)
    {
        double u = -x, v = -z;
        return _rotate ? (-v, u) : (u, v);   // 세로로 길면 시계 방향으로 90도
    }

    /// <summary>게임 좌표 → 지도 좌표.</summary>
    public (double X, double Y) Map(double x, double z)
    {
        var (u, v) = Raw(x, z);
        return ((u - _minU) * _scale, (v - _minV) * _scale);
    }

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static double R(double v) => Math.Round(v, 1);
}

/// <summary>대시보드 한 프레임(JSON)을 만든다. 기록기의 상태·차 상태·타이밍 위젯 계산을 합친다.</summary>
public static class DashFrame
{
    public static string Build(LiveState s, AccTelemetry? t, TimingView? tv, DashTrack? track)
    {
        bool driving = s.State is GameState.Live or GameState.Pause && t != null;
        if (!driving)
            return DashJson.S(new
            {
                state = s.State switch { GameState.Waiting => "wait", GameState.Replay => "replay", _ => "menu" },
            });

        int? Ok(int ms) => ms > 0 && ms < AccLayout.InvalidTime ? ms : null;
        int? best = Ok(t!.BestMs), last = Ok(t.LastMs), est = Ok(t.EstimatedMs);

        // 델타: 위젯과 같은 기준(세션 최고, 없으면 개인 최고). 기준 랩의 주행 기록이 없으면 게임이 계산한 델타.
        float? delta = tv?.DeltaMs;
        string deltaLabel = tv?.TargetLabel switch { "SESSION BEST" => "세션 최고 대비", "PERSONAL BEST" => "개인 최고 대비", _ => "" };
        if (delta == null && best != null && s.CurrentMs > 0) { delta = t.GameDeltaMs; deltaLabel = "세션 최고 대비"; }

        var sectors = new object[3];
        for (int i = 0; i < 3; i++)
        {
            string pace = "";
            if (tv != null && tv.Running)
                pace = i < tv.CurrentSector ? Pace(tv.SectorPace[i]) : i == tv.CurrentSector ? "cur" : "";
            sectors[i] = new { ms = tv?.Sectors[i], pace };
        }

        object? car = null;
        if (track != null && track.Id == s.Track && (t.X != 0 || t.Z != 0))
        {
            var (x, y) = track.Map(t.X, t.Z);
            car = new[] { Math.Round(x, 1), Math.Round(y, 1) };
        }

        return DashJson.S(new
        {
            state = s.State == GameState.Pause ? "pause" : "live",
            session = Format.Session(s.Session),
            left = t.SessionLeftMs > 0 ? (int)t.SessionLeftMs : (int?)null,
            pos = s.RacePosition, cars = t.ActiveCars, lap = s.LapNumber,
            cur = s.CurrentMs, valid = s.LapValid,
            delta = delta is float d ? (int)Math.Round(d) : (int?)null, deltaLabel,
            best, last, est,
            sectors,
            gear = t.Gear switch { 0 => "R", 1 => "N", int g => (g - 1).ToString(CultureInfo.InvariantCulture) },
            rpm = t.Rpm, maxRpm = t.MaxRpm, kmh = (int)Math.Round(t.Kmh),
            tyre = Format.Tyre(s.Tyre),
            psi = t.TyrePsi.Select(v => Math.Round(v, 1)), temp = t.TyreTemp.Select(v => (int)Math.Round(v)),
            brake = t.BrakeTemp.Select(v => (int)Math.Round(v)),
            tc = t.Tc, tcCut = t.TcCut, abs = t.Abs, bb = t.BrakeBias, map = t.EngineMap, limiter = t.PitLimiter,
            fuel = Math.Round(t.Fuel, 1), fuelLap = Math.Round(t.FuelPerLap, 2), fuelLaps = Math.Round(t.FuelLaps, 1),
            air = (int)Math.Round(t.AirTemp), road = (int)Math.Round(t.RoadTemp),
            grip = AccLayout.GripName(t.Grip), rain = Math.Round(t.Rain, 2), flag = AccLayout.FlagName(t.Flag),
            car,
        });
    }

    private static string Pace(Core.Pace p) => p switch { Core.Pace.Purple => "purple", Core.Pace.Green => "green", Core.Pace.Yellow => "yellow", _ => "done" };
}

/// <summary>
/// 휴대폰 대시보드 서버. 같은 와이파이의 휴대폰 브라우저가 이 PC 주소로 접속한다.
/// HttpListener 대신 TcpListener를 쓰는 이유: HttpListener로 다른 기기의 접속을 받으려면 관리자 권한(URL 예약)이 필요하다.
/// 화면은 페이지 하나(/)이고, 값은 Server-Sent Events(/events)로 1초에 약 30번 보낸다.
/// </summary>
public sealed class DashServer : IDisposable
{
    private const int FrameMs = 33;
    private readonly Dictionary<string, (string Type, byte[] Body)> _files;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private volatile string _frame = "{\"state\":\"wait\"}";
    private volatile string _track = "null";
    private int _clients;

    /// <param name="files">경로("/" 포함) → (Content-Type, 내용)</param>
    public DashServer(Dictionary<string, (string Type, byte[] Body)> files) => _files = files;

    /// <summary>접속 키 (주소의 ?k= 값). 비우면 검사하지 않는다.</summary>
    public string Key { get; set; } = "";

    /// <summary>새 접속 키: 헷갈리는 글자(0 O 1 l 등)를 뺀 8글자.</summary>
    public static string NewKey() =>
        new(Enumerable.Range(0, 8).Select(_ => "abcdefghjkmnpqrstuvwxyz23456789"[System.Security.Cryptography.RandomNumberGenerator.GetInt32(31)]).ToArray());

    /// <summary>공유기 안쪽 주소인지 (10.x, 172.16~31.x, 192.168.x).</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168));
    }

    /// <summary>보낼 프레임을 만드는 함수 (접속한 휴대폰이 있을 때만 부른다).</summary>
    public Func<string>? FrameSource { get; set; }

    public bool Running => _listener != null;
    public int Port { get; private set; }
    public int Clients => _clients;

    /// <summary>트랙 지도가 바뀌면 (JSON, 없으면 "null").</summary>
    public string Track { get => _track; set => _track = value; }

    /// <summary>포트를 열고 접속을 받기 시작한다. 포트가 사용 중이면 SocketException.</summary>
    /// <param name="localOnly">이 PC 안에서만 받기 (시험용: 방화벽 확인 창이 뜨지 않는다)</param>
    public void Start(int port, bool localOnly = false)
    {
        Stop();
        var l = new TcpListener(localOnly ? IPAddress.Loopback : IPAddress.Any, port);
        l.Start();
        _listener = l;
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => AcceptLoop(l, token));
        _ = Task.Run(() => ProduceLoop(token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch (Exception) { }
        _listener = null;
        _cts = null;
    }

    public void Dispose() => Stop();

    /// <summary>이 PC의 같은 네트워크 주소 (와이파이·유선의 IPv4). 휴대폰에서 이 주소로 접속한다.</summary>
    public static List<string> LanAddresses()
    {
        var list = new List<(int Rank, string Ip)>();
        foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
            var props = ni.GetIPProperties();
            bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            string desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
            bool virt = desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("hyper-v") || desc.Contains("vethernet") || desc.Contains("wsl");
            foreach (var a in props.UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                var ip = a.Address.ToString();
                if (ip.StartsWith("169.254.")) continue;
                list.Add(((IsPrivate(a.Address) ? 0 : 4) + (hasGateway ? 0 : 2) + (virt ? 1 : 0), ip));
            }
        }
        return list.OrderBy(x => x.Rank).Select(x => x.Ip).Distinct().ToList();
    }

    private async Task ProduceLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { if (_clients > 0 && FrameSource is { } f) _frame = f(); }
            catch (Exception) { /* 한 번 실패해도 다음 프레임에서 다시 */ }
            try { await Task.Delay(FrameMs, token); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task AcceptLoop(TcpListener l, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(token); }
            catch (Exception) { break; }
            _ = Task.Run(() => Handle(c, token));
        }
    }

    private async Task Handle(TcpClient client, CancellationToken token)
    {
        using var _ = client;
        client.NoDelay = true;
        try
        {
            var stream = client.GetStream();
            string? path = await ReadRequestPath(stream, token);
            if (path == null) return;
            int q = path.IndexOf('?');
            string query = q >= 0 ? path[(q + 1)..] : "";
            if (q >= 0) path = path[..q];
            // 접속 키: 페이지와 값 흐름은 키가 맞아야 보여 준다 (인터넷에 바로 연결된 PC에서도 아무나 보지 못하게)
            bool keyOk = Key.Length == 0 || query.Split('&').Contains("k=" + Key);
            if (!keyOk && path is "/" or "/index.html" or "/events")
            {
                await Respond(stream, "403 Forbidden", "text/plain; charset=utf-8", "접속 키가 맞지 않습니다. 랩타임 기록기 설정의 주소나 QR 코드로 접속하세요."u8.ToArray(), token);
                return;
            }

            if (path == "/events") { await Events(stream, token); return; }
            if (path == "/") path = "/index.html";
            if (_files.TryGetValue(path, out var file))
                await Respond(stream, "200 OK", file.Type, file.Body, token);
            else
                await Respond(stream, "404 Not Found", "text/plain; charset=utf-8", "없는 주소입니다."u8.ToArray(), token);
        }
        catch (Exception) { /* 휴대폰이 화면을 끄거나 와이파이가 끊기면 연결이 끊긴다: 정상 */ }
    }

    private static async Task<string?> ReadRequestPath(NetworkStream s, CancellationToken token)
    {
        var buf = new byte[8192];
        int len = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (len < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(len), timeout.Token);
            if (n == 0) return null;
            len += n;
            if (Encoding.ASCII.GetString(buf, 0, len).Contains("\r\n\r\n")) break;
        }
        var first = Encoding.ASCII.GetString(buf, 0, len).Split("\r\n")[0].Split(' ');
        return first.Length >= 2 && first[0] == "GET" ? first[1] : null;
    }

    private static async Task Respond(NetworkStream s, string status, string type, byte[] body, CancellationToken token)
    {
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), token);
        await s.WriteAsync(body, token);
    }

    private async Task Events(NetworkStream s, CancellationToken token)
    {
        Interlocked.Increment(ref _clients);
        try
        {
            // 아무도 접속하지 않은 동안은 프레임을 만들지 않으므로, 지난번 값이 남아 있다: 첫 값은 지금 새로 만든다
            try { if (FrameSource is { } f) _frame = f(); } catch (Exception) { }
            await Write(s, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: keep-alive\r\nX-Accel-Buffering: no\r\n\r\nretry: 1000\n\n", token);
            string? sentFrame = null, sentTrack = null;
            var lastWrite = DateTime.UtcNow;
            while (!token.IsCancellationRequested)
            {
                var sb = new StringBuilder();
                var track = _track;
                if (!ReferenceEquals(track, sentTrack)) { sb.Append("event: track\ndata: ").Append(track).Append("\n\n"); sentTrack = track; }
                var frame = _frame;
                if (!ReferenceEquals(frame, sentFrame)) { sb.Append("data: ").Append(frame).Append("\n\n"); sentFrame = frame; }
                if (sb.Length == 0 && DateTime.UtcNow - lastWrite > TimeSpan.FromSeconds(5)) sb.Append(": ping\n\n");   // 끊긴 연결을 알아내려고
                if (sb.Length > 0) { await Write(s, sb.ToString(), token); lastWrite = DateTime.UtcNow; }
                await Task.Delay(FrameMs / 2, token);
            }
        }
        finally { Interlocked.Decrement(ref _clients); }
    }

    private static async Task Write(NetworkStream s, string text, CancellationToken token)
    {
        // 휴대폰이 받지 못하는 상태(화면 꺼짐 등)로 오래 멈추면 연결을 버린다
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await s.WriteAsync(Encoding.UTF8.GetBytes(text), timeout.Token);
    }
}

/// <summary>대시보드 JSON: 한글을 \uXXXX로 바꾸지 않아 크기가 작다 (같은 출처 페이지에만 보내므로 안전).</summary>
internal static class DashJson
{
    private static readonly JsonSerializerOptions Opt = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string S(object o) => JsonSerializer.Serialize(o, Opt);
}
