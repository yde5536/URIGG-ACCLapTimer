using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using AccLapTimer.Core;
using Microsoft.Win32;

namespace AccLapTimer.App;

/// <summary>
/// 앱 화면(웹)의 /api/ 요청 처리.
/// 읽기(GET)는 기록 파일에서 바로 읽어 JSON으로 돌려준다 (어느 기기에서나).
/// 바꾸기(POST)는 이 PC 창에서만 온다 (서버가 다른 기기의 POST를 막는다). 창·대화상자를 다루므로 화면 스레드에서 한다.
/// </summary>
public sealed class WebApi(AppServices svc, MainWindow win)
{
    private readonly System.Windows.Threading.Dispatcher _ui = Application.Current.Dispatcher;
    private string _lanError = "";
    private readonly Dictionary<string, string> _qr = [];

    public async Task<WebResponse> Handle(WebRequest r)
    {
        try
        {
            if (r.Method == "GET") return WebResponse.Json(Get(r) ?? "null");
            if (r.Method == "POST")
            {
                using var doc = JsonDocument.Parse(r.Body.Length == 0 ? "{}" : r.Body);
                var b = doc.RootElement.Clone();
                string? msg = r.Path switch
                {
                    "/api/set" => await _ui.InvokeAsync(() => Set(b)).Task,
                    "/api/do" => await await _ui.InvokeAsync(() => Do(b)).Task,
                    _ => "없는 주소입니다.",
                };
                // 접속 키를 바꾸면 이 PC 화면도 새 키로 다시 열어야 하므로 새 키를 돌려준다 (POST는 이 PC에서만 받는다).
                string? key = r.Path == "/api/do" && b.TryGetProperty("action", out var a) && a.GetString() == "newKey" ? svc.Web.Key : null;
                return WebResponse.Json(DashJson.S(new { ok = msg == null, message = msg, key }));
            }
            return WebResponse.Text(400, "지원하지 않는 요청입니다.");
        }
        catch (Exception ex)
        {
            return WebResponse.Text(400, ex.Message);
        }
    }

    private string? Get(WebRequest r)
    {
        var store = svc.Store;
        long Id(string n) => long.TryParse(r.Q(n), out var v) ? v : 0;
        return r.Path switch
        {
            "/api/combos" => WebData.Combos(store),
            "/api/trackcars" => WebData.TrackCars(store, r.Q("track")),
            "/api/home" => WebData.Home(store),
            "/api/names" => DashJson.S(ContentNames.All),
            "/api/drive" => WebData.Drive(store, r.Q("track"), r.Q("car"), long.TryParse(r.Q("session"), out var sid) ? sid : null),
            "/api/records" => WebData.Records(store, r.Q("track"), r.Q("car"), r.Q("all") == "1"),
            "/api/comparelist" => WebData.CompareList(store, r.Q("track"), r.Q("car"), r.Q("other") == "1"),
            "/api/week" => WebData.Week(store, int.TryParse(r.Q("back"), out var back) ? Math.Clamp(back, 0, 520) : 0),
            "/api/fuel" => WebData.Fuel(store, r.Q("track"), r.Q("car"), svc.Settings.FuelSpare),
            "/api/ledart" => LedArtJson(r.Q("name")),
            "/api/csv" => DashJson.S(new { name = CsvName(r.Q("tn"), r.Q("cn")), csv = WebData.Csv(store, r.Q("track"), r.Q("car"), r.Q("tn"), r.Q("cn")) }),
            "/api/compare" => WebData.Compare(store, Id("a"), Id("b")),
            "/api/overall" => WebData.Overall(store, r.Q("track"), r.Q("car")),
            "/api/day" => WebData.Day(store, r.Q("track"), r.Q("car"), r.Q("date")),
            "/api/settings" => SettingsJson(r.Remote),
            _ => throw new InvalidOperationException("없는 주소입니다."),
        };
    }


    // ---- 설정 ----

    private string SettingsJson(bool remote)
    {
        var s = svc.Settings;
        var u = svc.Updater;
        var web = svc.Web;
        bool? autoStart;
        try { autoStart = AutoStart.IsEnabled; } catch (Exception) { autoStart = null; }

        object? lan = null;
        if (web.LanRunning)
        {
            var ips = WebServer.LanAddresses();
            string Url(string host, string page) => $"http://{host}:{web.LanPort}{page}?k={web.Key}";
            string host = ips.Count > 0 ? ips[0] : "localhost";
            var more = new List<string>();
            if (ips.Count == 0) more.Add("네트워크 연결을 찾지 못했습니다. 와이파이나 유선 연결을 확인하세요.");
            else if (!WebServer.IsPrivate(System.Net.IPAddress.Parse(ips[0])))
                more.Add("이 PC는 공유기 없이 인터넷에 바로 연결되어 있습니다. 휴대폰이 이 주소로 들어오려면 방화벽에서 \"공용 네트워크\"를 허용해야 하고, " +
                         "그러면 주소와 접속 키를 아는 사람은 인터넷 어디서든 볼 수 있습니다 (보기만 가능). " +
                         "더 안전한 방법: Windows 설정 → 네트워크 및 인터넷 → 모바일 핫스팟을 켜고 휴대폰을 그 와이파이에 연결한 뒤 이 화면을 다시 여세요 (주소가 192.168.137.1로 바뀝니다).");
            if (ips.Count > 1) more.Add("접속이 안 되면 다른 주소: " + string.Join(", ", ips.Skip(1).Select(h => Url(h, "/"))));
            string dash = Url(host, "/"), app = Url(host, "/app/");
            lan = new { dash, app, qrDash = Qr(dash), qrApp = Qr(app), more, clients = web.RemoteClients };
        }

        return DashJson.S(new
        {
            remote, version = Updater.Current.ToString(), dbPath = s.DbPath, saveTraces = s.SaveTraces, alwaysOnTop = s.AlwaysOnTop,
            pbSound = s.PbSound, purpleSound = s.PurpleSound, autoUpdate = s.AutoUpdate, widget = s.ShowWidget, autoStart,
            update = new { status = u.Status, available = u.Available?.Version.ToString(), busy = u.Busy },
            ledEnabled = s.LedEnabled, ledClock = s.LedClock, ledBrightness = s.LedBrightness, ledRotate = s.LedRotate, ledZigzag = s.LedZigzag, ledIdleDemo = s.LedIdleDemo, ledGear = (int)s.LedGear,
            ledOff = s.LedOff, ledArt = s.LedArt.Keys,
            overlayRel = s.OverlayRel, overlayStd = s.OverlayStd, overlayCars = s.OverlayCars, overlaySize = s.OverlaySize, overlayClear = s.OverlayClear,
            overlayLap = s.OverlayLap, overlayTrend = s.OverlayTrend, overlayDemo = svc.OverlayDemoOn, overlayStatus = svc.Broadcast.Status,
            dashEnabled = s.DashEnabled, port = s.DashPort, lanError = _lanError, lan,
            dashLayout = s.DashLayout ?? new(),
            claude = remote ? null : new { linked = ClaudeLink.Linked, note = s.ClaudeNote },
            gameMode = s.GameMode,
        });
    }

    /// <summary>LED 그림 한 가지: 직접 그린 것이 없으면 처음 들어 있는 그림.</summary>
    private string? LedArtJson(string name)
    {
        if (!LedPanel.ArtKeys.Contains(name)) return null;
        bool own = svc.Settings.LedArt.TryGetValue(name, out var a) && a.Ok;
        if (!own) a = LedPanel.BuiltIn(name);
        return DashJson.S(new { own, fps = a!.Fps, frames = a.Frames });
    }

    private string Qr(string text)
    {
        lock (_qr)
        {
            if (_qr.TryGetValue(text, out var v)) return v;
            using var gen = new QRCoder.QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
            var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
            return _qr[text] = "data:image/png;base64," + Convert.ToBase64String(png);
        }
    }

    /// <summary>켜고 끄는 설정 하나.</summary>
    private string? Set(JsonElement b)
    {
        string name = b.GetProperty("name").GetString() ?? "";
        var v = b.GetProperty("value");
        var s = svc.Settings;
        string? msg = null;
        switch (name)
        {
            case "saveTraces": s.SaveTraces = v.GetBoolean(); svc.Recorder.SaveTraces = s.SaveTraces; break;
            case "alwaysOnTop": s.AlwaysOnTop = v.GetBoolean(); win.SetTopmost(s.AlwaysOnTop); break;
            case "fuelSpare": svc.Recorder.FuelSpare = s.FuelSpare = Math.Clamp(v.GetInt32(), 0, 3); break;
            case "pbSound": s.PbSound = v.GetBoolean(); break;
            case "gameMode":
                var gm = v.GetString();
                if (gm is not ("auto" or "acc" or "ac")) return "알 수 없는 게임입니다.";
                s.GameMode = gm; svc.Recorder.GameMode = gm;
                break;
            case "purpleSound": s.PurpleSound = v.GetBoolean(); break;
            case "autoUpdate": s.AutoUpdate = v.GetBoolean(); break;
            case "ledEnabled": s.LedEnabled = v.GetBoolean(); break;
            case "ledClock": s.LedClock = v.GetBoolean(); break;
            case "ledIdleDemo": s.LedIdleDemo = v.GetBoolean(); break;
            case "ledZigzag": s.LedZigzag = v.GetBoolean(); break;
            case "ledGear": s.LedGear = (GearStyle)Math.Clamp(v.GetInt32(), 0, 2); svc.Led.Reload(); break;
            case "ledRotate": s.LedRotate = v.GetInt32() & 3; break;
            case "ledBrightness": s.LedBrightness = Math.Clamp(v.GetInt32(), 5, 100); break;
            case "overlayRel": s.OverlayRel = v.GetBoolean(); if (s.OverlayRel) svc.OverlayDemo(true); break;
            case "overlayStd": s.OverlayStd = v.GetBoolean(); if (s.OverlayStd) svc.OverlayDemo(true); break;
            case "overlayCars": s.OverlayCars = Math.Clamp(v.GetInt32(), 1, 5); break;
            case "overlaySize": s.OverlaySize = Math.Clamp(v.GetInt32(), 60, 200); break;
            case "overlayClear": s.OverlayClear = Math.Clamp(v.GetInt32(), 0, 100); break;
            case "overlayLap": s.OverlayLap = v.GetBoolean(); break;
            case "overlayTrend": s.OverlayTrend = v.GetBoolean(); break;
            case "widget": win.SetWidget(v.GetBoolean()); return null;
            case "autoStart":
                try { AutoStart.Set(v.GetBoolean()); }
                catch (Exception ex) { msg = $"자동 실행을 바꾸지 못했습니다. {ex.Message}"; }
                return msg;
            case "dashLayout": svc.SetDashLayout(v.ValueKind == JsonValueKind.Null ? null : v.Deserialize<DashLayout>(DashJson.Opt)); break;
            case "claudeNote": { string t = v.GetString() ?? ""; s.ClaudeNote = t.Length > 1000 ? t[..1000] : t; break; }
            case "dashEnabled":
                s.DashEnabled = v.GetBoolean();
                s.Save();
                _lanError = svc.SetDash(s.DashEnabled) ?? "";
                return _lanError.Length > 0 ? _lanError : null;
            case "port":
                if (!int.TryParse(v.ToString(), out int p) || p is < 1024 or > 65535) return "포트는 1024~65535 사이 숫자로 적어 주세요.";
                s.DashPort = p;
                s.Save();
                _lanError = s.DashEnabled ? svc.SetDash(true) ?? "" : "";
                return _lanError.Length > 0 ? _lanError : null;
            default: return "알 수 없는 설정입니다.";
        }
        try { s.Save(); } catch (Exception ex) { msg = ex.Message; }
        return msg;
    }

    /// <summary>버튼 동작.</summary>
    private async Task<string?> Do(JsonElement b)
    {
        string action = b.GetProperty("action").GetString() ?? "";
        switch (action)
        {
            case "chime": Sound.PlayChime(); return null;
            case "purple": Sound.PlayPurple(); return null;
            case "ledModule":
            {
                string m = b.GetProperty("name").GetString() ?? "";
                if (!LedOptions.Modules.Contains(m)) return null;
                svc.Settings.LedOff = [.. svc.Settings.LedOff.Where(x => x != m), .. b.GetProperty("on").GetBoolean() ? Array.Empty<string>() : [m]];
                svc.Settings.Save(); svc.Led.Reload();
                return null;
            }
            case "ledArtSet":
            {
                string k = b.GetProperty("name").GetString() ?? "";
                if (!LedPanel.ArtKeys.Contains(k)) return null;
                var all = new Dictionary<string, LedArt>(svc.Settings.LedArt);
                if (b.TryGetProperty("frames", out var fr) && fr.ValueKind == JsonValueKind.Array)
                {
                    var a = new LedArt { Fps = b.GetProperty("fps").GetInt32(), Frames = [.. fr.EnumerateArray().Select(f => f.GetString() ?? "")] };
                    if (!a.Ok) return "그림을 저장하지 못했습니다.";
                    all[k] = a;
                }
                else all.Remove(k);                       // 원래 그림으로
                svc.Settings.LedArt = all;
                svc.Settings.Save(); svc.Led.Reload();
                return null;
            }
            case "overlayDemo": svc.OverlayDemo(); return null;
            case "overlayReset": win.ResetOverlay(); return null;
            case "ledDemo": svc.Led.Demo(b.GetProperty("name").GetString() ?? ""); return null;
            case "update": return await Update();
            case "changeDb": return ChangeDb();
            case "openFolder": OpenFolder(); return null;
            case "claudeLink": return await Task.Run(ClaudeLink.Link);
            case "claudeUnlink": return ClaudeLink.Unlink();
            case "newKey": svc.NewKey(); win.KeyChanged(); return null;
            case "openDevices": win.OpenDevices(); return null;
            case "openDash":
                // 이 PC 안 주소로 연다 (다른 기기 접속을 꺼 두어도 볼 수 있다)
                Open($"http://127.0.0.1:{svc.Web.LocalPort}/?k={svc.Web.Key}");
                return null;
            case "openUrl":
                var url = b.GetProperty("url").GetString() ?? "";
                if (url.StartsWith("https://")) Open(url);
                return null;
            case "copy":
                try { Clipboard.SetText(b.GetProperty("text").GetString() ?? ""); } catch (Exception) { }
                return null;
            case "setTarget":
            {
                // 목표 랩타임: "2:03.500", "123.5" 같은 글. 비우면 지운다.
                string text = b.GetProperty("value").GetString()?.Trim() ?? "";
                int? ms = null;
                if (text.Length > 0)
                {
                    if (Format.ParseLap(text) is not int v || v < 10000 || v > 3600000) return "랩타임은 2:03.500처럼 적어 주세요.";
                    ms = v;
                }
                svc.Store.SetTarget(b.GetProperty("track").GetString() ?? "", b.GetProperty("car").GetString() ?? "", ms);
                svc.Web.NotifyChanged();
                return null;
            }
            case "setNote":
                svc.Store.SetNote(b.GetProperty("id").GetInt64(), b.GetProperty("note").GetString());
                svc.Web.NotifyChanged();
                return null;
            case "exportCsv":
                return ExportCsv(b.GetProperty("track").GetString() ?? "", b.GetProperty("car").GetString() ?? "",
                    b.GetProperty("trackName").GetString() ?? "", b.GetProperty("carName").GetString() ?? "");
            case "deleteSession":
                svc.Store.DeleteSession(b.GetProperty("id").GetInt64());
                svc.Recorder.DataChanged();
                svc.NotifyDataChanged();
                return null;
            default: return "알 수 없는 동작입니다.";
        }
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
    }

    private async Task<string?> Update()
    {
        var u = svc.Updater;
        if (u.Available == null) { await u.CheckAsync(); return null; }
        if (svc.Recorder.State.State is GameState.Live or GameState.Pause &&
            MessageBox.Show(win, "지금 주행 중입니다. 업데이트하면 프로그램이 잠깐 닫혀 이번 랩 기록이 끊길 수 있습니다.\n계속할까요?",
                "업데이트", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return null;
        if (await u.DownloadAsync() is string path) Updater.InstallAndExit(path);
        return null;
    }

    private string? ChangeDb()
    {
        var cur = svc.Settings.DbPath;
        var dlg = new SaveFileDialog
        {
            Title = "기록 파일 위치", Filter = "SQLite 기록 파일 (*.db)|*.db|모든 파일|*.*",
            InitialDirectory = Path.GetDirectoryName(cur), FileName = Path.GetFileName(cur), OverwritePrompt = false,
        };
        if (dlg.ShowDialog(win) != true) return null;
        var path = dlg.FileName;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(cur), StringComparison.OrdinalIgnoreCase)) return null;

        bool move = false;
        if (File.Exists(path))
        {
            // 이미 있는 파일을 고르면 그 기록을 그대로 쓴다 (다른 PC에서 쓰던 파일 등)
            if (MessageBox.Show(win, "선택한 파일의 기록을 사용합니다. 지금 파일은 그대로 남습니다.", "기록 파일 변경",
                    MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return null;
        }
        else if (File.Exists(cur))
        {
            var r = MessageBox.Show(win, "지금까지의 기록을 새 위치로 옮길까요?\n\n예: 옮겨서 이어 쓰기\n아니요: 새 위치에서 빈 기록으로 시작 (지금 파일은 그대로 남음)",
                "기록 파일 변경", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return null;
            move = r == MessageBoxResult.Yes;
        }
        try { svc.ChangeDbPath(path, move); }
        catch (Exception ex) { return $"기록 파일을 바꾸지 못했습니다. {ex.Message}"; }
        return null;
    }

    private static string CsvName(string trackName, string carName) =>
        string.Concat($"랩기록_{trackName}_{carName}_{DateTime.Now:yyyyMMdd}.csv".Replace(' ', '_').Split(Path.GetInvalidFileNameChars()));

    private string? ExportCsv(string track, string car, string trackName, string carName)
    {
        var dlg = new SaveFileDialog
        {
            Title = "CSV로 내보내기", Filter = "CSV 파일 (*.csv)|*.csv", FileName = CsvName(trackName, carName),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(win) != true) return null;
        try { File.WriteAllText(dlg.FileName, WebData.Csv(svc.Store, track, car, trackName, carName), new System.Text.UTF8Encoding(true)); }
        catch (Exception ex) { return $"파일을 쓰지 못했습니다. {ex.Message}"; }
        return null;
    }

    private void OpenFolder()
    {
        var p = svc.Settings.DbPath;
        if (File.Exists(p)) Process.Start("explorer.exe", $"/select,\"{p}\"");
        else if (Path.GetDirectoryName(p) is { } d && Directory.Exists(d)) Process.Start("explorer.exe", $"\"{d}\"");
    }
}
