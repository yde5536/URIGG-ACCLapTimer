using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AccLapTimer.App.Controls;
using AccLapTimer.Core;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App.Views;

/// <summary>
/// 비교 탭: 같은 서킷·차량의 두 랩을 골라 어디서 시간을 얻고 잃었는지 보여 준다.
/// 주행 기록(위치별 시간·좌표)이 저장된 랩만 고를 수 있다.
/// </summary>
public sealed class CompareView : UserControl, IView
{
    private readonly AppServices _svc;
    private readonly ComboBox _combo = Combo(320), _lapA = Combo(340), _lapB = Combo(340);
    private readonly TextBlock _result = T("", 22, bold: true);
    private readonly TextBlock _resultSub = T("", 13, "Muted");
    private readonly ColumnDefinition _shareA = new(), _shareB = new();
    private readonly TextBlock _shareAText = T("", 12, "Muted"), _shareBText = T("", 12, "Muted");
    private readonly Table _sectors = new(new Col("섹터", 0.8), new Col("랩 A", 1, true), new Col("랩 B", 1, true), new Col("차이", 1, true));
    private readonly TrackMap _map = new() { ABrush = Br("Blue"), BBrush = Br("Orange") };
    private readonly TelemetryChart _chart = new() { ABrush = Br("Blue"), BBrush = Br("Orange") };
    private readonly Table _corners = new(new Col("코너", 0.7), new Col("최저 속도 A", 1, true), new Col("최저 속도 B", 1, true),
        new Col("브레이크 시작", 1.3, true), new Col("시간 차이", 1, true));
    private readonly TextBlock _cornersEmpty = Empty("이 랩은 위치 좌표가 없어 코너를 찾을 수 없습니다.");
    private readonly TextBlock _cornersNote = T("", 12, "Dim");
    private readonly Button _cornersMore;
    private List<CornerDiff> _cornerRows = [];
    private bool _cornersAll;
    private const int CornerTop = 10;          // 코너가 이보다 많으면 시간 차이가 큰 것부터 이만큼만 먼저
    private readonly TextBlock _empty = Empty("주행 기록이 저장된 랩이 두 개 이상 있어야 비교할 수 있습니다. (설정 → 주행 기록 저장)");
    private readonly FrameworkElement _body;
    private bool _loading;

    public CompareView(AppServices svc)
    {
        _svc = svc;
        _cornersMore = Button("", "Btn", (_, _) => { _cornersAll = !_cornersAll; FillCorners(); });
        _combo.SelectionChanged += (_, _) => { if (!_loading) LoadLaps(defaults: true); };
        _lapA.SelectionChanged += (_, _) => { if (!_loading) Show(); };
        _lapB.SelectionChanged += (_, _) => { if (!_loading) Show(); };

        var pickers = new Grid();
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        pickers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        var a = Card(Stack(Stack(Orientation.Horizontal, Swatch("Blue"), Label("랩 A")), _lapA.With(M(0, 8, 0, 0))));
        var b = Card(Stack(Stack(Orientation.Horizontal, Swatch("Orange"), Label("랩 B")), _lapB.With(M(0, 8, 0, 0))));
        _lapA.HorizontalAlignment = _lapB.HorizontalAlignment = HorizontalAlignment.Stretch;
        pickers.Children.Add(a);
        Grid.SetColumn(b, 2);
        pickers.Children.Add(b);

        // 우세 구간 비율 막대
        var share = new Grid { Height = 10, Margin = M(0, 14, 0, 6) };
        share.ColumnDefinitions.Add(_shareA);
        share.ColumnDefinitions.Add(_shareB);
        var ra = new Border { Background = Br("Blue"), CornerRadius = new CornerRadius(5, 0, 0, 5), Margin = M(0, 0, 1, 0) };
        var rb = new Border { Background = Br("Orange"), CornerRadius = new CornerRadius(0, 5, 5, 0), Margin = M(1, 0, 0, 0) };
        Grid.SetColumn(rb, 1);
        share.Children.Add(ra); share.Children.Add(rb);
        var shareLabels = new DockPanel();
        DockPanel.SetDock(_shareBText, Dock.Right);
        shareLabels.Children.Add(_shareBText);
        shareLabels.Children.Add(_shareAText);

        var summary = Panel(Stack(_result, _resultSub.With(M(0, 4, 0, 0)), share, shareLabels, _sectors.With(M(0, 16, 0, 0))));
        var legend = Stack(Orientation.Horizontal, Swatch("Blue"), T("랩 A가 빠른 구간", 12, "Muted"), Swatch("Orange").With(M(16, 0, 6, 0)), T("랩 B가 빠른 구간", 12, "Muted"));
        var mapHead = new DockPanel();
        DockPanel.SetDock(legend, Dock.Right);
        legend.VerticalAlignment = VerticalAlignment.Center;
        mapHead.Children.Add(legend);
        mapHead.Children.Add(H2("트랙 도미넌스"));
        var mapPanel = Panel(Stack(mapHead, T("구간마다 더 빨리 지나간 랩의 색으로 칠했습니다. 선 위에 마우스를 올리면 자세히 보입니다.", 12, "Dim").With(M(0, 4, 0, 0)), _map.With(M(0, 12, 0, 0))));

        var cornerPanel = Panel(Stack(H2("코너별 비교"),
            T("코너 앞 제동 구간부터 탈출까지를 한 코너로 쳤습니다. 시간 차이가 −이면 랩 A가 빠릅니다.", 12, "Dim").With(M(0, 4, 0, 0)),
            _corners.With(M(0, 12, 0, 0)), _cornersEmpty,
            Stack(Orientation.Horizontal, _cornersMore, _cornersNote.With(M(12, 0, 0, 0))).With(M(0, 12, 0, 0))));
        _cornersNote.VerticalAlignment = VerticalAlignment.Center;
        var chartPanel = Panel(Stack(H2("주행 데이터"),
            T("속도·누적 시간 차이·스로틀·브레이크를 트랙 거리 순으로 겹쳐 봅니다. 마우스를 올리면 지도에도 같은 지점이 표시됩니다.", 12, "Dim").With(M(0, 4, 0, 0)),
            _chart.With(M(0, 12, 0, 0))));
        // 그래프와 지도에서 가리키는 지점을 함께 보여 준다
        _chart.HoverChanged += i => _map.ShowAt(i);
        _map.HoverChanged += i => _chart.ShowAt(i);

        _body = Stack(pickers.With(M(0, 16, 0, 0)), summary.With(M(0, 16, 0, 0)), mapPanel.With(M(0, 16, 0, 0)),
            cornerPanel.With(M(0, 16, 0, 0)), chartPanel.With(M(0, 16, 0, 0)));
        Content = Stack(Stack(Orientation.Horizontal, Label("서킷 · 차량").With(M(0, 9, 12, 0)), _combo), _empty, _body);
    }

    private static FrameworkElement Swatch(string brush) => new Rectangle
    {
        Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = Br(brush), Margin = M(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// 처음 열 때와 새 랩이 저장됐을 때 불린다: 가장 최근에 달린 서킷·차량을 고르고
    /// 기본 비교(가장 빠른 랩 vs 방금 랩)로 맞춘다. 새 기록이 없으면 다시 불리지 않으므로 직접 고른 비교는 유지된다.
    /// </summary>
    public void Refresh()
    {
        _loading = true;
        _combo.Items.Clear();
        ComboItem? latest = null;
        DateTime latestAt = DateTime.MinValue;
        foreach (var (t, c) in _svc.Store.Combos())
        {
            var item = new ComboItem(t, c);
            _combo.Items.Add(item);
            var last = _svc.Store.LapsWithTrace(t, c).FirstOrDefault();      // 최근 순
            if (last != null && last.RecordedAt > latestAt) { latestAt = last.RecordedAt; latest = item; }
        }
        _combo.SelectedItem = latest ?? (_combo.Items.Count > 0 ? _combo.Items[0] : null);
        _loading = false;
        LoadLaps(defaults: true);
    }

    /// <summary>세션 탭에서 "이 세션 랩 비교하기": A = 세션 최고, B = 개인 최고(같으면 세션 2위).</summary>
    public void PreselectSession(long sessionId)
    {
        var laps = _svc.Store.SessionLaps(sessionId);
        if (laps.Count == 0) return;
        Refresh();
        _combo.SelectedItem = _combo.Items.Cast<ComboItem>().FirstOrDefault(i => i.Track == laps[0].Track && i.Car == laps[0].Car);
        var items = _lapA.Items.Cast<LapItem>().Where(i => !i.Auto).ToList();
        var inSession = items.Where(i => i.Lap.SessionId == sessionId).OrderBy(i => i.Lap.LapTimeMs).ToList();
        if (inSession.Count == 0) return;
        var a = inSession[0];
        var b = items.Where(i => i.Lap.Id != a.Lap.Id && i.Lap.IsClean).OrderBy(i => i.Lap.LapTimeMs).FirstOrDefault();
        if (b != null && b.Lap.LapTimeMs > a.Lap.LapTimeMs && inSession.Count > 1) b = inSession[1];   // 세션 최고가 개인 최고이면 세션 2위와
        _loading = true;
        _lapA.SelectedItem = _lapA.Items.Cast<LapItem>().First(i => !i.Auto && i.Lap.Id == a.Lap.Id);
        _lapB.SelectedItem = _lapB.Items.Cast<LapItem>().FirstOrDefault(i => !i.Auto && i.Lap.Id == b?.Lap.Id) ?? _lapB.SelectedItem;
        _loading = false;
        Show();
    }

    /// <summary>
    /// 랩 목록: 맨 위에 "가장 빠른 랩 (자동)", 그 아래 빠른 순.
    /// 기본 비교: 랩 A = 가장 빠른 랩, 랩 B = 방금 랩. 방금 랩이 가장 빠른 랩이면 그 전까지의 가장 빠른 랩과.
    /// </summary>
    private void LoadLaps(bool defaults = false)
    {
        _loading = true;
        var prevA = _lapA.SelectedItem as LapItem; var prevB = _lapB.SelectedItem as LapItem;
        _lapA.Items.Clear(); _lapB.Items.Clear();
        LapItem? autoA = null, autoB = null;
        var byTime = new List<LapRow>();
        if (_combo.SelectedItem is ComboItem sel)
        {
            byTime = _svc.Store.LapsWithTrace(sel.Track, sel.Car);           // 최근 순
            var fastest = byTime.Where(l => l.IsClean).MinBy(l => l.LapTimeMs);
            if (fastest != null)
            {
                _lapA.Items.Add(autoA = new LapItem(fastest, Auto: true));
                _lapB.Items.Add(autoB = new LapItem(fastest, Auto: true));
            }
            foreach (var l in byTime.OrderBy(l => !l.IsClean).ThenBy(l => l.LapTimeMs))
            { _lapA.Items.Add(new LapItem(l)); _lapB.Items.Add(new LapItem(l)); }
        }

        LapItem? Find(ComboBox box, LapItem? want) => want == null ? null :
            box.Items.Cast<LapItem>().FirstOrDefault(i => i.Auto == want.Auto && (i.Auto || i.Lap.Id == want.Lap.Id));
        LapItem? ById(ComboBox box, long? id) => box.Items.Cast<LapItem>().FirstOrDefault(i => !i.Auto && i.Lap.Id == id);

        if (defaults && byTime.Count > 0)
        {
            var latest = byTime[0];
            var fastest = autoA?.Lap;
            LapRow? other = latest;
            if (fastest != null && latest.Id == fastest.Id)
                other = byTime.Where(l => l.IsClean && (l.RecordedAt, l.Id).CompareTo((latest.RecordedAt, latest.Id)) < 0).MinBy(l => l.LapTimeMs)
                        ?? byTime.Skip(1).FirstOrDefault();
            _lapA.SelectedItem = autoA ?? ById(_lapA, latest.Id);
            _lapB.SelectedItem = ById(_lapB, other?.Id) ?? (_lapB.Items.Count > 1 ? _lapB.Items[^1] : null);
        }
        else
        {
            _lapA.SelectedItem = Find(_lapA, prevA) ?? (_lapA.Items.Count > 0 ? _lapA.Items[0] : null);
            _lapB.SelectedItem = Find(_lapB, prevB) ?? (_lapB.Items.Count > 1 ? _lapB.Items[1] : null);
        }
        _loading = false;
        Show();
    }

    private void Show()
    {
        bool ok = _lapA.Items.Cast<LapItem>().Count(i => !i.Auto) >= 2;
        _empty.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        _body.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        if (!ok || _lapA.SelectedItem is not LapItem ia || _lapB.SelectedItem is not LapItem ib) { Clear(); return; }

        var ta = _svc.Store.LoadTrace(ia.Lap.Id);
        var tb = _svc.Store.LoadTrace(ib.Lap.Id);
        if (ta == null || tb == null || ta.Points != tb.Points) { Clear(); return; }
        var dom = Dominance.Compare(ta, tb);

        if (ia.Lap.Id == ib.Lap.Id) { _result.Text = "같은 랩입니다"; _result.Foreground = Br("Ink"); }
        else if (dom.LapDiffMs == 0) { _result.Text = "두 랩의 기록이 같습니다"; _result.Foreground = Br("Ink"); }
        else
        {
            bool aWins = dom.LapDiffMs < 0;
            _result.Text = $"랩 {(aWins ? "A" : "B")}가 {Math.Abs(dom.LapDiffMs) / 1000.0:0.000}초 빠름";
            _result.Foreground = Br(aWins ? "Blue" : "Orange");
        }
        _resultSub.Text = $"랩 A {Format.Lap(ia.Lap.LapTimeMs)}   ·   랩 B {Format.Lap(ib.Lap.LapTimeMs)}";
        _shareA.Width = new GridLength(Math.Max(0.001, dom.ShareA), GridUnitType.Star);
        _shareB.Width = new GridLength(Math.Max(0.001, 1 - dom.ShareA), GridUnitType.Star);
        _shareAText.Text = $"랩 A가 빠른 구간 {dom.ShareA * 100:0}%";
        _shareBText.Text = $"랩 B가 빠른 구간 {(1 - dom.ShareA) * 100:0}%";

        _sectors.Clear();
        for (int i = 0; i < 3; i++) SectorRow($"S{i + 1}", ia.Lap.Sectors[i], ib.Lap.Sectors[i]);
        SectorRow("랩", ia.Lap.LapTimeMs, ib.Lap.LapTimeMs);

        // 섹터 경계 위치: 랩 A가 S1, S1+S2 누적 시간을 지난 칸
        var idx = new List<int>();
        if (ia.Lap.S1 is int s1 && ia.Lap.S2 is int s2)
            foreach (var cum in new[] { s1, s1 + s2 })
            {
                int i = Array.FindIndex(ta.Time, t => t >= cum);
                if (i > 0) idx.Add(i);
            }
        var corners = Corners.Detect(ta);
        _map.TrackId = ia.Lap.Track;
        _map.Set(ta, tb, dom, [.. idx], corners);
        _chart.Set(ta, tb, [.. idx], corners);
        ShowCorners(ta, tb, corners);
    }

    private void Clear()
    {
        _map.Set(null, null, null, []);
        _chart.Set(null, null, [], []);
        _cornerRows = [];
        FillCorners();
    }

    /// <summary>코너마다: 최저 속도(높은 쪽 굵게), 브레이크를 누가 몇 m 늦게 밟았는지, 그 코너에서 걸린 시간 차이.</summary>
    private void ShowCorners(LapTrace ta, LapTrace tb, IReadOnlyList<Corner> corners)
    {
        _cornerRows = CornerCompare.Compare(ta, tb, corners);
        _cornersAll = false;
        FillCorners();
    }

    /// <summary>
    /// 표 채우기. 코너가 많은 서킷(노르트슐라이페 등)은 표가 너무 길어지므로
    /// 처음에는 시간 차이가 큰 코너 10개를 큰 순서로, 버튼을 누르면 전체를 코너 순서로 보여 준다.
    /// </summary>
    private void FillCorners()
    {
        _corners.Clear();
        var rows = _cornerRows;
        _cornersEmpty.Visibility = rows.Count == 0 && _body.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        bool many = rows.Count > CornerTop + 2;
        var shown = many && !_cornersAll ? rows.OrderByDescending(r => Math.Abs(r.DeltaMs)).Take(CornerTop).ToList() : rows;
        _cornersMore.Visibility = _cornersNote.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        _cornersMore.Content = _cornersAll ? $"시간 차이가 큰 {CornerTop}개만" : $"전체 코너 {rows.Count}개 보기";
        _cornersNote.Text = _cornersAll ? "코너 순서로 전부 보여 줍니다." : $"코너가 많아 시간 차이가 큰 {CornerTop}개를 큰 순서로 먼저 보여 줍니다.";
        foreach (var r in shown)
        {
            string brake = r.BrakeLaterM switch
            {
                null => "—",
                double m when Math.Abs(m) < 3 => "같음",
                double m => $"{(m > 0 ? "A" : "B")}가 {Math.Abs(m):0}m 늦게",
            };
            string brakeInk = r.BrakeLaterM is double bm && Math.Abs(bm) >= 3 ? (bm > 0 ? "Blue" : "Orange") : "Muted";
            bool same = Math.Abs(r.DeltaMs) < 1;
            _corners.AddRow([
                new($"{r.Corner.Number}  ·  {(r.Corner.Left ? "좌" : "우")}", "Muted"),
                new($"{r.MinSpeedA:0} km/h", "Ink", Mono: true, Bold: r.MinSpeedA > r.MinSpeedB + 0.5f),
                new($"{r.MinSpeedB:0} km/h", "Ink", Mono: true, Bold: r.MinSpeedB > r.MinSpeedA + 0.5f),
                new(brake, brakeInk),
                new(same ? "0.000" : Format.Delta(r.DeltaMs), same ? "Muted" : r.DeltaMs < 0 ? "Blue" : "Orange", Mono: true, Bold: true),
            ]);
        }
    }

    private void SectorRow(string name, int? a, int? b)
    {
        string diff = "—", brush = "Muted";
        if (a is int x && b is int y)
        {
            diff = Format.Delta(x - y);
            brush = x < y ? "Blue" : x > y ? "Orange" : "Muted";
        }
        _sectors.AddRow([new(name, "Muted"), new(Format.Lap(a), Mono: true), new(Format.Lap(b), Mono: true), new(diff, brush, Mono: true, Bold: true)]);
    }

    private sealed record LapItem(LapRow Lap, bool Auto = false)
    {
        public override string ToString() => Auto ? $"가장 빠른 랩 (자동)  ·  {Format.Lap(Lap.LapTimeMs)}  ·  {Lap.RecordedAt:MM-dd HH:mm}" :
            $"{Format.Lap(Lap.LapTimeMs)}  ·  {Lap.RecordedAt:MM-dd HH:mm}  ·  랩 {Lap.LapNumber}  ·  {Format.Session(Lap.SessionType)}{(Lap.IsValid ? "" : "  · 무효")}";
    }
}
