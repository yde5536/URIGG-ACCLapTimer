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
    private readonly ComboBox _combo = Combo(320);
    private readonly Picker _pa = new(), _pb = new();
    private FrameworkElement _mapPanel = null!;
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
        _pa.Changed += () => { if (!_loading) Show(); };
        _pb.Changed += () => { if (!_loading) Show(); };
        // 코너 표의 행을 누르면 지도로 올라가 그 코너를 깜빡여 보여 준다
        _corners.RowClicked += tag =>
        {
            if (tag is not int n) return;
            _mapPanel.BringIntoView();
            _map.FlashCorner(n);
        };

        var pickers = new Grid();
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        pickers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        FrameworkElement PickerCard(Picker p, string brush, string name) => Card(Stack(
            Stack(Orientation.Horizontal, Swatch(brush), Label(name)),
            T("세션", 12, "Dim").With(M(0, 10, 0, 4)), p.Session,
            T("랩", 12, "Dim").With(M(0, 10, 0, 4)), p.Lap));
        var a = PickerCard(_pa, "Blue", "랩 A");
        var b = PickerCard(_pb, "Orange", "랩 B");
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
        var mapPanel = _mapPanel = Panel(Stack(mapHead, T("구간마다 더 빨리 지나간 랩의 색으로 칠했습니다. 선 위에 마우스를 올리면 자세히 보입니다.", 12, "Dim").With(M(0, 4, 0, 0)), _map.With(M(0, 12, 0, 0))));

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
        var all = _pa.All;
        var inSession = all.Where(l => l.SessionId == sessionId).OrderBy(l => l.LapTimeMs).ToList();
        if (inSession.Count == 0) return;
        var a = inSession[0];
        var b = all.Where(l => l.Id != a.Id && l.IsClean).MinBy(l => l.LapTimeMs);
        if (b != null && b.LapTimeMs > a.LapTimeMs && inSession.Count > 1) b = inSession[1];   // 세션 최고가 개인 최고이면 세션 2위와
        _loading = true;
        _pa.Select(sessionId, a.Id);
        if (b != null) _pb.Select(b.SessionId, b.Id);
        _loading = false;
        Show();
    }

    /// <summary>
    /// 세션·랩 목록을 다시 채운다.
    /// 기본 비교: 랩 A = 모든 세션의 가장 빠른 랩(자동), 랩 B = 방금 랩(그 세션에서). 방금 랩이 가장 빠른 랩이면 그 전까지의 가장 빠른 랩과.
    /// </summary>
    private void LoadLaps(bool defaults = false)
    {
        _loading = true;
        var byTime = new List<LapRow>();
        var sessions = new List<SessionRow>();
        if (_combo.SelectedItem is ComboItem sel)
        {
            byTime = _svc.Store.LapsWithTrace(sel.Track, sel.Car);           // 최근 순
            sessions = _svc.Store.Sessions(sel.Track, sel.Car);
        }
        _pa.Load(byTime, sessions);
        _pb.Load(byTime, sessions);
        if (byTime.Count > 0)
        {
            var latest = byTime[0];
            var fastest = byTime.Where(l => l.IsClean).MinBy(l => l.LapTimeMs);
            LapRow? other = latest;
            if (fastest != null && latest.Id == fastest.Id)
                other = byTime.Where(l => l.IsClean && (l.RecordedAt, l.Id).CompareTo((latest.RecordedAt, latest.Id)) < 0).MinBy(l => l.LapTimeMs)
                        ?? byTime.Skip(1).FirstOrDefault();
            if (fastest != null) _pa.Select(null, null);
            else _pa.Select(latest.SessionId, latest.Id);
            if (other != null) _pb.Select(other.SessionId, other.Id);
        }
        _loading = false;
        Show();
    }

    private void Show()
    {
        bool ok = _pa.All.Count >= 2;
        _empty.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        _body.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        if (!ok || _pa.Selected is not LapRow la || _pb.Selected is not LapRow lb) { Clear(); return; }

        var ta = _svc.Store.LoadTrace(la.Id);
        var tb = _svc.Store.LoadTrace(lb.Id);
        if (ta == null || tb == null || ta.Points != tb.Points) { Clear(); return; }
        var dom = Dominance.Compare(ta, tb);

        if (la.Id == lb.Id) { _result.Text = "같은 랩입니다"; _result.Foreground = Br("Ink"); }
        else if (dom.LapDiffMs == 0) { _result.Text = "두 랩의 기록이 같습니다"; _result.Foreground = Br("Ink"); }
        else
        {
            bool aWins = dom.LapDiffMs < 0;
            _result.Text = $"랩 {(aWins ? "A" : "B")}가 {Math.Abs(dom.LapDiffMs) / 1000.0:0.000}초 빠름";
            _result.Foreground = Br(aWins ? "Blue" : "Orange");
        }
        _resultSub.Text = $"랩 A {Format.Lap(la.LapTimeMs)}   ·   랩 B {Format.Lap(lb.LapTimeMs)}";
        _shareA.Width = new GridLength(Math.Max(0.001, dom.ShareA), GridUnitType.Star);
        _shareB.Width = new GridLength(Math.Max(0.001, 1 - dom.ShareA), GridUnitType.Star);
        _shareAText.Text = $"랩 A가 빠른 구간 {dom.ShareA * 100:0}%";
        _shareBText.Text = $"랩 B가 빠른 구간 {(1 - dom.ShareA) * 100:0}%";

        _sectors.Clear();
        for (int i = 0; i < 3; i++) SectorRow($"S{i + 1}", la.Sectors[i], lb.Sectors[i]);
        SectorRow("랩", la.LapTimeMs, lb.LapTimeMs);

        // 섹터 경계 위치: 랩 A가 S1, S1+S2 누적 시간을 지난 칸
        var idx = new List<int>();
        if (la.S1 is int s1 && la.S2 is int s2)
            foreach (var cum in new[] { s1, s1 + s2 })
            {
                int i = Array.FindIndex(ta.Time, t => t >= cum);
                if (i > 0) idx.Add(i);
            }
        var corners = Corners.Detect(ta);
        _map.TrackId = la.Track;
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
            ], tag: r.Corner.Number);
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


    /// <summary>
    /// 랩 하나를 고르는 칸: 위에서 세션, 아래에서 그 세션의 랩.
    /// 세션은 "오늘 오후 3:20 · 예선 12랩 · 최고 1:47.499"처럼 언제·무엇을·얼마나·가장 잘한 기록으로 보여 준다.
    /// 맨 위 "모든 세션"을 고르면 이전처럼 모든 랩을 빠른 순으로 (맨 위는 가장 빠른 랩 자동).
    /// </summary>
    private sealed class Picker
    {
        public readonly ComboBox Session = Combo(340), Lap = Combo(340);
        public event Action? Changed;
        private bool _busy;
        private int? _pbMs;

        /// <summary>주행 기록이 있는 랩 (최근 순).</summary>
        public List<LapRow> All { get; private set; } = [];
        public LapRow? Selected => (Lap.SelectedItem as Item)?.Lap;

        public Picker()
        {
            Session.HorizontalAlignment = Lap.HorizontalAlignment = HorizontalAlignment.Stretch;
            Session.SelectionChanged += (_, _) => { if (_busy) return; FillLaps(null); Changed?.Invoke(); };
            Lap.SelectionChanged += (_, _) => { if (!_busy) Changed?.Invoke(); };
        }

        public void Load(List<LapRow> all, List<SessionRow> sessions)
        {
            _busy = true;
            All = all;
            _pbMs = all.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min();
            var now = DateTime.Now;
            Session.Items.Clear();
            Lap.Items.Clear();
            Session.Items.Add(new SessionItem(null, $"모든 세션  ·  빠른 순 ({all.Count}랩)"));
            foreach (var s in sessions)
            {
                var laps = all.Where(l => l.SessionId == s.Id).ToList();
                if (laps.Count == 0) continue;     // 주행 기록이 있는 랩이 없는 세션은 비교할 수 없다
                int? best = laps.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min();
                string pb = best != null && best == _pbMs ? "  ·  ★ 개인 최고" : "";
                Session.Items.Add(new SessionItem(s.Id,
                    $"{Format.When(s.StartedAt, now)}  ·  {Format.Session(s.SessionType)} {laps.Count}랩  ·  최고 {Format.Lap(best)}{pb}"));
            }
            _busy = false;
        }

        /// <summary>sessionId: null = 모든 세션. lapId: null = 기본(모든 세션이면 가장 빠른 랩 자동, 세션이면 그 세션 최고).</summary>
        public void Select(long? sessionId, long? lapId)
        {
            _busy = true;
            Session.SelectedItem = Session.Items.Cast<SessionItem>().FirstOrDefault(i => i.Id == sessionId)
                                   ?? (Session.Items.Count > 0 ? Session.Items[0] : null);
            FillLaps(lapId);
            _busy = false;
        }

        private void FillLaps(long? lapId)
        {
            bool was = _busy;
            _busy = true;
            Lap.Items.Clear();
            var now = DateTime.Now;
            if ((Session.SelectedItem as SessionItem)?.Id is not long sid)
            {
                var fastest = All.Where(l => l.IsClean).MinBy(l => l.LapTimeMs);
                if (fastest != null)
                    Lap.Items.Add(new Item(fastest, $"가장 빠른 랩 (자동)  ·  {Format.Lap(fastest.LapTimeMs)}  ·  {Format.When(fastest.RecordedAt, now)}", Auto: true));
                foreach (var l in All.OrderBy(l => !l.IsClean).ThenBy(l => l.LapTimeMs))
                    Lap.Items.Add(new Item(l, $"{Format.Lap(l.LapTimeMs)}  ·  {Format.When(l.RecordedAt, now)}  ·  랩 {l.LapNumber}{Tags(l, null)}"));
            }
            else
            {
                var laps = All.Where(l => l.SessionId == sid).OrderBy(l => l.LapNumber).ThenBy(l => l.Id).ToList();
                int? best = laps.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min();
                foreach (var l in laps) Lap.Items.Add(new Item(l, $"랩 {l.LapNumber}  ·  {Format.Lap(l.LapTimeMs)}{Tags(l, best)}"));
            }
            var items = Lap.Items.Cast<Item>().ToList();
            Lap.SelectedItem = (lapId is long id ? items.FirstOrDefault(i => !i.Auto && i.Lap.Id == id) : null)
                               ?? items.FirstOrDefault(i => i.Auto)
                               ?? items.Where(i => i.Lap.IsClean).MinBy(i => i.Lap.LapTimeMs)
                               ?? items.FirstOrDefault();
            _busy = was;
        }

        /// <summary>랩 옆 표시: ★ 개인 최고 / 세션 최고 / 무효 / 피트.</summary>
        private string Tags(LapRow l, int? sessionBest)
        {
            if (!l.IsValid) return "  ·  무효";
            if (l.IsPit) return "  ·  피트";
            if (l.LapTimeMs == _pbMs) return "  ·  ★ 개인 최고";
            if (l.LapTimeMs == sessionBest) return "  ·  세션 최고";
            return "";
        }

        private sealed record SessionItem(long? Id, string Text) { public override string ToString() => Text; }
        private sealed record Item(LapRow Lap, string Text, bool Auto = false) { public override string ToString() => Text; }
    }
}
