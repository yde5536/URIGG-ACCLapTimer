using System.IO;
using System.Media;
using System.Text.Json;
using AccLapTimer.Core;
using Microsoft.Win32;

namespace AccLapTimer.App;

/// <summary>설정 (프로그램을 다시 켜도 유지되도록 %APPDATA%에 JSON으로 저장).</summary>
public sealed class AppSettings
{
    public string DbPath { get; set; } = DefaultDbPath;
    public bool SaveTraces { get; set; } = true;
    /// <summary>게임: "auto"(실행 중인 프로그램으로 고른다), "acc", "ac"(원래 아세토코르사).</summary>
    public string GameMode { get; set; } = "auto";
    public bool AlwaysOnTop { get; set; }
    public bool PbSound { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public bool PurpleSound { get; set; } = true;
    public bool ShowWidget { get; set; }
    public bool DashEnabled { get; set; }
    public int DashPort { get; set; } = DashDefaultPort;
    public string DashKey { get; set; } = "";
    public const int DashDefaultPort = 8730;
    public int FuelSpare { get; set; } = 1;           // 레이스 연료 계산에 더할 여유 랩
    public DashLayout? DashLayout { get; set; }       // 대시보드 화면 구성 (없으면 처음 구성)
    public bool LedEnabled { get; set; }
    public int LedBrightness { get; set; } = 30;      // %
    public bool LedClock { get; set; } = true;
    public int LedRotate { get; set; }                // 시계 방향 90도씩
    public bool LedZigzag { get; set; }
    public bool LedIdleDemo { get; set; }             // 쉬는 동안 시연을 되풀이
    public List<string> LedOff { get; set; } = [];    // 끈 알림 (LedOptions.Modules)
    public GearStyle LedGear { get; set; } = GearStyle.Fade;
    public Dictionary<string, LedArt> LedArt { get; set; } = [];   // 직접 그린 그림

    /// <summary>LED 스레드가 읽는 사본. 설정이 바뀔 때마다 새로 만든다.</summary>
    public LedOptions LedOptions() => new(LedOff.ToHashSet(), LedArt.Where(a => a.Value?.Ok == true).ToDictionary(a => a.Key, a => a.Value), LedGear);
    public string ClaudeNote { get; set; } = "";      // 클로드에게 알려 줄 내 정보
    public bool OverlayRel { get; set; }              // 간격표 (앞뒤 차)
    public bool OverlayStd { get; set; }              // 순위표
    public int OverlayCars { get; set; } = 3;         // 앞뒤로 보일 차 수
    public int OverlaySize { get; set; } = 100;       // %
    public int OverlayClear { get; set; } = 20;       // 배경 투명도 %
    public bool OverlayLap { get; set; } = true;
    public bool OverlayTrend { get; set; } = true;
    public Dictionary<string, double[]> OverlayPos { get; set; } = [];   // 창 → [가로, 세로, 오른쪽 끝 기준인지, 아래 끝 기준인지]
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double[]? DevicesWindow { get; set; }      // 화면·장치 창 [왼쪽, 위, 너비, 높이]

    // 시험용: 이 환경 변수가 있으면 설정과 기록을 모두 그 폴더에 둔다 (실제 기록을 건드리지 않고 시험하려고).
    private static readonly string? TestDir = Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA");

    // 기본 DB 위치: 문서 폴더. 프로그램 폴더에 두면 업데이트나 이동 때 기록을 잃기 쉽다.
    public static string DefaultDbPath => TestDir != null ? Path.Combine(TestDir, "laps.db") : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ACC 랩타임 기록기", "laps.db");   // 앱의 예전 이름. 폴더를 바꾸면 쌓인 기록을 못 찾으므로 그대로 둔다

    private static string FilePath => TestDir != null ? Path.Combine(TestDir, "settings.json") : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AccLapTimer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception) { /* 설정 파일이 깨졌으면 기본값으로 시작한다 */ }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // 쓰는 도중에 꺼지면 설정이 통째로 사라지므로, 옆에 다 쓴 다음 바꿔치기한다
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, overwrite: true);
    }
}

/// <summary>화면들이 함께 쓰는 것: 설정, 저장소, 기록기. DB 위치를 바꾸면 저장소와 기록기를 새로 만든다.</summary>
public sealed class AppServices : IDisposable
{
    public AppSettings Settings { get; } = AppSettings.Load();
    public LapStore Store { get; private set; } = null!;
    public Recorder Recorder { get; private set; } = null!;
    public Updater Updater { get; } = new();
    public PurpleWatcher Purple { get; private set; } = null!;
    public TimingBoard Timing { get; private set; } = null!;
    public WebServer Web { get; } = new(WebFiles());
    public LedService Led { get; }
    public RaceBoard Race { get; } = new();
    public BcClient Broadcast { get; }

    private volatile TimingView? _dashTiming;
    private volatile DashTrack? _dashTrack;
    private string? _dashTrackKey;
    private bool _dashTrackRetry;

    /// <summary>설치 프로그램으로 설치된 실행 파일인지 (개발 중 실행에서는 자동 업데이트를 하지 않는다).</summary>
    public static bool IsInstalled =>
        Path.GetDirectoryName(Environment.ProcessPath) is { } dir && File.Exists(Path.Combine(dir, "unins000.exe"));

    /// <summary>랩이 저장됐을 때 (화면 스레드에서 호출된다).</summary>
    public event Action<LapSaved>? LapSaved;

    /// <summary>DB가 바뀌었거나 세션이 지워졌을 때 화면들이 다시 읽도록.</summary>
    public event Action? DataChanged;

    private readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Application.Current.Dispatcher;

    public AppServices()
    {
        OpenStore(Settings.DbPath);
        Led = new LedService(Settings, clock => new LedInput(Recorder.State, Recorder.Telemetry, _dashTiming, DateTime.Now, clock),
            () => Web.LedClients > 0);
        Broadcast = new BcClient(Race, () => (Settings.OverlayRel || Settings.OverlayStd || Web.DashClients > 0) && RacingNow);
        StartWeb();
        _ = Task.Run(ClaudeLink.Refresh);
    }

    /// <summary>다른 차와 함께 달리는 세션을 주행 중인지. 핫랩처럼 혼자 달리는 세션에서는 표를 띄우지 않는다.</summary>
    private bool RacingNow => Recorder.State is { State: GameState.Live or GameState.Pause, Session: "PRACTICE" or "QUALIFY" or "RACE" };

    private volatile OverlayView _overlay = OverlayView.None;
    private int _overlayAt;
    private DateTime _overlayDemo;

    /// <summary>자리를 맞출 수 있게 예시 표를 잠깐 띄운다. 이미 떠 있으면 끈다.</summary>
    public void OverlayDemo(bool? on = null) =>
        _overlayDemo = on ?? _overlayDemo < DateTime.Now ? DateTime.Now.AddSeconds(on == true ? 15 : 60) : default;
    public bool OverlayDemoOn => _overlayDemo > DateTime.Now;

    /// <summary>오버레이에 그릴 표. 화면 타이머가 0.1초마다 부르고, 계산은 0.3초마다 한다 (숫자가 너무 자주 바뀌면 읽기 어렵다).</summary>
    public OverlayView OverlayTick()
    {
        if (RacingNow)
        {
            if (_overlayAt++ % 3 == 0)
            {
                var t = Recorder.Telemetry;
                int left = t is { SessionLeftMs: > 0 } ? (int)(t.SessionLeftMs / 1000) : 0;
                string note = left <= 0 ? "" : left >= 3600 ? $"{left / 3600}:{left / 60 % 60:00}:{left % 60:00}" : $"{left / 60}:{left % 60:00}";
                _overlay = Broadcast.Connected ? Race.View(t?.MyCarId ?? -1, Settings.OverlayCars, note) : OverlayView.None;
            }
        }
        else if (_overlayAt > 0) { _overlay = OverlayView.None; _overlayAt = 0; Race.Reset(); }
        return _overlay.Rel.Length == 0 && OverlayDemoOn ? RaceBoard.Demo(Settings.OverlayCars) : _overlay;
    }

    private void OpenStore(string path)
    {
        Store = new LapStore(path);
        Purple = new PurpleWatcher(Store);
        Timing = new TimingBoard(Store);
        ContentNames.Load(Store);
        Recorder = new Recorder(Store) { SaveTraces = Settings.SaveTraces, FuelSpare = Settings.FuelSpare, GameMode = Settings.GameMode };
        // AC1 차·서킷 이름을 새로 읽으면 열린 화면에 이름이 바로 보이게
        Recorder.NamesLearned += () => _ui.BeginInvoke(() => Web.NotifyChanged());
        Recorder.LapSaved += e => _ui.BeginInvoke(() =>
        {
            bool pbChime = e.IsPersonalBest && Settings.PbSound;
            if (pbChime) Sound.PlayChime();
            // 마지막 섹터는 랩이 끝나야 알 수 있다. 개인 최고 소리가 났으면 겹치지 않게 생략.
            if (Purple.OnLapSaved(e) && Settings.PurpleSound && !pbChime) Sound.PlayPurple();
            Timing.OnLapSaved(e, DateTime.Now);
            DashLapSaved();
            Web.NotifyChanged();
            LapSaved?.Invoke(e);
        });
        // 트랙을 벗어난 뒤 다시 시작한 랩이 남으면 열린 화면(하루 탭·트랙 이탈 지도)을 새로 고친다
        Recorder.LapAborted += _ => _ui.BeginInvoke(() => Web.NotifyChanged());
        Recorder.Error += ex => System.Diagnostics.Debug.WriteLine(ex);
        Recorder.Start();
    }

    /// <summary>
    /// DB 위치를 바꾼다. move가 true면 기존 파일을 새 위치로 옮긴다.
    /// 새 파일을 열 수 없으면(기록 파일이 아님, 쓸 수 없는 폴더 등) 원래 파일로 되돌리고 오류를 던진다: 기록이 멈춘 채로 남지 않게.
    /// </summary>
    public void ChangeDbPath(string newPath, bool move)
    {
        string old = Store.Path;
        bool moved = false;
        Recorder.Dispose();
        LapStore.ReleaseFiles();   // 열린 연결을 닫아야 파일을 옮길 수 있다
        try
        {
            if (move && File.Exists(old) && !File.Exists(newPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
                File.Move(old, newPath);
                moved = true;
            }
            OpenStore(newPath);
        }
        catch (Exception)
        {
            LapStore.ReleaseFiles();
            if (moved) File.Move(newPath, old);
            OpenStore(old);
            throw;
        }
        Settings.DbPath = newPath;     // 열리는 것을 확인한 뒤에만 남긴다: 못 여는 파일이 남으면 다음에 켜지지 않는다
        Settings.Save();
        _dashTrackKey = null;
        NotifyDataChanged();
    }

    public void NotifyDataChanged() { Web.NotifyChanged(); DataChanged?.Invoke(); }

    // ---- 앱 화면·휴대폰 대시보드 서버 ----

    /// <summary>
    /// 내장 파일: 휴대폰 대시보드(Dash/)와 앱 화면(Web/). 리소스 이름 "Dash.xxx" → "/xxx", "Web.xxx" → "/app/xxx".
    /// </summary>
    private static Dictionary<string, (string, byte[])> WebFiles()
    {
        var asm = typeof(AppServices).Assembly;
        var files = new Dictionary<string, (string, byte[])>();
        foreach (var name in asm.GetManifestResourceNames())
        {
            string? path = name.StartsWith("Dash.") ? "/" + name[5..] : name.StartsWith("Web.") ? "/app/" + name[4..] : null;
            if (path == null) continue;
            using var s = asm.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            string type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
                ".json" => "application/manifest+json; charset=utf-8", ".png" => "image/png", ".jpg" => "image/jpeg", ".mp4" => "video/mp4", _ => "application/octet-stream",
            };
            files[path] = (type, ms.ToArray());
        }
        return files;
    }

    private void StartWeb()
    {
        if (Settings.DashKey.Length < 6) { Settings.DashKey = WebServer.NewKey(); Settings.Save(); }
        Web.Key = Settings.DashKey;
        Web.DashSource = () => DashFrame.Build(Recorder.State, Recorder.Telemetry, _dashTiming, _dashTrack, _overlay);
        Web.LiveSource = () => WebData.Live(Recorder.State, Settings.ShowWidget);
        Web.LedSource = Led.PreviewJson;
        Web.StartLocal();
        SetDashLayout(Settings.DashLayout);
        if (Settings.DashEnabled) SetDash(true);
    }

    /// <summary>다른 기기 접속(휴대폰 대시보드·태블릿 앱 화면)을 켜거나 끈다. 켜지 못하면(포트 사용 중 등) 오류 문장을 돌려준다.</summary>
    public string? SetDash(bool on)
    {
        Web.StopLan();
        if (!on) return null;
        try { Web.StartLan(Settings.DashPort); return null; }
        catch (System.Net.Sockets.SocketException ex)
        {
            return ex.SocketErrorCode == System.Net.Sockets.SocketError.AddressAlreadyInUse
                ? $"포트 {Settings.DashPort}을(를) 다른 프로그램이 쓰고 있습니다. 다른 포트로 바꿔 주세요."
                : ex.Message;
        }
    }

    /// <summary>접속 키를 새로 만든다 (이미 열린 다른 기기 화면은 다음 접속 때 막힌다).</summary>
    public void NewKey()
    {
        Settings.DashKey = WebServer.NewKey();
        Settings.Save();
        Web.Key = Settings.DashKey;
    }

    /// <summary>대시보드 화면 구성을 바꾼다. 열려 있는 대시보드도 바로 따라 바뀐다. null이면 처음 구성.</summary>
    public void SetDashLayout(DashLayout? v)
    {
        Settings.DashLayout = v?.Clean();
        Web.Layout = DashJson.S(Settings.DashLayout ?? new());
    }

    /// <summary>화면 타이머(0.1초마다)가 부른다: 타이밍 계산을 넘겨주고, 서킷이 바뀌면 지도를 새로 만든다.</summary>
    public void DashTick(LiveState st, TimingView tv)
    {
        _dashTiming = tv;                    // LED 패널도 쓴다
        if (Web.DashClients == 0) return;
        if (st.State is not (GameState.Live or GameState.Pause) || st.Track.Length == 0) return;
        string key = st.Track + "|" + st.Car;
        if (key == _dashTrackKey && !_dashTrackRetry) return;
        _dashTrackKey = key;
        _dashTrackRetry = false;
        // 이 차의 주행 기록이 없으면 같은 서킷의 다른 차 기록으로 지도를 그린다
        var row = Store.BestLapWithTrace(st.Track, st.Car) ?? Store.BestLapWithTraceOnTrack(st.Track);
        var track = DashTrack.Build(st.Track, row == null ? null : Store.LoadTrace(row.Id));
        _dashTrack = track;
        Web.Track = track?.Json ?? "null";
    }

    /// <summary>랩이 저장되면: 지도가 아직 없던 서킷이면 방금 랩으로 다시 만든다.</summary>
    private void DashLapSaved()
    {
        if (_dashTrack == null) _dashTrackRetry = true;
    }

    /// <summary>
    /// 자동 업데이트: 켜자마자, 그 뒤로 6시간마다 새 버전을 확인한다.
    /// 새 버전이 있으면 받아 두고, 주행 중(주행·일시정지)이 아닐 때 설치한다. 설치하면 프로그램이 다시 켜진다.
    /// </summary>
    public async void StartAutoUpdate()
    {
        if (!IsInstalled) return;
        await Task.Delay(TimeSpan.FromSeconds(5));     // 켜는 동안은 화면을 먼저 띄운다
        if (Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA") == null) await Task.Run(Updater.DeleteOldInstallers);
        while (true)
        {
            if (Settings.AutoUpdate && await Updater.CheckAsync() != null && await Updater.DownloadAsync() is string path)
            {
                while (Recorder.State.State is GameState.Live or GameState.Pause)
                    await Task.Delay(TimeSpan.FromSeconds(5));
                if (Settings.AutoUpdate) { Updater.InstallAndExit(path); return; }     // 기다리는 동안 껐으면 설치하지 않는다
            }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    public void Dispose()
    {
        Led.Dispose();
        Broadcast.Dispose();
        Web.Dispose();
        Recorder.Dispose();
    }
}

/// <summary>Windows 시작 시 자동 실행 (현재 사용자 Run 키, 관리자 권한 불필요).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "AccLapTimer";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, false);
    }
}

/// <summary>
/// 알림음. 소리 파일 없이 메모리에서 짧은 음을 만들어 재생한다.
/// 개인 최고(두 음, 올라가는 화음)와 퍼플 섹터(짧고 높은 한 음)를 다르게 해 귀로 구분되게 했다.
/// </summary>
public static class Sound
{
    private static byte[]? _chime, _purple;

    public static void PlayChime() => Play(_chime ??= Make([880, 1318.5], 0.18, 7));
    public static void PlayPurple() => Play(_purple ??= Make([1568], 0.12, 14));

    private static void Play(byte[] wav)
    {
        try { new SoundPlayer(new MemoryStream(wav)).Play(); }
        catch (Exception) { /* 소리 장치가 없으면 조용히 넘어간다 */ }
    }

    /// <param name="notes">차례로 울릴 음 높이(Hz)</param>
    /// <param name="noteSec">음 하나의 간격(초)</param>
    /// <param name="decay">소리가 줄어드는 빠르기 (클수록 짧게 끊김)</param>
    private static byte[] Make(double[] notes, double noteSec, double decay)
    {
        const int rate = 44100;
        int per = (int)(rate * noteSec), tail = rate / 5, total = per * notes.Length + tail;
        var samples = new short[total];
        for (int n = 0; n < notes.Length; n++)
            for (int i = 0; i < per + tail && n * per + i < total; i++)
            {
                double t = (double)i / rate, env = Math.Exp(-t * decay) * Math.Min(1, t * 200);
                samples[n * per + i] += (short)(Math.Sin(2 * Math.PI * notes[n] * t) * env * 9000);
            }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + total * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(total * 2);
        foreach (var v in samples) w.Write(v);
        return ms.ToArray();
    }
}
