using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AccLapTimer.Core;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App;

/// <summary>
/// 타이밍 위젯: 게임 위에 띄워 두는 작은 창 (중계 화면의 퀄리파잉 타이밍처럼).
/// 랩 번호·현재 시간·개인 최고 대비, 섹터 세 칸(색으로 빠르기), 섹터마다 미니 섹터 6칸.
/// 게임이 "전체 화면" 모드면 다른 창이 위에 보이지 않으므로 "창 모드(테두리 없음)"에서 써야 한다.
/// 끌어서 옮길 수 있고, 위치는 설정에 저장한다. 오른쪽 클릭으로 닫는다.
/// </summary>
public sealed class TimingWidget : Window
{
    private static readonly Brush PurpleB = Hex("#A970FF"), GreenB = Hex("#2FBF71"), YellowB = Hex("#E8C21C"),
        NoneB = Hex("#2A2F36"), DarkInk = Hex("#0B0D0F");

    private readonly TextBlock _lap = T("", 13, "Muted", bold: true);
    private readonly TextBlock _time = T("—", 30, mono: true, bold: true);
    private readonly TextBlock _delta = T("", 15, "Muted", mono: true, bold: true);
    private readonly TextBlock _note = T("", 12, "Dim");
    private readonly Border[] _secBox = new Border[3];
    private readonly TextBlock[] _secText = new TextBlock[3], _secLabel = new TextBlock[3];
    private readonly Border[] _mini = new Border[TimingBoard.Minis];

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
        FontFamily = (FontFamily)Application.Current.FindResource("Sans");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var head = new DockPanel();
        var right = Stack(Orientation.Horizontal, _delta);
        DockPanel.SetDock(right, Dock.Right);
        right.VerticalAlignment = VerticalAlignment.Bottom;
        right.Margin = M(0, 0, 0, 4);
        head.Children.Add(right);
        head.Children.Add(Stack(Stack(Orientation.Horizontal, _lap, _note.With(M(8, 0, 0, 0))), _time));

        var sectors = new UniformGrid { Rows = 1, Columns = 3, Margin = M(0, 8, 0, 0) };
        for (int i = 0; i < 3; i++)
        {
            _secLabel[i] = T($"S{i + 1}", 11, bold: true);
            _secText[i] = T("", 15, mono: true, bold: true);
            _secText[i].HorizontalAlignment = HorizontalAlignment.Right;
            var g = new DockPanel();
            DockPanel.SetDock(_secLabel[i], Dock.Left);
            _secLabel[i].VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(_secLabel[i]);
            g.Children.Add(_secText[i]);
            _secBox[i] = new Border { CornerRadius = new CornerRadius(4), Padding = M(8, 4, 8, 4), Child = g, Height = 30 };

            var minis = new UniformGrid { Rows = 1, Columns = TimingBoard.MiniPerSector, Margin = M(0, 4, 0, 0) };
            for (int j = 0; j < TimingBoard.MiniPerSector; j++)
            {
                var m = new Border { Height = 6, CornerRadius = new CornerRadius(1.5), Margin = M(j == 0 ? 0 : 1.5, 0, j == TimingBoard.MiniPerSector - 1 ? 0 : 1.5, 0) };
                _mini[i * TimingBoard.MiniPerSector + j] = m;
                minis.Children.Add(m);
            }
            sectors.Children.Add(Stack(_secBox[i], minis).With(M(i == 0 ? 0 : 3, 0, i == 2 ? 0 : 3, 0)));
        }

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x0F, 0x11, 0x13)),
            BorderBrush = Br("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = M(14, 10, 14, 12), Width = 380,
            Child = Stack(head, sectors),
        };

        // 위치 복원 (화면 밖이면 기본 위치)
        Left = settings.WidgetLeft ?? SystemParameters.WorkArea.Right - 420;
        Top = settings.WidgetTop ?? SystemParameters.WorkArea.Top + 80;
        if (Left < SystemParameters.VirtualScreenLeft || Left > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60 ||
            Top < SystemParameters.VirtualScreenTop || Top > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60)
        { Left = SystemParameters.WorkArea.Right - 420; Top = SystemParameters.WorkArea.Top + 80; }

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        LocationChanged += (_, _) => { settings.WidgetLeft = Left; settings.WidgetTop = Top; };
        var menu = new ContextMenu();
        var close = new MenuItem { Header = "위젯 닫기" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        ContextMenu = menu;
        ToolTip = "끌어서 옮기기 · 오른쪽 클릭으로 닫기";

        Show(new TimingView(false, 0, 0, false, true, null, new int?[3], new Pace[3], 0, new Pace[TimingBoard.Minis], Pace.None, "ACC 대기 중"));
    }

    private static SolidColorBrush Hex(string s)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
        b.Freeze();
        return b;
    }

    private static Brush Fill(Pace p) => p switch { Pace.Purple => PurpleB, Pace.Green => GreenB, Pace.Yellow => YellowB, _ => NoneB };

    public void Show(TimingView v)
    {
        if (!v.Driving)
        {
            _lap.Text = ""; _note.Text = v.Note; _time.Text = "—"; _time.Foreground = Br("Dim"); _delta.Text = "";
            for (int i = 0; i < 3; i++) SetSector(i, "", Pace.None, false);
            foreach (var m in _mini) m.Background = NoneB;
            return;
        }

        _lap.Text = $"랩 {v.LapNumber}";
        _note.Text = v.Running ? (v.LapValid ? "" : "무효") : v.Note;
        _note.Foreground = Br(v.LapValid ? "Dim" : "Invalid");
        _time.Text = Format.Lap(v.TimeMs);
        _time.Foreground = v.Running ? Br(v.LapValid ? "Ink" : "Invalid") : v.LapPace == Pace.None ? Br("Ink") : Fill(v.LapPace);
        if (v.DeltaMs is float d)
        {
            _delta.Text = Format.Delta(d);
            _delta.Foreground = Br(d <= 0 ? "Green" : "Invalid");
        }
        else _delta.Text = "";

        for (int i = 0; i < 3; i++)
        {
            bool running = v.Running && i == v.CurrentSector && v.Sectors[i] == null;
            string text = v.Sectors[i] is int ms ? Format.Lap(ms) : running ? "" : "";
            SetSector(i, text, v.SectorPace[i], running);
        }
        for (int k = 0; k < _mini.Length; k++) _mini[k].Background = Fill(v.Minis[k]);
    }

    private void SetSector(int i, string text, Pace pace, bool running)
    {
        _secText[i].Text = text;
        bool colored = pace != Pace.None && text != "";
        _secBox[i].Background = colored ? Fill(pace) : NoneB;
        _secBox[i].BorderBrush = running ? Br("Blue") : Brushes.Transparent;
        _secBox[i].BorderThickness = new Thickness(running ? 1 : 0);
        var ink = colored ? DarkInk : Br(text == "" ? "Dim" : "Ink");
        _secText[i].Foreground = ink;
        _secLabel[i].Foreground = colored ? DarkInk : Br("Muted");
    }
}
