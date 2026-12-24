using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Tests;

/// <summary>휴대폰 대시보드: 새 공유 메모리 값, 지도 변환, 프레임, 서버.</summary>
public class DashTests
{
    private static AccSnapshot Snapshot(Action<byte[], byte[], byte[]> fill)
    {
        var phy = new byte[AccLayout.PhysicsSize];
        var gfx = new byte[AccLayout.GraphicsSize];
        var st = new byte[AccLayout.StaticSize];
        fill(phy, gfx, st);
        return AccSharedMemory.Parse(phy, gfx, st);
    }

    private static void I(byte[] b, int off, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(off), v);
    private static void F(byte[] b, int off, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(off), v);
    private static void W(byte[] b, int off, string v) => Encoding.Unicode.GetBytes(v).CopyTo(b, off);

    [Fact]
    public void Layout_FillsWhatIsMissingOrBroken()
    {
        var y = new DashLayout { Cells = ["pos", "<b>", "none"], Panels = null!, Nums = ["kmh"], Pages = ["race", "nope", "drive"] }.Clean();
        Assert.Equal(["pos", "tcc", "none", "bb", "map", "fuel", "fuellap", "fuelleft"], y.Cells);
        Assert.Equal(DashLayout.DefaultPanels, y.Panels);
        Assert.Equal(12, y.Nums.Length);
        Assert.Equal("kmh", y.Nums[0]);
        Assert.Equal(["drive", "race"], y.Pages);
        Assert.Equal(DashLayout.AllPages, new DashLayout { Pages = [] }.Clean().Pages);
    }

    [Fact]
    public void SharedMemory_ParsesDashboardFields()
    {
        var s = Snapshot((phy, gfx, st) =>
        {
            F(phy, AccLayout.Physics.Fuel, 42.5f); I(phy, AccLayout.Physics.Gear, 6); I(phy, AccLayout.Physics.Rpm, 7420);
            for (int k = 0; k < 4; k++)
            {
                F(phy, AccLayout.Physics.WheelsPressure + k * 4, 27 + k * 0.1f);
                F(phy, AccLayout.Physics.TyreCoreTemp + k * 4, 80 + k);
                F(phy, AccLayout.Physics.BrakeTemp + k * 4, 400 + k);
            }
            F(phy, AccLayout.Physics.AirTemp, 22); F(phy, AccLayout.Physics.RoadTemp, 31);
            F(phy, AccLayout.Physics.BrakeBias, 0.775f); I(phy, AccLayout.Physics.PitLimiterOn, 1);
            F(gfx, AccLayout.Graphics.SessionTimeLeft, 741000); I(gfx, AccLayout.Graphics.Flag, 2);
            I(gfx, AccLayout.Graphics.Tc, 3); I(gfx, AccLayout.Graphics.TcCut, 2); I(gfx, AccLayout.Graphics.EngineMap, 0); I(gfx, AccLayout.Graphics.Abs, 4);
            F(gfx, AccLayout.Graphics.FuelXLap, 3.21f); I(gfx, AccLayout.Graphics.IDeltaLapTime, -232);
            I(gfx, AccLayout.Graphics.IEstimatedLapTime, 107267); F(gfx, AccLayout.Graphics.FuelEstimatedLaps, 13.2f);
            I(gfx, AccLayout.Graphics.TrackGripStatus, 2); I(gfx, AccLayout.Graphics.IsValidLap, 1);
            I(st, AccLayout.Static.MaxRpm, 8000); F(st, AccLayout.Static.MaxFuel, 120); I(st, AccLayout.Static.NumCars, 25);
            W(st, AccLayout.Static.CarModel, "porsche_718_cayman_gt4_mr");
        });
        var t = s.Tele!;
        Assert.Equal((6, 7420, 8000), (t.Gear, t.Rpm, t.MaxRpm));
        Assert.Equal((42.5f, 120f, 3.21f, 13.2f), (t.Fuel, t.MaxFuel, t.FuelPerLap, t.FuelLaps));
        Assert.Equal([27f, 27.1f, 27.2f, 27.3f], t.TyrePsi);
        Assert.Equal([80f, 81, 82, 83], t.TyreTemp);
        Assert.Equal([400f, 401, 402, 403], t.BrakeTemp);
        Assert.Equal(57.5, t.BrakeBias);                     // 0.775 × 100 − 20 (케이맨 GT4)
        Assert.Equal((3, 2, 4, 1), (t.Tc, t.TcCut, t.Abs, t.EngineMap));   // 엔진 맵은 게임 화면처럼 1부터
        Assert.True(t.PitLimiter);
        Assert.Equal((22f, 31f, 2, 2), (t.AirTemp, t.RoadTemp, t.Grip, t.Flag));
        Assert.Equal((741000f, -232, 107267, 25), (t.SessionLeftMs, t.GameDeltaMs, t.EstimatedMs, t.ActiveCars));
        Assert.True(s.IsValidLap);   // 기존 값도 그대로 (페이지를 키워도 위치가 같다)
    }

    /// <summary>세로로 긴 직사각형 서킷 (가로 300m, 세로 1000m), 모서리 4곳에서 느려진다.</summary>
    private static LapTrace TallRect()
    {
        var pts = new List<(float X, float Z, bool Slow)>();
        void Line(float x0, float z0, float x1, float z1)
        {
            for (int i = 0; i < 100; i++) pts.Add((x0 + (x1 - x0) * i / 100, z0 + (z1 - z0) * i / 100, i < 6 || i > 94));
        }
        Line(0, 0, 0, 1000); Line(0, 1000, 300, 1000); Line(300, 1000, 300, 0); Line(300, 0, 0, 0);
        var raw = new List<TraceSample>();
        double dist = 0, total = 2600, t = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0)
            {
                double d = Math.Sqrt(Math.Pow(pts[i].X - pts[i - 1].X, 2) + Math.Pow(pts[i].Z - pts[i - 1].Z, 2));
                dist += d;
                t += d / (pts[i].Slow ? 20 : 60) * 1000;
            }
            raw.Add(new TraceSample((float)(dist / total), (int)t, pts[i].X, pts[i].Z, pts[i].Slow ? 70 : 220, 1, 0));
        }
        return LapTrace.Build(raw, (int)t + 100)!;
    }

    [Fact]
    public void DashTrack_LaysTallTrackOnItsSide()
    {
        var track = DashTrack.Build("monza", TallRect())!;
        Assert.InRange(track.Height, 250, 350);               // 1000×300으로 눕는다
        var doc = JsonDocument.Parse(track.Json).RootElement;
        Assert.Equal("Monza", doc.GetProperty("name").GetString());
        Assert.Equal("Autodromo Nazionale Monza", doc.GetProperty("official").GetString());
        Assert.StartsWith("M", doc.GetProperty("d").GetString());
        // 차 위치도 같은 변환: 서킷의 네 모서리는 지도 네 모서리로
        foreach (var (x, z) in new[] { (0f, 0f), (0f, 1000f), (300f, 1000f), (300f, 0f) })
        {
            var (u, v) = track.Map(x, z);
            Assert.True((u < 5 || u > 995) && (v < 5 || v > track.Height - 5), $"({x},{z}) → ({u},{v})");
        }
        Assert.Null(DashTrack.Build("monza", null));
    }

    [Fact]
    public void DashFrame_CombinesStateTelemetryAndTiming()
    {
        var s = Snapshot((phy, gfx, st) =>
        {
            I(phy, AccLayout.Physics.Gear, 0); I(phy, AccLayout.Physics.Rpm, 3000); F(phy, AccLayout.Physics.SpeedKmh, 12.4f);
            I(gfx, AccLayout.Graphics.IBestTime, 107499); I(gfx, AccLayout.Graphics.ILastTime, AccLayout.InvalidTime);
            I(gfx, AccLayout.Graphics.Flag, 1);
        });
        var live = new LiveState(GameState.Live, "monza", "ferrari_296_gt3", "QUALIFY", "dry_compound", LapNumber: 5, CurrentMs: 91500, RacePosition: 1);
        var tv = new TimingView(true, 5, 91500, true, true, -232f, [30000, null, null], [Pace.Purple, Pace.None, Pace.None], 1,
            new Pace[TimingBoard.Minis], Pace.None, "", TargetMs: 107499, TargetLabel: "SESSION BEST");

        var f = JsonDocument.Parse(DashFrame.Build(live, s.Tele, tv, null)).RootElement;
        Assert.Equal("live", f.GetProperty("state").GetString());
        Assert.Equal("R", f.GetProperty("gear").GetString());
        Assert.Equal(12, f.GetProperty("kmh").GetInt32());
        Assert.Equal(-232, f.GetProperty("delta").GetInt32());
        Assert.Equal("세션 최고 대비", f.GetProperty("deltaLabel").GetString());
        Assert.Equal(107499, f.GetProperty("best").GetInt32());
        Assert.Equal(JsonValueKind.Null, f.GetProperty("last").ValueKind);      // 기록 없음(int 최댓값)은 비운다
        Assert.Equal("예선", f.GetProperty("session").GetString());
        Assert.Equal("blue", f.GetProperty("flag").GetString());
        var sec = f.GetProperty("sectors");
        Assert.Equal(("purple", "cur", ""), (sec[0].GetProperty("pace").GetString(), sec[1].GetProperty("pace").GetString(), sec[2].GetProperty("pace").GetString()));

        var menu = JsonDocument.Parse(DashFrame.Build(new LiveState(GameState.Menu), null, null, null)).RootElement;
        Assert.Equal("menu", menu.GetProperty("state").GetString());
    }

    [Fact]
    public async Task WebServer_ServesPageAndStreamsFrames()
    {
        using var server = new WebServer(new() { ["/index.html"] = ("text/html; charset=utf-8", "<html>대시</html>"u8.ToArray()) })
        {
            DashSource = () => "{\"state\":\"menu\"}",
            Track = "{\"id\":\"monza\"}",
            Layout = "{\"cells\":[]}",
        };
        server.StartLocal();   // 빈 포트 아무거나, 이 PC 안에서만

        string page = await Get(server.LocalPort, "/", untilEnd: true);
        Assert.StartsWith("HTTP/1.1 200", page);
        Assert.Contains("<html>대시</html>", page);
        Assert.StartsWith("HTTP/1.1 404", await Get(server.LocalPort, "/nothing", untilEnd: true));

        string events = await Get(server.LocalPort, "/events", untilEnd: false);
        Assert.Contains("text/event-stream", events);
        Assert.Contains("event: track\ndata: {\"id\":\"monza\"}", events);
        Assert.Contains("event: layout\ndata: {\"cells\":[]}", events);
        Assert.Contains("data: {\"state\":\"menu\"}", events);
    }

    [Fact]
    public async Task WebServer_RejectsWrongKey()
    {
        using var server = new WebServer(new()
        {
            ["/index.html"] = ("text/html", "<html></html>"u8.ToArray()),
            ["/app/app.js"] = ("text/javascript", "1"u8.ToArray()),
        }) { Key = "abc23456" };
        server.StartLocal();
        Assert.StartsWith("HTTP/1.1 403", await Get(server.LocalPort, "/", untilEnd: true));
        Assert.StartsWith("HTTP/1.1 403", await Get(server.LocalPort, "/events?k=wrong", untilEnd: true));
        Assert.StartsWith("HTTP/1.1 403", await Get(server.LocalPort, "/api/combos", untilEnd: true));
        Assert.StartsWith("HTTP/1.1 200", await Get(server.LocalPort, "/?k=abc23456", untilEnd: true));
        Assert.StartsWith("HTTP/1.1 200", await Get(server.LocalPort, "/app/app.js", untilEnd: true));   // 기록이 없는 파일은 키 없이
        Assert.Equal(8, WebServer.NewKey().Length);
        Assert.True(WebServer.IsPrivate(System.Net.IPAddress.Parse("192.168.137.1")));
        Assert.False(WebServer.IsPrivate(System.Net.IPAddress.Parse("218.53.229.140")));
    }

    [Fact]
    public async Task WebServer_RoutesApiAndAnnouncesChanges()
    {
        WebRequest? seen = null;
        using var server = new WebServer([])
        {
            Key = "k2345678",
            LiveSource = () => "{\"state\":\"wait\"}",
            Api = r => { seen = r; return Task.FromResult(WebResponse.Json("{\"ok\":true}")); },
        };
        server.StartLocal();
        string res = await Send(server.LocalPort, "POST", "/api/set?k=k2345678", "{\"name\":\"pbSound\",\"value\":true}");
        Assert.StartsWith("HTTP/1.1 200", res);
        Assert.Contains("{\"ok\":true}", res);
        Assert.Equal("POST", seen!.Method);
        Assert.Equal("/api/set", seen.Path);
        Assert.False(seen.Remote);
        Assert.Contains("pbSound", seen.Body);

        // 기록이 바뀌면 열린 앱 화면에 "changed"를 보낸다
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", server.LocalPort);
        var s = c.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes("GET /api/live?k=k2345678 HTTP/1.1\r\nHost: x\r\n\r\n"));
        var sb = new StringBuilder();
        var buf = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        bool notified = false;
        while (!sb.ToString().Contains("event: changed"))
        {
            int n = await s.ReadAsync(buf, cts.Token);
            if (n == 0) break;
            sb.Append(Encoding.UTF8.GetString(buf, 0, n));
            if (!notified && sb.ToString().Contains("data: {\"state\":\"wait\"}")) { server.NotifyChanged(); notified = true; }
        }
        Assert.Contains("event: changed", sb.ToString());
        // 업데이트 진행률 같은 설정 값은 따로 알린다: 기록을 보는 화면이 다시 읽지 않게
        sb.Clear();
        server.NotifySettings();
        while (!sb.ToString().Contains("event: settings")) sb.Append(Encoding.UTF8.GetString(buf, 0, await s.ReadAsync(buf, cts.Token)));
        Assert.DoesNotContain("event: changed", sb.ToString());
    }

    private static async Task<string> Send(int port, string method, string path, string body)
    {
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", port);
        var s = c.GetStream();
        var bytes = Encoding.UTF8.GetBytes(body);
        await s.WriteAsync(Encoding.ASCII.GetBytes($"{method} {path} HTTP/1.1\r\nHost: x\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\n\r\n"));
        await s.WriteAsync(bytes);
        using var r = new StreamReader(s, Encoding.UTF8);
        return await r.ReadToEndAsync();
    }

    /// <summary>요청을 보내고 응답을 읽는다. untilEnd가 아니면 프레임이 올 때까지 잠깐만 읽는다 (이벤트 흐름은 끝나지 않으므로).</summary>
    private static async Task<string> Get(int port, string path, bool untilEnd)
    {
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", port);
        var s = c.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: x\r\n\r\n"));
        var sb = new StringBuilder();
        var buf = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            while (true)
            {
                int n = await s.ReadAsync(buf, cts.Token);
                if (n == 0) break;
                sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                if (!untilEnd && sb.ToString().Contains("data: {\"state\":\"menu\"}")) break;
            }
        }
        catch (OperationCanceledException) { }
        return sb.ToString();
    }
}

public class FormatWhenTests
{
    [Fact]
    public void When_UsesRelativeDays()
    {
        var now = new DateTime(2026, 12, 14, 20, 0, 0);   // 월요일
        Assert.Equal("오늘 오후 3:20", Format.When(new DateTime(2026, 12, 14, 15, 20, 0), now));
        Assert.Equal("어제 오전 9:05", Format.When(new DateTime(2026, 12, 13, 9, 5, 0), now));
        Assert.Equal("어제 오전 12:30", Format.When(new DateTime(2026, 12, 13, 0, 30, 0), now));
        Assert.Equal("3일 전 (금) 오후 12:00", Format.When(new DateTime(2026, 12, 11, 12, 0, 0), now));
        Assert.Equal("11월 2일 오후 2:00", Format.When(new DateTime(2026, 11, 2, 14, 0, 0), now));
        Assert.Equal("2025년 11월 2일 오후 2:00", Format.When(new DateTime(2025, 11, 2, 14, 0, 0), now));
    }
}
