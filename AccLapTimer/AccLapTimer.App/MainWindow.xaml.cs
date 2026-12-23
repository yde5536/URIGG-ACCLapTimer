using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using AccLapTimer.Core;
using Microsoft.Web.WebView2.Core;

namespace AccLapTimer.App;

/// <summary>
/// 메인 창: 제목 줄과 앱 화면(웹).
/// 탭 화면(주행·기록·세션·비교·설정)은 태블릿·휴대폰 브라우저와 같은 웹 화면이고, 이 창은 WebView2로 그것을 띄운다.
/// 기록, 타이밍 위젯, 알림음, 자동 업데이트는 그대로 이 프로그램(창)이 한다.
/// 실시간 값은 기록 스레드가 만든 상태(Recorder.State)를 1초에 10번 읽어 위젯 등에 넘긴다.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppServices _svc = App.Services;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private TimingWidget? _widget;
    private OverlayWindow? _rel, _std;
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();

        var s = _svc.Settings;
        if (s.WindowWidth is double w && w >= MinWidth) Width = Math.Min(w, SystemParameters.WorkArea.Width);
        if (s.WindowHeight is double h && h >= MinHeight) Height = Math.Min(h, SystemParameters.WorkArea.Height);
        Topmost = s.AlwaysOnTop;

        _svc.Web.Api = new WebApi(_svc, this).Handle;
        _svc.Updater.Changed += () => _svc.Web.NotifyChanged();

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        StateChanged += (_, _) => OnWindowStateChanged();
        Closing += (_, _) => { _closing = true; SaveSize(); _widget?.Close(); _rel?.Close(); _std?.Close(); };

        Tick();
        if (s.ShowWidget) SetWidget(true);
        _svc.StartAutoUpdate();
        _ = InitView();
    }

    /// <summary>앱 화면 주소: 이 PC 안 주소 + 접속 키 + PC 창 표시(pc=1: 설정 바꾸기 등 PC 전용 기능을 켠다).</summary>
    private string Origin => $"http://127.0.0.1:{_svc.Web.LocalPort}/";

    private async Task InitView()
    {
        try
        {
            // 브라우저 데이터(캐시 등)는 설치 폴더가 아닌 사용자 폴더에 둔다
            string data = Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA") is { } test
                ? Path.Combine(test, "WebView2")      // 시험용 실행은 시험 폴더에
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AccLapTimer", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, data);
            await View.EnsureCoreWebView2Async(env);
            var core = View.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            // 새 창으로 여는 링크와 앱 화면 밖 주소는 기본 브라우저로
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(Origin + "app/")) { e.Cancel = true; OpenExternal(e.Uri); }
            };
            View.Source = new Uri($"{Origin}app/?k={_svc.Web.Key}&pc=1");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or FileNotFoundException or DllNotFoundException)
        {
            View.Visibility = Visibility.Collapsed;
            NoRuntime.Visibility = Visibility.Visible;
            NoRuntimeDetail.Text = ex.Message;
        }
    }

    private static void OpenExternal(string url)
    {
        if (!url.StartsWith("https://") && !url.StartsWith("http://")) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
    }

    private void GetRuntime_Click(object sender, RoutedEventArgs e) =>
        OpenExternal("https://developer.microsoft.com/microsoft-edge/webview2/");

    private void Tick()
    {
        var st = _svc.Recorder.State;
        if (_svc.Purple.OnTick(st) && _svc.Settings.PurpleSound) Sound.PlayPurple();
        var timing = _svc.Timing.Update(st, DateTime.Now);      // 위젯이 닫혀 있어도 미니 섹터는 계속 잰다
        _widget?.Show(timing);
        _svc.DashTick(st, timing);
        var s = _svc.Settings;
        var race = _svc.OverlayTick();
        var look = new OverlayLook(s.OverlaySize / 100.0, 1 - s.OverlayClear / 100.0, s.OverlayLap, s.OverlayTrend);
        Overlay(ref _rel, true, s.OverlayRel, race, look);
        Overlay(ref _std, false, s.OverlayStd, race, look);
    }

    /// <summary>간격표·순위표 창. 보일 것이 처음 생길 때 만들고, 표가 비면 숨긴다. 오른쪽 클릭으로 닫으면 설정도 끈다.</summary>
    private void Overlay(ref OverlayWindow? w, bool relative, bool on, OverlayView v, OverlayLook look)
    {
        if (!on) { var old = w; w = null; old?.Close(); return; }
        if (w == null)
        {
            if ((relative ? v.Rel : v.Std).Length == 0) return;
            var made = w = new OverlayWindow(_svc.Settings, relative);
            made.Closed += (_, _) =>
            {
                if (_closing || made != (relative ? _rel : _std)) return;      // 설정에서 끈 것
                if (relative) { _rel = null; _svc.Settings.OverlayRel = false; } else { _std = null; _svc.Settings.OverlayStd = false; }
                TrySave();
                _svc.Web.NotifyChanged();
            };
        }
        w.Show(v, look);
    }

    /// <summary>표를 기본 자리로 되돌린다.</summary>
    public void ResetOverlay()
    {
        _svc.Settings.OverlayPos = [];
        TrySave();
        var (a, b) = (_rel, _std);
        _rel = _std = null;
        a?.Close(); b?.Close();
    }

    /// <summary>타이밍 위젯 열기·닫기. 다음에 켤 때도 같은 상태로 열리도록 설정에 남긴다.</summary>
    public void SetWidget(bool open)
    {
        if (open && _widget == null)
        {
            _widget = new TimingWidget(_svc.Settings);
            _widget.Closed += (_, _) =>
            {
                _widget = null;
                if (IsLoaded && !_closing) { _svc.Settings.ShowWidget = false; TrySave(); }
            };
            _widget.Show();
        }
        else if (!open) _widget?.Close();
        _svc.Settings.ShowWidget = open;
        TrySave();
    }

    private void TrySave() { try { _svc.Settings.Save(); } catch (Exception) { } }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnWindowStateChanged()
    {
        bool max = WindowState == WindowState.Maximized;
        // 테두리 없는 창을 최대화하면 화면 밖으로 조금 넘치므로 그만큼 안쪽으로 당긴다
        Root.Margin = max ? new Thickness(7) : new Thickness(0);
        MaxIcon.Text = max ? "" : "";
    }

    private void SaveSize()
    {
        var s = _svc.Settings;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowWidth = b.Width;
        s.WindowHeight = b.Height;
        try { s.Save(); } catch (Exception) { /* 설정 저장 실패는 무시 */ }
    }
}
