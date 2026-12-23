using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AccLapTimer.Core;

namespace AccLapTimer.App;

/// <summary>
/// 타이밍 위젯: 게임 위에 띄워 두는 작은 창. 중계 화면의 퀄리파잉 타이밍 그래픽 배치를 따랐다.
///   위: 순위 칸 · 이름 · 타이어(S 드라이 슬릭 / W 웻), 아래 줄에 차 브랜드 색
///   가운데: 지금 랩 시간(0.1초 단위, 랩을 마치면 1/1000초까지 색으로) · 실시간 델타(앞서면 초록, 뒤지면 빨강) · 오른쪽에 목표 기록(세션 최고)
///   아래: S1 S2 S3 글자와 막대 색 = 보라(세션 최고) · 초록(직전 랩보다 빠름) · 노랑(느림)
/// 로고와 전용 글꼴은 쓰지 않는다 (Windows 기본 Bahnschrift).
/// 전체 화면에서도 보이도록 1초마다 맨 위로 다시 올린다 (KeepOnTop).
/// </summary>
public sealed class TimingWidget : Window
{
    private static readonly FontFamily Font = new("Bahnschrift, Malgun Gothic");
    private static readonly Brush PurpleB = Hex("#B138DD"), GreenB = Hex("#1ED760"), YellowB = Hex("#FFD12E"),
        OffText = Hex("#8E9097"), OffBar = Hex("#3A3C43"), HeadBg = Hex("#1B1C21"), BodyBg = Hex("#25262C"),
        PosBg = Hex("#3B3D44"), LeaderBg = Hex("#E10600"), White = Hex("#F4F4F6"), Sub = Hex("#D4D5D9"),
        SoftRed = Hex("#F0A6A6"), SlickRed = Hex("#E8002D"), WetBlue = Hex("#2F7DFF"),
        AheadBg = Hex("#14A44D"), BehindBg = Hex("#D63A3A");
    private const double WidgetWidth = 470;

    private readonly Border _posBox = new() { Width = 40 };
    private readonly TextBlock _pos = Txt("", 21, FontWeights.Bold, White);
    private readonly TextBlock _name = Txt("", 22, FontWeights.Bold, White);
    private readonly TextBlock _tyre = Txt("", 21, FontWeights.Bold, SlickRed);
    private readonly Border _teamLine = new() { Height = 3 };
    private readonly TextBlock _time = Txt("—", 42, FontWeights.Bold, White);
    private readonly TextBlock _target = Txt("", 22, FontWeights.Bold, White);
    private readonly TextBlock _targetLabel = Txt("", 17, FontWeights.SemiBold, Sub);
    private readonly TextBlock _delta = Txt("", 21, FontWeights.Bold, White);
    private readonly Border _deltaBox = new() { Padding = new Thickness(8, 1, 8, 2), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock[] _sLabel = new TextBlock[3];
    private readonly Border[] _sBar = new Border[3];

    public TimingWidget(AppSettings settings)
    {
        Title = "타이밍 위젯";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        // 머리: [순위][이름 ............ 타이어]
        _posBox.Child = _pos;
        _pos.HorizontalAlignment = HorizontalAlignment.Center;
        _pos.VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel { Height = 40, Background = HeadBg };
        DockPanel.SetDock(_posBox, Dock.Left);
        DockPanel.SetDock(_tyre, Dock.Right);
        _tyre.Margin = new Thickness(0, 0, 16, 0);
        _tyre.VerticalAlignment = _name.VerticalAlignment = VerticalAlignment.Center;
        _name.Margin = new Thickness(16, 0, 8, 0);
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(_posBox);
        head.Children.Add(_tyre);
        head.Children.Add(_name);

        // 몸통: 큰 시간 ........ 목표 기록 / 이름표
        var body = new DockPanel { Height = 66, Background = BodyBg };
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        _target.HorizontalAlignment = _targetLabel.HorizontalAlignment = HorizontalAlignment.Right;
        _targetLabel.Margin = new Thickness(0, -3, 0, 0);
        right.Children.Add(_target);
        right.Children.Add(_targetLabel);
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(right);
        // 실시간 델타: 목표 기록보다 앞서면 초록, 뒤지면 빨강
        _deltaBox.Child = _delta;
        _deltaBox.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(_deltaBox, Dock.Right);
        body.Children.Add(_deltaBox);
        _time.VerticalAlignment = VerticalAlignment.Center;
        _time.Margin = new Thickness(28, 0, 8, 0);
        body.Children.Add(_time);

        // 섹터 줄: S1 S2 S3 + 아래 막대
        var sectors = new Grid { Background = BodyBg };
        for (int i = 0; i < 3; i++)
        {
            sectors.ColumnDefinitions.Add(new ColumnDefinition());
            _sLabel[i] = Txt($"S{i + 1}", 15, FontWeights.Bold, OffText);
            _sLabel[i].HorizontalAlignment = HorizontalAlignment.Center;
            _sLabel[i].Margin = new Thickness(0, 0, 0, 4);
            _sBar[i] = new Border { Height = 4, Background = OffBar, Margin = new Thickness(i == 0 ? 0 : 1, 0, i == 2 ? 0 : 1, 0) };
            var col = new StackPanel();
            col.Children.Add(_sLabel[i]);
            col.Children.Add(_sBar[i]);
            Grid.SetColumn(col, i);
            sectors.Children.Add(col);
        }

        var stack = new StackPanel { Width = WidgetWidth };
        stack.Children.Add(head);
        stack.Children.Add(_teamLine);
        stack.Children.Add(body);
        stack.Children.Add(sectors);
        Content = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(3), ClipToBounds = true,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 },
        };

        // 위치 복원 (화면 밖이면 기본 위치)
        Left = settings.WidgetLeft ?? SystemParameters.WorkArea.Right - WidgetWidth - 40;
        Top = settings.WidgetTop ?? SystemParameters.WorkArea.Top + 80;
        if (Left < SystemParameters.VirtualScreenLeft || Left > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60 ||
            Top < SystemParameters.VirtualScreenTop || Top > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60)
        { Left = SystemParameters.WorkArea.Right - WidgetWidth - 40; Top = SystemParameters.WorkArea.Top + 80; }

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        SourceInitialized += (_, _) => KeepOnTop.Setup(this);
        LocationChanged += (_, _) => { settings.WidgetLeft = Left; settings.WidgetTop = Top; };
        var menu = new ContextMenu();
        var close = new MenuItem { Header = "위젯 닫기" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        ContextMenu = menu;
        ToolTip = "끌어서 옮기기 · 오른쪽 클릭으로 닫기";

        Show(new TimingView(false, 0, 0, false, true, null, new int?[3], new Pace[3], 0, new Pace[TimingBoard.Minis], Pace.None, "ACC 대기 중"));
    }

    private static TextBlock Txt(string s, double size, FontWeight w, Brush b) =>
        new() { Text = s, FontFamily = Font, FontSize = size, FontWeight = w, Foreground = b };

    private static SolidColorBrush Hex(string s)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
        b.Freeze();
        return b;
    }

    private static Brush PaceBrush(Pace p) => p switch { Pace.Purple => PurpleB, Pace.Green => GreenB, Pace.Yellow => YellowB, _ => OffText };

    /// <summary>차 브랜드 색 (머리 아래 줄). 모르는 차는 앱 파란색.</summary>
    internal static Brush TeamColor(string car)
    {
        string c = car.ToLowerInvariant();
        string hex = c switch
        {
            _ when c.StartsWith("ferrari") => "#DC0000",
            _ when c.StartsWith("mclaren") => "#FF8000",
            _ when c.StartsWith("porsche") => "#D5001C",
            _ when c.StartsWith("bmw") => "#1C69D4",
            _ when c.StartsWith("mercedes") => "#00A19C",
            _ when c.StartsWith("lamborghini") => "#DDB321",
            _ when c.StartsWith("audi") => "#BB0A30",
            _ when c.StartsWith("amr") || c.StartsWith("aston") => "#00665E",
            _ when c.StartsWith("ford") => "#1B4F9C",
            _ when c.StartsWith("honda") => "#E40521",
            _ when c.StartsWith("lexus") => "#9AA0A6",
            _ when c.StartsWith("bentley") => "#2E5E4E",
            _ when c.StartsWith("nissan") => "#C3002F",
            _ when c.StartsWith("alpine") => "#0090FF",
            _ when c.StartsWith("chevrolet") => "#D1A33B",
            _ when c.StartsWith("maserati") => "#0C2340",
            _ when c.StartsWith("ktm") => "#FF6600",
            _ => "#4C9AFF",
        };
        return Hex(hex);
    }

    /// <summary>달리는 중: 1:30.6 처럼 0.1초까지.</summary>
    private static string Tenths(int ms)
    {
        ms = Math.Max(0, ms);
        int m = ms / 60000, s = ms % 60000 / 1000, t = ms % 1000 / 100;
        return m > 0 ? $"{m}:{s:00}.{t}" : $"{s}.{t}";
    }

    public void Show(TimingView v)
    {
        // 머리
        _pos.Text = v.RacePosition > 0 ? v.RacePosition.ToString() : "";
        _posBox.Background = v.RacePosition == 1 ? LeaderBg : PosBg;
        _name.Text = (v.Driver.Length > 0 ? v.Driver : "DRIVER").ToUpperInvariant();
        bool wet = v.Tyre.Contains("wet", StringComparison.OrdinalIgnoreCase);
        _tyre.Text = v.Tyre.Length == 0 ? "" : wet ? "W" : "S";
        _tyre.Foreground = wet ? WetBlue : SlickRed;
        _teamLine.Background = TeamColor(v.Car);

        // 목표 기록
        _target.Text = v.TargetMs is int t ? Format.Lap(t) : "";
        _targetLabel.Text = v.TargetLabel;
        if (v.Driving && v.DeltaMs is float d)
        {
            _delta.Text = Format.Delta(d);
            _deltaBox.Background = d <= 0 ? AheadBg : BehindBg;
            _deltaBox.Visibility = Visibility.Visible;
        }
        else _deltaBox.Visibility = Visibility.Collapsed;

        if (!v.Driving)
        {
            _time.Text = "—";
            _time.Foreground = OffText;
            for (int i = 0; i < 3; i++) { _sLabel[i].Foreground = OffText; _sBar[i].Background = OffBar; }
            return;
        }

        if (v.Running)
        {
            _time.Text = Tenths(v.TimeMs);
            _time.Foreground = v.LapValid ? White : SoftRed;
        }
        else
        {
            _time.Text = Format.Lap(v.TimeMs);
            _time.Foreground = !v.LapValid ? SoftRed : v.LapPace == Pace.None ? White : PaceBrush(v.LapPace);
        }

        for (int i = 0; i < 3; i++)
        {
            bool done = v.Sectors[i] != null && v.SectorPace[i] != Pace.None;
            _sLabel[i].Foreground = done ? PaceBrush(v.SectorPace[i]) : v.Sectors[i] != null ? White : OffText;
            _sBar[i].Background = done ? PaceBrush(v.SectorPace[i]) : v.Sectors[i] != null ? Sub : OffBar;
        }
    }
}

/// <summary>
/// 전체 화면 게임 위에도 위젯이 보이게:
/// · 눌러도 게임에서 초점을 뺏지 않는 창(WS_EX_NOACTIVATE)과 작업 전환(Alt+Tab)에 안 나오는 창(WS_EX_TOOLWINDOW)으로 만든다.
///   초점을 뺏으면 전체 화면 게임이 최소화되거나 위젯을 가린다.
/// · 1초마다 "맨 위" 순서를 다시 잡는다. 전체 화면 게임은 켜지거나 다시 초점을 받을 때 자기 창을 맨 위로 올리기 때문이다.
/// Windows 10/11의 "전체 화면 최적화"가 켜진 전체 화면(기본값)에서는 이렇게 위에 보인다.
/// 그 기능을 끈 진짜 독점 전체 화면은 게임이 화면을 혼자 쓰므로 어떤 창도 위에 그릴 수 없다.
/// </summary>
internal static class KeepOnTop
{
    [System.Runtime.InteropServices.DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int GwlExStyle = -20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000, WsExTopmost = 0x8;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10, SwpShowWindow = 0x40;

    public static void Setup(Window w)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        SetWindowLong(h, GwlExStyle, GetWindowLong(h, GwlExStyle) | WsExToolWindow | WsExNoActivate | WsExTopmost);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (w.IsVisible) SetWindowPos(h, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        };
        timer.Start();
        w.Closed += (_, _) => timer.Stop();
    }
}
