using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AccLapTimer.App;

/// <summary>
/// 화면을 코드로 조립할 때 쓰는 작은 도구 모음.
/// 표·타일·칩이 여러 화면에 반복되므로 모양을 한곳에서 정해 두면 화면마다 어긋나지 않는다.
/// </summary>
public static class Ui
{
    public static Brush Br(string key) => (Brush)Application.Current.FindResource(key);
    public static Style St(string key) => (Style)Application.Current.FindResource(key);
    public static FontFamily Mono => (FontFamily)Application.Current.FindResource("Mono");

    public static TextBlock T(string text, double size = 14, string brush = "Ink", bool mono = false, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, Foreground = Br(brush), TextTrimming = TextTrimming.CharacterEllipsis };
        if (mono) t.FontFamily = Mono;
        if (bold) t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    public static TextBlock Label(string text) => new() { Text = text, Style = St("Label") };
    public static TextBlock H2(string text) => new() { Text = text, Style = St("H2") };

    public static Border Panel(UIElement child, Thickness? padding = null) =>
        new() { Style = St("Panel"), Padding = padding ?? new Thickness(20, 18, 20, 18), Child = child };

    public static Border Card(UIElement child) => new() { Style = St("Card"), Child = child };
    public static Border Inner(UIElement child) => new() { Style = St("Inner"), Child = child };

    public static StackPanel Stack(params UIElement[] items) => Stack(Orientation.Vertical, items);

    public static StackPanel Stack(Orientation o, params UIElement[] items)
    {
        var s = new StackPanel { Orientation = o };
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    public static T With<T>(this T e, Thickness margin) where T : FrameworkElement { e.Margin = margin; return e; }
    public static Thickness M(double l, double t, double r, double b) => new(l, t, r, b);

    /// <summary>라벨 + 큰 숫자 타일 (통계 칸).</summary>
    public static (Border Tile, TextBlock Value) Tile(string label, string brush = "Ink")
    {
        var v = T("—", 22, brush, mono: true, bold: true).With(M(0, 6, 0, 0));
        return (Card(Stack(Label(label), v)), v);
    }

    /// <summary>같은 너비로 나눈 줄 (타일 여러 개를 한 줄에).</summary>
    public static Grid Row(double gap, params UIElement[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(items[i], i * 2);
            g.Children.Add(items[i]);
        }
        return g;
    }

    /// <summary>작은 알약 모양 표시 (유효 랩 등).</summary>
    public static Border Chip(string text, string bg = "ChipBg", string ink = "ChipInk") => Capsule(new Border
    {
        Background = Br(bg), Padding = new Thickness(10, 3, 10, 3),
        VerticalAlignment = VerticalAlignment.Center,
        Child = T(text, 12, ink, bold: true),
    });

    /// <summary>
    /// 양 끝이 반원인 알약 모양. WPF는 모서리 반지름을 아주 크게(999) 주면 타원으로 그려 버리므로
    /// 크기가 정해질 때마다 반지름을 높이의 절반으로 맞춘다.
    /// </summary>
    public static Border Capsule(Border b)
    {
        b.SizeChanged += (_, _) => b.CornerRadius = new CornerRadius(b.ActualHeight / 2);
        return b;
    }

    public static Button Button(string text, string style, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Style = St(style) };
        b.Click += click;
        return b;
    }

    /// <summary>빈 상태 안내 문구.</summary>
    public static TextBlock Empty(string text) =>
        new() { Text = text, Foreground = Br("Dim"), FontSize = 13, Margin = new Thickness(0, 14, 0, 6), TextWrapping = TextWrapping.Wrap };

    public static ComboBox Combo(double width = 280) => new() { MinWidth = width, Height = 36, VerticalContentAlignment = VerticalAlignment.Center };
}

/// <summary>표의 한 칸.</summary>
public sealed record Cell(string Text, string Brush = "Ink", bool Mono = false, bool Strike = false, bool Bold = false);

/// <summary>표의 열 정의. Width는 비율(*), Right는 오른쪽 정렬 (숫자 열).</summary>
public sealed record Col(string Header, double Width, bool Right = false);

/// <summary>
/// 간단한 표. 행 수가 수백 개 정도라 가상화 없이 StackPanel로 충분하다.
/// 바깥 스크롤 하나로 화면 전체가 움직이게 하려고 DataGrid(자체 스크롤)를 쓰지 않았다.
/// </summary>
public sealed class Table : StackPanel
{
    private readonly Col[] _cols;
    private Border? _selected;

    /// <summary>행을 누르면 그 행의 Tag를 알려 준다. 설정하면 행에 마우스를 올렸을 때 강조된다.</summary>
    public event Action<object?>? RowClicked;

    public Table(params Col[] cols)
    {
        _cols = cols;
        Children.Add(MakeRow(cols.Select(c => new Cell(c.Header, "Muted")).ToArray(), header: true));
    }

    public void Clear()
    {
        while (Children.Count > 1) Children.RemoveAt(1);
        _selected = null;
    }

    public int RowCount => Children.Count - 1;

    public Border AddRow(Cell[] cells, object? tag = null, bool selected = false)
    {
        var row = MakeRow(cells, header: false);
        row.Tag = tag;
        if (RowClicked != null)
        {
            row.Cursor = Cursors.Hand;
            row.MouseEnter += (_, _) => { if (row != _selected) row.Background = Br("InnerBg"); };
            row.MouseLeave += (_, _) => { if (row != _selected) row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += (_, _) => { Select(row); RowClicked?.Invoke(row.Tag); };
        }
        Children.Add(row);
        if (selected) Select(row);
        return row;
    }

    private void Select(Border row)
    {
        if (_selected != null) { _selected.Background = Brushes.Transparent; _selected.BorderBrush = Br("Line"); }
        _selected = row;
        row.Background = Br("ChipBg");
    }

    private static Brush Br(string k) => Ui.Br(k);

    private Border MakeRow(Cell[] cells, bool header)
    {
        var g = new Grid();
        for (int i = 0; i < _cols.Length; i++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_cols[i].Width, GridUnitType.Star) });
        for (int i = 0; i < cells.Length && i < _cols.Length; i++)
        {
            var c = cells[i];
            var t = Ui.T(c.Text, header ? 12 : 13.5, c.Brush, mono: c.Mono && !header, bold: c.Bold);
            if (c.Strike) t.TextDecorations = TextDecorations.Strikethrough;
            t.HorizontalAlignment = _cols[i].Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            bool afterNumber = !_cols[i].Right && i > 0 && _cols[i - 1].Right;
            t.Margin = new Thickness(_cols[i].Right ? 8 : afterNumber ? 32 : 0, 0, _cols[i].Right ? 0 : 8, 0);
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return new Border
        {
            Child = g, Background = Brushes.Transparent, CornerRadius = new CornerRadius(header ? 0 : 6),
            BorderBrush = Br("Line"), BorderThickness = new Thickness(0, 0, 0, header ? 1 : 0),
            Padding = new Thickness(12, header ? 6 : 9, 12, header ? 8 : 9),
        };
    }
}

/// <summary>화면 탭 하나. Refresh는 DB에서 다시 읽어 그린다.</summary>
public interface IView
{
    void Refresh();
}
