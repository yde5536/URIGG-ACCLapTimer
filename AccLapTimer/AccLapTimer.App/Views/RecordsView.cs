using System.Windows;
using System.Windows.Controls;
using AccLapTimer.App.Controls;
using AccLapTimer.Core;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App.Views;

/// <summary>기록 탭: 서킷·차량 조합별 통계, 랩타임 추이, 전체 랩 목록.</summary>
public sealed class RecordsView : UserControl, IView
{
    private const int MaxRows = 300;   // 표가 너무 길어지면 화면이 느려지므로 최근 것만

    private readonly AppServices _svc;
    private readonly ComboBox _combo = Combo(320);
    private readonly CheckBox _includeAll = new() { Content = "무효·피트 랩 포함", VerticalAlignment = VerticalAlignment.Center, Margin = M(20, 0, 0, 0) };
    private readonly TextBlock _best, _mean, _sd, _ideal, _count;
    private readonly TrendChart _chart = new();
    private readonly Table _table = new(
        new Col("날짜·시각", 1.5), new Col("세션", 0.8), new Col("랩", 0.5), new Col("랩타임", 1.1, true),
        new Col("S1", 1, true), new Col("S2", 1, true), new Col("S3", 1, true), new Col("상태", 1.4));
    private readonly TextBlock _tableNote = Empty("");
    private readonly TextBlock _empty = Empty("아직 기록이 없습니다. ACC에서 랩을 완주하면 여기에 쌓입니다.");
    private readonly StackPanel _body;
    private bool _loading;

    public RecordsView(AppServices svc)
    {
        _svc = svc;
        Border b1, b2, b3, b4, b5;
        (b1, _best) = Tile("최고", "PurpleInk");
        (b2, _mean) = Tile("평균");
        (b3, _sd) = Tile("표준편차");
        (b4, _ideal) = Tile("이론 최고 (미니 섹터 최고 합)");
        (b5, _count) = Tile("유효 랩 / 전체");

        _combo.SelectionChanged += (_, _) => { if (!_loading) Show(); };
        _includeAll.Checked += (_, _) => Show();
        _includeAll.Unchecked += (_, _) => Show();

        var filters = Stack(Orientation.Horizontal, Label("서킷 · 차량").With(M(0, 0, 12, 0)), _combo, _includeAll);
        ((TextBlock)filters.Children[0]).VerticalAlignment = VerticalAlignment.Center;

        _body = Stack(
            Row(16, b1, b2, b3, b4, b5).With(M(0, 16, 0, 0)),
            Panel(Stack(H2("랩타임 추이"), _chart.With(M(0, 12, 0, 0)))).With(M(0, 16, 0, 0)),
            Panel(Stack(H2("전체 랩"), _table.With(M(0, 12, 0, 0)), _tableNote)).With(M(0, 16, 0, 0)));
        Content = Stack(filters, _empty, _body);
    }

    public void Refresh()
    {
        var prev = _combo.SelectedItem as ComboItem;
        _loading = true;
        _combo.Items.Clear();
        foreach (var (t, c) in _svc.Store.Combos())
            _combo.Items.Add(new ComboItem(t, c));
        _combo.SelectedItem = _combo.Items.Cast<ComboItem>().FirstOrDefault(i => i == prev) ?? (_combo.Items.Count > 0 ? _combo.Items[0] : null);
        _loading = false;
        Show();
    }

    /// <summary>다른 화면에서 특정 조합을 골라 들어올 때.</summary>
    public void Select(string track, string car)
    {
        var item = _combo.Items.Cast<ComboItem>().FirstOrDefault(i => i.Track == track && i.Car == car);
        if (item != null) _combo.SelectedItem = item;
    }

    private void Show()
    {
        bool any = _combo.SelectedItem is ComboItem;
        _empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _body.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (_combo.SelectedItem is not ComboItem sel) return;

        bool all = _includeAll.IsChecked == true;
        var laps = _svc.Store.Laps(sel.Track, sel.Car, includeInvalid: true);
        var st = Stats.Summarize(laps, all);
        _best.Text = Format.Lap(st.BestMs);
        _mean.Text = Format.Lap(st.MeanMs);
        _sd.Text = st.StdevMs is double sd ? $"±{sd / 1000:0.000}" : "—";
        _ideal.Text = Format.Lap(_svc.Store.Ideal(laps.Where(l => all || l.IsClean).ToList(), st.IdealMs).Ms);
        _count.Text = $"{st.CleanCount} / {st.Count}";

        var shown = all ? laps : laps.Where(l => l.IsClean).ToList();
        _chart.SetLaps(shown);

        _table.Clear();
        int? best = laps.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min();
        // 표는 최근 랩이 맨 위. 너무 길면 최근 것만.
        foreach (var l in shown.OrderByDescending(l => l.RecordedAt).ThenByDescending(l => l.Id).Take(MaxRows))
        {
            var c = DriveView.LapCells(l, best, st.BestSectors);
            _table.AddRow([new(l.RecordedAt.ToString("yyyy-MM-dd HH:mm"), "Muted"), new(Format.Session(l.SessionType), "Muted"), c[0], c[1], c[2], c[3], c[4], c[6]]);
        }
        _tableNote.Text = shown.Count > MaxRows ? $"최근 {MaxRows}개만 표시합니다 (전체 {shown.Count}개)." : "";
        _tableNote.Visibility = shown.Count > MaxRows ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>서킷·차량 조합 선택 항목.</summary>
public sealed record ComboItem(string Track, string Car)
{
    public override string ToString() => $"{Format.Track(Track)} · {Car}";
}
