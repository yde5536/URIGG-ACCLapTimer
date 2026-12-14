using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AccLapTimer.App.Views;
using AccLapTimer.Core;

namespace AccLapTimer.App;

/// <summary>
/// 메인 창: 제목 줄, 탭 전환, 연결 상태 표시.
/// 실시간 값은 기록 스레드가 만든 상태(Recorder.State)를 1초에 10번 읽어 그린다.
/// 기록 스레드가 화면을 직접 건드리지 않게 해서, 화면이 바빠도 기록이 밀리지 않는다.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppServices _svc = App.Services;
    private readonly DriveView _drive;
    private readonly RecordsView _records;
    private readonly SessionsView _sessions;
    private readonly CompareView _compare;
    private readonly SettingsView _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly HashSet<IView> _stale = [];   // 데이터가 바뀌어 다음에 보일 때 다시 읽어야 하는 화면
    private GameState? _shownState;
    private TimingWidget? _widget;

    public MainWindow()
    {
        InitializeComponent();
        Ui.Capsule(StatusPill);
        _drive = new DriveView(_svc);
        _records = new RecordsView(_svc);
        _sessions = new SessionsView(_svc, OpenCompareForSession);
        _compare = new CompareView(_svc);
        _settings = new SettingsView(_svc, SetWidget);

        var s = _svc.Settings;
        if (s.WindowWidth is double w && w >= MinWidth) Width = Math.Min(w, SystemParameters.WorkArea.Width);
        if (s.WindowHeight is double h && h >= MinHeight) Height = Math.Min(h, SystemParameters.WorkArea.Height);
        Topmost = s.AlwaysOnTop;

        _svc.LapSaved += _ => MarkStale(_records, _sessions, _compare);
        _svc.DataChanged += () => MarkStale(_drive, _records, _sessions, _compare);

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        StateChanged += (_, _) => OnWindowStateChanged();
        Closing += (_, _) => { _closing = true; SaveSize(); _widget?.Close(); };

        Show(_drive);
        Tick();
        if (s.ShowWidget) SetWidget(true);
        _svc.StartAutoUpdate();
    }

    private void Tick()
    {
        var st = _svc.Recorder.State;
        if (_svc.Purple.OnTick(st) && _svc.Settings.PurpleSound) Sound.PlayPurple();
        var timing = _svc.Timing.Update(st, DateTime.Now);      // 위젯이 닫혀 있어도 미니 섹터는 계속 잰다
        _widget?.Show(timing);
        _svc.DashTick(st, timing);
        if (Host.Content == _drive) _drive.Tick(st);
        if (Host.Content == _settings) _settings.Tick(st);
        if (_shownState != st.State) { _shownState = st.State; SetStatus(st.State); }
    }

    private void SetStatus(GameState state)
    {
        (string text, string dot, string? bg, string? border) = state switch
        {
            GameState.Live => ("ACC 연결됨 · 주행 중", "#3FB97A", "#142019", "#2E3A33"),
            GameState.Pause => ("ACC 연결됨 · 일시정지", "#E0B84C", "#1F1C13", "#3A3527"),
            GameState.Menu => ("ACC 연결됨 · 메뉴에서 대기 중", "#4C9AFF", "#141B24", "#2A3442"),
            GameState.Replay => ("ACC 연결됨 · 리플레이", "#4C9AFF", "#141B24", "#2A3442"),
            _ => ("ACC 대기 중", "#8A9099", "#1B1F24", "#333941"),
        };
        StatusText.Text = text;
        StatusDot.Fill = Hex(dot);
        StatusPill.Background = Hex(bg!);
        StatusPill.BorderBrush = Hex(border!);
    }

    private static SolidColorBrush Hex(string s) => new((Color)ColorConverter.ConvertFromString(s));

    private void MarkStale(params IView[] views)
    {
        foreach (var v in views) _stale.Add(v);
        // 지금 보고 있는 화면은 바로 다시 그린다
        if (Host.Content is IView cur && _stale.Remove(cur)) cur.Refresh();
    }

    private readonly HashSet<IView> _loaded = [];

    private void Show(IView view)
    {
        if (!_loaded.Contains(view) || _stale.Contains(view))
        {
            _loaded.Add(view);
            _stale.Remove(view);
            view.Refresh();
        }
        Host.Content = view;
        Scroller.ScrollToTop();
        GearButton.Foreground = view == _settings ? Ui.Br("Blue") : Ui.Br("Muted");
        Tick();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_drive == null) return;   // InitializeComponent 도중 (IsChecked="True" 초기값)
        if (sender == TabDrive) Show(_drive);
        else if (sender == TabRecords) Show(_records);
        else if (sender == TabSessions) Show(_sessions);
        else if (sender == TabCompare) Show(_compare);
        else if (sender == TabSettings) Show(_settings);
    }

    private void Widget_Click(object sender, RoutedEventArgs e) => SetWidget(_widget == null);

    /// <summary>타이밍 위젯 열기·닫기. 다음에 켤 때도 같은 상태로 열리도록 설정에 남긴다.</summary>
    private void SetWidget(bool open)
    {
        if (open && _widget == null)
        {
            _widget = new TimingWidget(_svc.Settings);
            _widget.Closed += (_, _) =>
            {
                _widget = null;
                if (IsLoaded && !_closing) { _svc.Settings.ShowWidget = false; TrySave(); }
                WidgetButton.Foreground = Ui.Br("Muted");
                _settings.Refresh();
            };
            _widget.Show();
        }
        else if (!open) _widget?.Close();
        _svc.Settings.ShowWidget = open;
        TrySave();
        WidgetButton.Foreground = open ? Ui.Br("Blue") : Ui.Br("Muted");
    }

    private bool _closing;
    private void TrySave() { try { _svc.Settings.Save(); } catch (Exception) { } }

    private void Gear_Click(object sender, RoutedEventArgs e) => TabSettings.IsChecked = true;

    private void OpenCompareForSession(long sessionId)
    {
        TabCompare.IsChecked = true;
        _compare.PreselectSession(sessionId);
    }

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
