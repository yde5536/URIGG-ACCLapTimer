using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AccLapTimer.Core;

/// <summary>요청 하나. Remote = 다른 기기(휴대폰·태블릿)에서 온 요청 (이 PC 밖).</summary>
public sealed record WebRequest(string Method, string Path, IReadOnlyDictionary<string, string> Query, string Body, bool Remote)
{
    public string Q(string name) => Query.TryGetValue(name, out var v) ? v : "";
}

public sealed record WebResponse(int Status, string Type, byte[] Body)
{
    public static WebResponse Json(string json) => new(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
    public static WebResponse Text(int status, string text) => new(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));
}

/// <summary>
/// 앱 화면·휴대폰 대시보드 서버.
///   / (index.html)    휴대폰 대시보드
///   /app/...          앱 화면 (PC 앱 창 안과 태블릿·휴대폰 브라우저가 같은 화면을 쓴다)
///   /events           대시보드 값 흐름 (1초에 약 30번)
///   /api/live         앱 화면 실시간 값 흐름 (1초에 10번) + 기록이 바뀌었다는 알림
///   /api/led           LED 패널 미리보기 (1초에 약 30번)
///   /api/...          그 밖의 JSON 요청 (Api 함수가 처리)
/// 두 곳에서 받는다: 이 PC 안(127.0.0.1, PC 앱 창이 쓴다, 항상 켜짐)과 같은 네트워크(설정에서 켤 때만).
/// HttpListener 대신 TcpListener를 쓰는 이유: HttpListener로 다른 기기의 접속을 받으려면 관리자 권한(URL 예약)이 필요하다.
/// </summary>
public sealed class WebServer : IDisposable
{
    private const int DashFrameMs = 33, LiveFrameMs = 100;
    private readonly Dictionary<string, (string Type, byte[] Body)> _files;
    private TcpListener? _local, _lan;
    private CancellationTokenSource? _localCts, _lanCts;
    private readonly CancellationTokenSource _life = new();
    private volatile string _dash = "{\"state\":\"wait\"}", _live = "{}", _track = "null", _layout = "null";
    private int _dashClients, _liveClients, _ledClients, _remoteClients, _version, _settingsVersion;
    private volatile string _led = "{}";

    /// <param name="files">경로("/" 포함) → (Content-Type, 내용)</param>
    public WebServer(Dictionary<string, (string Type, byte[] Body)> files)
    {
        _files = files;
        _ = Task.Run(() => Produce(() => _dashClients, () => DashSource, v => _dash = v, DashFrameMs));
        _ = Task.Run(() => Produce(() => _liveClients, () => LiveSource, v => _live = v, LiveFrameMs));
        _ = Task.Run(() => Produce(() => _ledClients, () => LedSource, v => _led = v, DashFrameMs));
    }

    /// <summary>접속 키 (주소의 ?k= 값). 비우면 검사하지 않는다.</summary>
    public string Key { get; set; } = "";

    /// <summary>대시보드 프레임 (대시보드가 열려 있을 때만 부른다).</summary>
    public Func<string>? DashSource { get; set; }

    /// <summary>앱 화면 실시간 값 (앱 화면이 열려 있을 때만 부른다).</summary>
    public Func<string>? LiveSource { get; set; }

    /// <summary>LED 패널 미리보기 (미리보기가 열려 있을 때만 부른다).</summary>
    public Func<string>? LedSource { get; set; }

    /// <summary>/api/ 요청 처리.</summary>
    public Func<WebRequest, Task<WebResponse>>? Api { get; set; }

    /// <summary>대시보드 트랙 지도 (JSON, 없으면 "null").</summary>
    public string Track { get => _track; set => _track = value; }

    /// <summary>대시보드 화면 구성 (JSON, 없으면 "null").</summary>
    public string Layout { get => _layout; set => _layout = value; }

    public int LocalPort { get; private set; }
    public bool LanRunning => _lan != null;
    public int LanPort { get; private set; }
    public int DashClients => _dashClients;
    /// <summary>다른 기기에서 열어 둔 화면 수 (대시보드와 앱 화면). 이 PC의 창은 세지 않는다.</summary>
    public int RemoteClients => _remoteClients;
    public int LedClients => _ledClients;

    /// <summary>기록이 바뀌었을 때: 열린 앱 화면들이 다시 읽게 알린다.</summary>
    public void NotifyChanged() => Interlocked.Increment(ref _version);

    /// <summary>설정 화면에만 보이는 값(업데이트 진행률 등)이 바뀌었을 때: 기록을 보는 화면은 다시 읽지 않는다.</summary>
    public void NotifySettings() => Interlocked.Increment(ref _settingsVersion);

    /// <summary>이 PC 안에서만 받는 주소를 연다 (빈 포트 자동). PC 앱 창이 쓴다.</summary>
    public void StartLocal(int port = 0)
    {
        if (_local != null) return;
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start();
        _local = l;
        LocalPort = ((IPEndPoint)l.LocalEndpoint).Port;
        _localCts = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        var token = _localCts.Token;
        _ = Task.Run(() => AcceptLoop(l, token));
    }

    /// <summary>같은 네트워크의 다른 기기가 들어올 수 있게 연다. 포트가 사용 중이면 SocketException.</summary>
    public void StartLan(int port)
    {
        StopLan();
        var l = new TcpListener(IPAddress.Any, port);
        l.Start();
        _lan = l;
        LanPort = ((IPEndPoint)l.LocalEndpoint).Port;
        _lanCts = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        var token = _lanCts.Token;
        _ = Task.Run(() => AcceptLoop(l, token));
    }

    public void StopLan()
    {
        _lanCts?.Cancel();
        try { _lan?.Stop(); } catch (Exception) { }
        _lan = null;
        _lanCts = null;
    }

    public void Dispose()
    {
        _life.Cancel();
        StopLan();
        try { _local?.Stop(); } catch (Exception) { }
        _local = null;
    }

    /// <summary>새 접속 키: 헷갈리는 글자(0 O 1 l 등)를 뺀 8글자.</summary>
    public static string NewKey() =>
        new(Enumerable.Range(0, 8).Select(_ => "abcdefghjkmnpqrstuvwxyz23456789"[System.Security.Cryptography.RandomNumberGenerator.GetInt32(31)]).ToArray());

    /// <summary>공유기 안쪽 주소인지 (10.x, 172.16~31.x, 192.168.x).</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168));
    }

    /// <summary>이 PC의 같은 네트워크 주소 (와이파이·유선의 IPv4). 공유기 안쪽 주소를 먼저.</summary>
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

    // ---- 내부 ----

    /// <summary>보는 곳이 있을 때만 프레임을 만든다.</summary>
    private async Task Produce(Func<int> clients, Func<Func<string>?> source, Action<string> set, int ms)
    {
        var token = _life.Token;
        while (!token.IsCancellationRequested)
        {
            try { if (clients() > 0 && source() is { } f) set(f()); }
            catch (Exception) { /* 한 번 실패해도 다음 프레임에서 다시 */ }
            try { await Task.Delay(ms, token); } catch (OperationCanceledException) { break; }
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
            bool remote = client.Client.RemoteEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address);
            var req = await ReadRequest(stream, remote, token);
            if (req == null) return;
            string path = req.Path;

            // 접속 키: 화면과 값은 키가 맞아야 보여 준다 (인터넷에 바로 연결된 PC에서도 아무나 보지 못하게)
            bool keyOk = Key.Length == 0 || req.Q("k") == Key;
            // 기록이 들어 있지 않은 파일(그림·스타일·스크립트)은 키 없이도 준다: 페이지가 키를 주소에 붙이지 않고 불러오므로
            bool open = path is "/nosleep.mp4" or "/app/manifest.json" || path.StartsWith("/app/icon")
                || (path.StartsWith("/app/") && (path.EndsWith(".js") || path.EndsWith(".css")));
            if (!keyOk && !open)
            {
                await Respond(stream, WebResponse.Text(403, "접속 키가 맞지 않습니다. URIGG 랩노트의 화면·장치 창에 있는 주소나 QR 코드로 접속하세요."), token);
                return;
            }

            if (path == "/events" && req.Method == "GET") { await Stream(stream, Channel.Dash, remote, token); return; }
            if (path == "/api/live" && req.Method == "GET") { await Stream(stream, Channel.Live, remote, token); return; }
            if (path == "/api/led" && req.Method == "GET") { await Stream(stream, Channel.Led, remote, token); return; }
            if (path.StartsWith("/api/"))
            {
                if (req.Method != "GET" && req.Remote)
                {
                    await Respond(stream, WebResponse.Text(403, "바꾸는 기능은 PC에서만 쓸 수 있습니다."), token);
                    return;
                }
                var res = Api == null ? WebResponse.Text(404, "없는 주소입니다.") : await Api(req);
                await Respond(stream, res, token);
                return;
            }
            if (path == "/") path = "/index.html";
            if (path == "/app" || path == "/app/") path = "/app/index.html";
            if (_files.TryGetValue(path, out var file))
                await Respond(stream, new WebResponse(200, file.Type, file.Body), token);
            else
                await Respond(stream, WebResponse.Text(404, "없는 주소입니다."), token);
        }
        catch (Exception) { /* 휴대폰이 화면을 끄거나 와이파이가 끊기면 연결이 끊긴다: 정상 */ }
    }

    /// <summary>요청 줄·머리·본문을 읽는다. 본문은 64KB까지 (설정 값 정도만 받는다).</summary>
    private static async Task<WebRequest?> ReadRequest(NetworkStream s, bool remote, CancellationToken token)
    {
        var buf = new byte[70000];
        int len = 0, headEnd = -1;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (len < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(len), timeout.Token);
            if (n == 0) return null;
            len += n;
            if (headEnd < 0)
            {
                int i = IndexOf(buf, len, "\r\n\r\n"u8);
                if (i >= 0) headEnd = i + 4;
            }
            if (headEnd >= 0)
            {
                int want = ContentLength(Encoding.ASCII.GetString(buf, 0, headEnd));
                if (want > buf.Length - headEnd) return null;
                if (len - headEnd >= want) { len = headEnd + want; break; }
            }
        }
        if (headEnd < 0) return null;
        var lines = Encoding.ASCII.GetString(buf, 0, headEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        string target = first[1], path = target, query = "";
        int q = target.IndexOf('?');
        if (q >= 0) { path = target[..q]; query = target[(q + 1)..]; }
        var dict = new Dictionary<string, string>();
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string k = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part), v = eq >= 0 ? Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' ')) : "";
            dict[k] = v;
        }
        string body = Encoding.UTF8.GetString(buf, headEnd, len - headEnd);
        return new WebRequest(first[0].ToUpperInvariant(), Uri.UnescapeDataString(path), dict, body, remote);
    }

    private static int ContentLength(string head)
    {
        foreach (var line in head.Split("\r\n"))
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && int.TryParse(line[15..].Trim(), out int n)) return n;
        return 0;
    }

    private static int IndexOf(byte[] buf, int len, ReadOnlySpan<byte> pat)
    {
        int i = buf.AsSpan(0, len).IndexOf(pat);
        return i;
    }

    private static async Task Respond(NetworkStream s, WebResponse r, CancellationToken token)
    {
        string status = r.Status switch { 200 => "200 OK", 403 => "403 Forbidden", 404 => "404 Not Found", 400 => "400 Bad Request", _ => $"{r.Status} Error" };
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {r.Type}\r\nContent-Length: {r.Body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), token);
        await s.WriteAsync(r.Body, token);
    }

    /// <summary>
    /// Server-Sent Events: 값이 바뀔 때마다 "data:"로 보낸다.
    /// 대시보드는 화면 구성이 바뀌면 "event: layout", 트랙 지도가 바뀌면 "event: track", 앱 화면은 기록이 바뀌면 "event: changed".
    /// </summary>
    private async Task Stream(NetworkStream s, Channel ch, bool remote, CancellationToken token)
    {
        bool device = remote && ch != Channel.Led;       // LED 미리보기는 앱 화면과 함께 열린다
        Count(ch, 1);
        if (device) Interlocked.Increment(ref _remoteClients);
        try
        {
            await StreamBody(s, ch switch { Channel.Dash => () => _dash, Channel.Live => () => _live, _ => () => _led },
                ch, ch == Channel.Live ? LiveFrameMs / 2 : DashFrameMs / 2, token);
        }
        finally { Count(ch, -1); if (device) Interlocked.Decrement(ref _remoteClients); }
    }

    private enum Channel { Dash, Live, Led }

    private void Count(Channel ch, int d)
    {
        switch (ch)
        {
            case Channel.Dash: Interlocked.Add(ref _dashClients, d); break;
            case Channel.Live: Interlocked.Add(ref _liveClients, d); break;
            default: Interlocked.Add(ref _ledClients, d); break;
        }
    }

    private async Task StreamBody(NetworkStream s, Func<string> frame, Channel ch, int pollMs, CancellationToken token)
    {
        // 아무도 보지 않는 동안은 프레임을 만들지 않으므로, 지난번 값이 남아 있다: 첫 값은 지금 새로 만든다
        try
        {
            if (ch == Channel.Dash && DashSource is { } d) _dash = d();
            if (ch == Channel.Live && LiveSource is { } l) _live = l();
            if (ch == Channel.Led && LedSource is { } p) _led = p();
        }
        catch (Exception) { }
        await Write(s, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: keep-alive\r\nX-Accel-Buffering: no\r\n\r\nretry: 1000\n\n", token);
        string? sentFrame = null, sentTrack = null, sentLayout = null;
        int sentVersion = _version, sentSettings = _settingsVersion;
        var lastWrite = DateTime.UtcNow;
        while (!token.IsCancellationRequested)
        {
            var sb = new StringBuilder();
            if (ch == Channel.Dash)
            {
                var y = _layout;
                if (!ReferenceEquals(y, sentLayout)) { sb.Append("event: layout\ndata: ").Append(y).Append("\n\n"); sentLayout = y; }
                var t = _track;
                if (!ReferenceEquals(t, sentTrack)) { sb.Append("event: track\ndata: ").Append(t).Append("\n\n"); sentTrack = t; }
            }
            else if (ch == Channel.Live)
            {
                int v = _version;
                if (v != sentVersion) { sb.Append("event: changed\ndata: ").Append(v).Append("\n\n"); sentVersion = v; }
                int sv = _settingsVersion;
                if (sv != sentSettings) { sb.Append("event: settings\ndata: ").Append(sv).Append("\n\n"); sentSettings = sv; }
            }
            var f = frame();
            if (!ReferenceEquals(f, sentFrame)) { sb.Append("data: ").Append(f).Append("\n\n"); sentFrame = f; }
            if (sb.Length == 0 && DateTime.UtcNow - lastWrite > TimeSpan.FromSeconds(5)) sb.Append(": ping\n\n");   // 끊긴 연결을 알아내려고
            if (sb.Length > 0) { await Write(s, sb.ToString(), token); lastWrite = DateTime.UtcNow; }
            await Task.Delay(pollMs, token);
        }
    }

    private static async Task Write(NetworkStream s, string text, CancellationToken token)
    {
        // 받지 못하는 상태(화면 꺼짐 등)로 오래 멈추면 연결을 버린다
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await s.WriteAsync(Encoding.UTF8.GetBytes(text), timeout.Token);
    }
}
