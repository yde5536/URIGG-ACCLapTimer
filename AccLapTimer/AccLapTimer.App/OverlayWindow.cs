using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AccLapTimer.Core;

namespace AccLapTimer.App;

/// <summary>표 모양 설정.</summary>
public sealed record OverlayLook(double Scale, double Opacity, bool LapColumn, bool TrendColumn);

/// <summary>
/// 게임 위에 띄우는 표 하나 (간격표 또는 순위표). 타이밍 위젯처럼 끌어서 옮기고, 오른쪽 클릭으로 닫는다.
/// 투명도는 배경에만 준다. 글자는 흐려지지 않고 배경이 옅어질수록 그림자가 진해진다.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly OverlayTable _table;

    public OverlayWindow(AppSettings set, bool relative)
    {
        string key = relative ? "rel" : "std";
        Title = relative ? "간격표" : "순위표";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        Content = _table = new OverlayTable(relative);

        var wa = SystemParameters.WorkArea;
        double[]? p = set.OverlayPos.GetValueOrDefault(key);
        bool ok = p is { Length: 4 }
            && p[0] >= SystemParameters.VirtualScreenLeft - 40 && p[0] <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth + 40
            && p[1] >= SystemParameters.VirtualScreenTop - 10 && p[1] <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight + 40;
        // 기본 자리: 순위표는 왼쪽 위, 간격표는 오른쪽 아래
        double[] at = ok ? p! : relative ? [wa.Right - 40, wa.Bottom - 40, 1, 1] : [wa.Left + 40, wa.Top + 60, 0, 0];
        Left = at[0]; Top = at[1];
        // 표가 커지거나 작아져도 화면 가장자리 쪽 끝은 그대로 있게 한다 (오른쪽 아래에 둔 표가 화면 밖으로 자라지 않게)
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width < 1) return;
            Left = at[2] > 0 ? at[0] - e.NewSize.Width : at[0];
            Top = at[3] > 0 ? at[1] - e.NewSize.Height : at[1];
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DragMove();
            // 화면 가운데보다 오른쪽(아래쪽)에 두면 오른쪽(아래쪽) 끝을 기준으로 잡는다
            bool r = Left + ActualWidth / 2 > wa.Left + wa.Width / 2 && Left < wa.Right, b = Top + ActualHeight / 2 > wa.Top + wa.Height / 2;
            at = [r ? Left + ActualWidth : Left, b ? Top + ActualHeight : Top, r ? 1 : 0, b ? 1 : 0];
            set.OverlayPos[key] = at;
            try { set.Save(); } catch (Exception) { }
        };
        SourceInitialized += (_, _) => KeepOnTop.Setup(this);
        var menu = new ContextMenu();
        var close = new MenuItem { Header = Title + " 닫기" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        ContextMenu = menu;
    }

    public void Show(OverlayView v, OverlayLook look)
    {
        bool any = _table.Set(v, look);
        if (any && !IsVisible) Show();
        else if (!any && IsVisible) Hide();
    }
}

/// <summary>표 그리기. 치수는 100% 크기일 때의 값이고 Scale을 곱한다.</summary>
internal sealed class OverlayTable(bool relative) : FrameworkElement
{
    private const double RowH = 32, HeadH = 30, PosW = 36, BarW = 5, NameW = 148, LapW = 92, GapW = 72, TrendW = 52, EndW = 12;
    public const double BaseWidth = PosW + BarW + NameW + LapW + GapW + TrendW + EndW;

    private static readonly Typeface Face = new(new FontFamily("Bahnschrift, Malgun Gothic"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Color White = C(0xF4F4F6), Dark = C(0x17181C), Sub = C(0xD4D5D9), Good = C(0x1ED760), Bad = C(0xFF6B6B),
        LapUp = C(0xFF8A70), LapDown = C(0x79B0FF);
    private static readonly Brush Leader = B(C(0xE10600)), PitB = B(C(0x2F7DFF)), MeBox = B(Dark);

    private OvRow[] _rows = [];
    private string _note = "";
    private OverlayLook _look = new(1, 0.8, true, true);
    private double _k = 1;

    private static Color C(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static Brush B(Color c, double a = 1) { var b = new SolidColorBrush(c) { Opacity = Math.Clamp(a, 0, 1) }; b.Freeze(); return b; }

    private bool Trend => relative && _look.TrendColumn;
    private double TableW => PosW + BarW + NameW + (_look.LapColumn ? LapW : 0) + GapW + (Trend ? TrendW : 0) + EndW;

    /// <returns>보일 것이 있는지</returns>
    public bool Set(OverlayView v, OverlayLook look)
    {
        var rows = relative ? v.Rel : v.Std;
        string note = relative ? v.RelNote : v.StdNote;
        if (look == _look && note == _note && rows.AsSpan().SequenceEqual(_rows)) return rows.Length > 0;
        bool size = rows.Length != _rows.Length || look != _look;
        (_rows, _note, _look, _k) = (rows, note, look, look.Scale);
        if (size) InvalidateMeasure();
        InvalidateVisual();
        return rows.Length > 0;
    }

    protected override Size MeasureOverride(Size _) =>
        _rows.Length == 0 ? new Size(0, 0) : new Size(Math.Round(TableW * _k), Math.Round((HeadH + _rows.Length * RowH) * _k));

    protected override void OnRender(DrawingContext dc)
    {
        if (_rows.Length == 0) return;
        double a = _look.Opacity, w = ActualWidth;
        double Y(double y) => Math.Round(y * _k);
        // 아주 옅어도 마우스로 잡을 수 있게 거의 안 보이는 바탕을 깐다 (완전히 투명한 곳은 눌러도 게임으로 넘어간다)
        dc.DrawRectangle(B(Colors.Black, 0.01), null, new Rect(0, 0, w, ActualHeight));
        dc.DrawRectangle(B(C(0x1B1C21), a), null, new Rect(0, 0, w, Y(HeadH)));
        Text(dc, relative ? "앞뒤 차" : "순위", 12, 0, HeadH, 15, Sub);
        Text(dc, _note, TableW - 12, 0, HeadH, 15, Sub, right: true);

        for (int i = 0; i < _rows.Length; i++)
        {
            var r = _rows[i];
            double y = HeadH + i * RowH, top = Y(y), h = Y(y + RowH) - top, line = Math.Max(1, Math.Round((r.Jump ? 4 : 1) * _k));
            dc.DrawRectangle(B(r.Jump ? Dark : C(0x1B1C21), a), null, new Rect(0, top, w, line));
            dc.DrawRectangle(r.Me ? B(White, Math.Max(0.75, a)) : B(C(0x25262C), a), null, new Rect(0, top + line, w, h - line));
            if (r.Name.Length == 0) continue;

            double pw = Math.Round(PosW * _k), bw = Math.Max(2, Math.Round(BarW * _k));
            dc.DrawRectangle(r.Me ? MeBox : r.Pos == 1 ? Leader : B(C(0x3B3D44), a), null, new Rect(0, top + line, pw, h - line));
            dc.DrawRectangle(TimingWidget.TeamColor(r.Car), null, new Rect(pw, top + line, bw, h - line));
            if (r.Pos > 0) Text(dc, r.Pos.ToString(CultureInfo.InvariantCulture), PosW / 2, y, RowH, 18, White, center: true);

            var ink = r.Me ? Dark : r.Lap > 0 ? LapUp : r.Lap < 0 ? LapDown : White;
            double x = PosW + BarW;
            Text(dc, r.Name, x + 10, y, RowH, 18, ink, max: NameW - 12, shadow: !r.Me);
            x += NameW;
            if (_look.LapColumn)
            {
                x += LapW;
                if (r.Pit) Pit(dc, x, y);
                else if (r.LapMs is int ms) Text(dc, Format.Lap(ms), x, y, RowH, 18, r.Me ? Dark : Sub, right: true, shadow: !r.Me);
            }
            x += GapW;
            if (r.Pit && !_look.LapColumn && r.Me) Pit(dc, x, y);
            else Text(dc, r.Gap, x, y, RowH, 18, r.Me ? Dark : r.Pit && !_look.LapColumn ? LapDown : White, right: true, shadow: !r.Me);
            if (Trend && r.Trend is float t && MathF.Abs(t) >= 0.05f)
                Text(dc, (t < 0 ? "−" : "+") + MathF.Abs(t).ToString("0.0", CultureInfo.InvariantCulture), x + TrendW, y, RowH, 14, r.TrendGood ? Good : Bad, right: true);
        }
    }

    private void Pit(DrawingContext dc, double right, double y)
    {
        dc.DrawRoundedRectangle(PitB, null, new Rect((right - 36) * _k, (y + 8) * _k, 36 * _k, 18 * _k), 2 * _k, 2 * _k);
        Text(dc, "피트", right - 18, y + 1, RowH, 13, White, center: true, shadow: false);
    }

    private void Text(DrawingContext dc, string s, double x, double y, double h, double size, Color color,
        bool right = false, bool center = false, bool shadow = true, double max = 0)
    {
        if (s.Length == 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText F(Brush b)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size * _k, b, null, TextFormattingMode.Display, dpi) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            if (max > 0) t.MaxTextWidth = max * _k;
            return t;
        }
        var ft = F(B(color));
        double px = x * _k - (right ? ft.Width : center ? ft.Width / 2 : 0), py = y * _k + (h * _k - ft.Height) / 2;
        var at = new Point(Math.Round(px * dpi) / dpi, Math.Round(py * dpi) / dpi);
        double sh = shadow ? 1 - _look.Opacity : 0;
        if (sh > 0.05)
        {
            var dark = F(B(Colors.Black, sh * 0.75));
            double d = Math.Max(1, _k);
            foreach (var (ox, oy) in new[] { (-d, 0.0), (d, 0.0), (0.0, -d), (0.0, d), (d, d) }) dc.DrawText(dark, new Point(at.X + ox, at.Y + oy));
        }
        dc.DrawText(ft, at);
    }
}
