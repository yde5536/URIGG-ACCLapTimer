using System.Windows;
using System.Windows.Controls;
using AccLapTimer.Core;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App.Views;

/// <summary>세션 탭: 세션(한 번 접속해서 달린 묶음) 목록과 고른 세션의 랩. 비교로 넘기거나 지울 수 있다.</summary>
public sealed class SessionsView : UserControl, IView
{
    private readonly AppServices _svc;
    private readonly Action<long> _compare;
    private readonly ComboBox _trackFilter = Combo(220), _carFilter = Combo(220);
    private readonly Table _sessions = new(
        new Col("시작", 1.4), new Col("세션", 0.8), new Col("서킷", 1.3), new Col("차량", 1.6),
        new Col("랩 (유효)", 0.9, true), new Col("최고", 1, true), new Col("평균", 1, true));
    private readonly TextBlock _sessionsEmpty = Empty("세션이 없습니다.");
    private readonly TextBlock _title = H2("");
    private readonly TextBlock _sub = T("", 13, "Muted");
    private readonly TextBlock _laps, _best, _mean, _sd;
    private readonly Table _lapTable = new(
        new Col("랩", 0.6), new Col("랩타임", 1.2, true), new Col("S1", 1, true), new Col("S2", 1, true),
        new Col("S3", 1, true), new Col("최고 대비", 1, true), new Col("상태", 1.6));
    private readonly Border _detail;
    private SessionRow? _selected;
    private bool _loading;

    public SessionsView(AppServices svc, Action<long> compare)
    {
        _svc = svc;
        _compare = compare;
        Border b1, b2, b3, b4;
        (b1, _laps) = Tile("랩 (유효 / 전체)");
        (b2, _best) = Tile("최고", "PurpleInk");
        (b3, _mean) = Tile("평균");
        (b4, _sd) = Tile("표준편차");

        _trackFilter.SelectionChanged += (_, _) => { if (!_loading) LoadSessions(); };
        _carFilter.SelectionChanged += (_, _) => { if (!_loading) LoadSessions(); };
        _sessions.RowClicked += tag => { if (tag is SessionRow s) ShowSession(s); };

        var filters = Stack(Orientation.Horizontal,
            Label("서킷").With(M(0, 9, 10, 0)), _trackFilter, Label("차량").With(M(20, 9, 10, 0)), _carFilter);

        var head = new DockPanel();
        var buttons = Stack(Orientation.Horizontal,
            Button("이 세션 랩 비교하기", "BtnPrimary", (_, _) => { if (_selected != null) _compare(_selected.Id); }),
            Button("세션 삭제", "BtnDanger", (_, _) => Delete()).With(M(8, 0, 0, 0)));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(Stack(_title, _sub.With(M(0, 4, 0, 0))));

        _detail = Panel(Stack(head, Row(16, b1, b2, b3, b4).With(M(0, 16, 0, 0)), _lapTable.With(M(0, 16, 0, 0))));
        _detail.Margin = M(0, 16, 0, 0);

        Content = Stack(filters,
            Panel(Stack(H2("세션"), _sessions.With(M(0, 12, 0, 0)), _sessionsEmpty)).With(M(0, 16, 0, 0)),
            _detail);
    }

    public void Refresh()
    {
        var combos = _svc.Store.Combos();
        _loading = true;
        Fill(_trackFilter, combos.Select(c => c.Track).Distinct().OrderBy(Format.Track).Select(t => new Opt(Format.Track(t), t)));
        Fill(_carFilter, combos.Select(c => c.Car).Distinct().Order().Select(c => new Opt(c, c)));
        _loading = false;
        LoadSessions();
    }

    private static void Fill(ComboBox box, IEnumerable<Opt> opts)
    {
        var prev = (box.SelectedItem as Opt)?.Value;
        box.Items.Clear();
        box.Items.Add(new Opt("전체", null));
        foreach (var o in opts) box.Items.Add(o);
        box.SelectedItem = box.Items.Cast<Opt>().FirstOrDefault(o => o.Value == prev) ?? box.Items[0];
    }

    private void LoadSessions()
    {
        var list = _svc.Store.Sessions((_trackFilter.SelectedItem as Opt)?.Value, (_carFilter.SelectedItem as Opt)?.Value);
        var keep = list.FirstOrDefault(s => s.Id == _selected?.Id) ?? list.FirstOrDefault();
        _sessions.Clear();
        foreach (var s in Enumerable.Reverse(list))      // 오래된 세션이 위, 새 세션이 아래
            _sessions.AddRow(
            [
                new(s.StartedAt.ToString("yyyy-MM-dd HH:mm")), new(Format.Session(s.SessionType), "Muted"),
                new(Format.Track(s.Track)), new(s.Car, "Muted"), new($"{s.Laps} ({s.ValidLaps})", Mono: true),
                new(Format.Lap(s.BestMs), "PurpleInk", Mono: true), new(Format.Lap(s.MeanMs), Mono: true),
            ], s, s.Id == keep?.Id);
        _sessionsEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (keep != null) ShowSession(keep);
        else { _selected = null; _detail.Visibility = Visibility.Collapsed; }
    }

    private void ShowSession(SessionRow s)
    {
        _selected = s;
        _detail.Visibility = Visibility.Visible;
        _title.Text = $"{s.StartedAt:yyyy-MM-dd HH:mm} · {Format.Session(s.SessionType)}";
        _sub.Text = $"{Format.Track(s.Track)} · {s.Car} · {s.StartedAt:HH:mm}–{s.LastAt:HH:mm}";
        var laps = _svc.Store.SessionLaps(s.Id);
        var st = Stats.Summarize(laps);
        _laps.Text = $"{st.CleanCount} / {st.Count}";
        _best.Text = Format.Lap(st.BestMs);
        _mean.Text = Format.Lap(st.MeanMs);
        _sd.Text = st.StdevMs is double sd ? $"±{sd / 1000:0.000}" : "—";
        _lapTable.Clear();
        foreach (var l in laps) _lapTable.AddRow(DriveView.LapCells(l, st.BestMs, st.BestSectors));
    }

    private void Delete()
    {
        if (_selected is not SessionRow s) return;
        var ok = MessageBox.Show(Window.GetWindow(this)!,
            $"{s.StartedAt:yyyy-MM-dd HH:mm} {Format.Session(s.SessionType)} 세션과 랩 {s.Laps}개를 지울까요?\n지운 기록은 되돌릴 수 없습니다.",
            "세션 삭제", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (ok != MessageBoxResult.OK) return;
        _svc.Store.DeleteSession(s.Id);
        _selected = null;
        _svc.NotifyDataChanged();
    }

    private sealed record Opt(string Text, string? Value)
    {
        public override string ToString() => Text;
    }
}
