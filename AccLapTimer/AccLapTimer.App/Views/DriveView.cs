using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AccLapTimer.Core;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App.Views;

/// <summary>
/// 주행 탭: 지금 달리는 랩(시간·델타·섹터)과 이번 세션 랩 목록.
/// 실시간 부분은 1초에 10번 Tick으로 글자만 바꾸고, 랩 목록은 랩이 저장될 때만 다시 그린다
/// (매번 다시 만들면 화면이 깜박이고 CPU를 쓸데없이 쓴다).
/// </summary>
public sealed class DriveView : UserControl, IView
{
    private readonly AppServices _svc;

    private readonly TextBlock _track = InfoValue(), _car = InfoValue(), _session = InfoValue(), _tyre = InfoValue();
    private readonly TextBlock _lapTitle = H2("현재 랩");
    private readonly Border _validChip = Chip("유효 랩");
    private readonly TextBlock _time = new() { Text = "—", FontSize = 64, Style = St("MonoBig"), Margin = M(0, 10, 0, 0) };
    private readonly TextBlock _delta = T("", 22, "Muted", mono: true, bold: true);
    private readonly TextBlock _deltaLabel = T("개인 최고 대비 (예상)", 12, "Muted");
    private readonly TextBlock _hint = T("", 13, "Dim");
    private readonly SectorBox[] _sectors = [new("S1"), new("S2"), new("S3")];

    private readonly TextBlock _sessBest = BigValue("PurpleInk"), _pb = BigValue(), _ideal = BigValue();
    private readonly TextBlock _idealSub = T("", 12, "Dim");
    private readonly TextBlock _pbSub = T("", 12, "Dim"), _sessBestSub = T("", 12, "Dim");

    private readonly Table _laps = new(
        new Col("랩", 0.6), new Col("랩타임", 1.2, true), new Col("S1", 1, true), new Col("S2", 1, true),
        new Col("S3", 1, true), new Col("최고 대비", 1, true), new Col("상태", 1.6));
    private readonly TextBlock _lapsEmpty = Empty("이번 세션에서 완주한 랩이 아직 없습니다.");

    private long? _sessionId;
    private (string Track, string Car)? _combo;
    private LapRow? _pbRow;
    private List<LapRow> _sessionLaps = [];
    private int?[] _sessionBestSectors = new int?[3];

    public DriveView(AppServices svc)
    {
        _svc = svc;
        _svc.LapSaved += OnLapSaved;

        var info = Row(16,
            Card(Stack(Label("서킷"), _track)), Card(Stack(Label("차량"), _car)),
            Card(Stack(Label("세션"), _session)), Card(Stack(Label("타이어"), _tyre)));

        // 현재 랩 판
        var head = new DockPanel();
        DockPanel.SetDock(_validChip, Dock.Right);
        head.Children.Add(_validChip);
        head.Children.Add(_lapTitle);
        var deltaRow = Stack(Orientation.Horizontal, _delta, _deltaLabel.With(M(10, 0, 0, 3)));
        _deltaLabel.VerticalAlignment = VerticalAlignment.Bottom;
        var sectors = Row(12, _sectors.Select(s => (UIElement)s.Root).ToArray());
        var current = Panel(Stack(head, _time, deltaRow, _hint.With(M(0, 4, 0, 0)), sectors.With(M(0, 18, 0, 0))));

        // 기록 판
        var records = Panel(Stack(
            H2("기록"),
            Label("이번 세션 최고").With(M(0, 16, 0, 0)), _sessBest, _sessBestSub,
            Label("개인 최고").With(M(0, 14, 0, 0)), _pb, _pbSub,
            Label("이번 세션 이론 최고").With(M(0, 14, 0, 0)), _ideal, _idealSub));

        var mid = new Grid { Margin = M(0, 16, 0, 0) };
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mid.Children.Add(current);
        Grid.SetColumn(records, 2);
        mid.Children.Add(records);

        var lapsPanel = Panel(Stack(H2("이번 세션 랩"), _laps.With(M(0, 12, 0, 0)), _lapsEmpty)).With(M(0, 16, 0, 0));

        Content = Stack(info, mid, lapsPanel);
        Tick(_svc.Recorder.State);
    }

    private static TextBlock InfoValue() => T("—", 16, bold: true).With(M(0, 4, 0, 0));
    private static TextBlock BigValue(string brush = "Ink") => T("—", 26, brush, mono: true, bold: true).With(M(0, 2, 0, 0));

    /// <summary>1초에 10번 불린다: 실시간 값만 갱신.</summary>
    public void Tick(LiveState s)
    {
        bool driving = s.State is GameState.Live or GameState.Pause;
        if (driving)
        {
            _track.Text = Format.Track(s.Track);
            _car.Text = s.Car;
            _session.Text = Format.Session(s.Session);
            _tyre.Text = Format.Tyre(s.Tyre);
            if (_combo != (s.Track, s.Car)) { _combo = (s.Track, s.Car); LoadPb(); }
            if (s.SessionId != null && s.SessionId != _sessionId) { _sessionId = s.SessionId; LoadSession(); }
        }

        _lapTitle.Text = driving ? $"현재 랩 · 랩 {s.LapNumber}" : "현재 랩";
        _validChip.Visibility = driving ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)_validChip.Child).Text = s.LapValid ? "유효 랩" : "무효 랩";
        ((TextBlock)_validChip.Child).Foreground = Br(s.LapValid ? "ChipInk" : "Invalid");
        _validChip.Background = s.LapValid ? Br("ChipBg") : Fill(0x3A, 0x1E, 0x22);

        _time.Text = driving ? Format.Lap(s.CurrentMs) : "—";
        _time.Foreground = Br(driving && !s.LapValid ? "Invalid" : "Ink");
        _hint.Text = s.State switch
        {
            GameState.Waiting => "ACC를 켜고 주행을 시작하면 자동으로 기록합니다.",
            GameState.Menu => "메뉴에 있습니다. 주행을 시작하면 이어서 기록합니다.",
            GameState.Replay => "리플레이는 기록하지 않습니다.",
            GameState.Pause => "일시정지 중",
            _ => "",
        };

        if (driving && s.DeltaMs is float d)
        {
            _delta.Text = Format.Delta(d);
            _delta.Foreground = Br(d <= 0 ? "Green" : "Invalid");
            _deltaLabel.Visibility = Visibility.Visible;
        }
        else
        {
            _delta.Text = "";
            _deltaLabel.Visibility = Visibility.Collapsed;
        }

        // 섹터 칸: 끝난 섹터는 그 섹터 시간, 지금 섹터는 흐르는 시간 + 진행 막대
        var splits = s.Splits ?? [];
        for (int i = 0; i < 3; i++)
        {
            var box = _sectors[i];
            int prev = i == 0 ? 0 : (i - 1 < splits.Length ? splits[i - 1] : -1);
            int? pbSec = s.PbSectors != null && i < s.PbSectors.Length ? s.PbSectors[i] : null;
            if (!driving) { box.Set("—", null, false, false, null); continue; }
            if (i < splits.Length)
            {
                int sec = splits[i] - prev;
                bool sessBest = s.LapValid && (_sessionBestSectors[i] is not int b || sec < b);
                box.Set(Format.Lap(sec), pbSec is int p ? Format.Delta(sec - p) : null, sessBest, false, null, pbSec is int p2 && sec <= p2);
            }
            else if (i == splits.Length && i == s.SectorIndex && prev >= 0)
            {
                int run = Math.Max(0, s.CurrentMs - prev);
                double? progress = pbSec is int p ? Math.Min(1, (double)run / p) : null;
                box.Set(Format.Lap(run), null, false, true, progress);
            }
            else box.Set("—", null, false, false, null);
        }
    }

    private static SolidColorBrush Fill(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private void OnLapSaved(LapSaved e)
    {
        _sessionId = e.SessionId;
        _combo = (e.Record.Track, e.Record.Car);
        LoadPb();
        LoadSession();
    }

    public void Refresh()
    {
        if (_combo != null) LoadPb();
        LoadSession();
    }

    private void LoadPb()
    {
        _pbRow = _combo is var (t, c) ? _svc.Store.BestLap(t, c) : null;
        _pb.Text = Format.Lap(_pbRow?.LapTimeMs);
        _pbSub.Text = _pbRow == null ? "" : _pbRow.RecordedAt.ToString("yyyy-MM-dd HH:mm");
    }

    private void LoadSession()
    {
        _sessionLaps = _sessionId is long id ? _svc.Store.SessionLaps(id) : [];
        var stats = Stats.Summarize(_sessionLaps);
        _sessionBestSectors = stats.BestSectors;
        var best = _sessionLaps.Where(l => l.IsClean).MinBy(l => l.LapTimeMs);
        _sessBest.Text = Format.Lap(best?.LapTimeMs);
        _sessBestSub.Text = best == null ? "" : $"랩 {best.LapNumber}";
        var (ideal, mini) = _svc.Store.Ideal(_sessionLaps.Where(l => l.IsClean).ToList(), stats.IdealMs);
        _ideal.Text = Format.Lap(ideal);
        _idealSub.Text = ideal == null ? "" : mini ? $"미니 섹터 {Dominance.DefaultMiniSectors}개 최고의 합" : "섹터별 최고의 합";

        _laps.Clear();
        foreach (var l in _sessionLaps)      // 최근 랩이 맨 위
            _laps.AddRow(LapCells(l, best?.LapTimeMs, stats.BestSectors));
        _lapsEmpty.Visibility = _sessionLaps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>랩 한 줄: 세션 최고는 보라, 무효는 흐린 취소선.</summary>
    internal static Cell[] LapCells(LapRow l, int? bestMs, int?[] bestSectors)
    {
        bool isBest = l.IsClean && l.LapTimeMs == bestMs;
        string ink = !l.IsValid ? "Dim" : isBest ? "PurpleInk" : "Ink";
        Cell Sec(int i) => new(Format.Lap(l.Sectors[i]),
            l.IsValid && l.Sectors[i] != null && l.Sectors[i] == bestSectors[i] ? "PurpleInk" : l.IsValid ? "Ink" : "Dim",
            Mono: true, Strike: !l.IsValid);
        string vs = bestMs is int b && l.IsClean ? (l.LapTimeMs == b && l.IsClean ? "최고" : Format.Delta(l.LapTimeMs - b)) : "—";
        return
        [
            new($"{l.LapNumber}", ink),
            new(Format.Lap(l.LapTimeMs), ink, Mono: true, Strike: !l.IsValid, Bold: isBest),
            Sec(0), Sec(1), Sec(2),
            new(vs, isBest ? "PurpleInk" : "Muted", Mono: true),
            new(StatusText(l), !l.IsValid ? "Invalid" : l.IsPit ? "Muted" : isBest ? "PurpleInk" : "Muted"),
        ];
    }

    internal static string StatusText(LapRow l) =>
        !l.IsValid ? (l.IsPit ? "무효 · 피트" : "무효 (트랙 이탈)") : l.IsPit ? (l.LapNumber <= 1 ? "피트 아웃 랩" : "피트 랩") : "유효";

    /// <summary>섹터 칸 하나: 시간, 개인 최고 대비, 진행 막대. 이번 세션 최고면 위 테두리가 보라색.</summary>
    private sealed class SectorBox
    {
        public readonly Border Root;
        private readonly TextBlock _time = T("—", 20, mono: true, bold: true);
        private readonly TextBlock _sub = T("", 12, "Dim", mono: true);
        private readonly Border _bar = new() { Height = 3, CornerRadius = new CornerRadius(2), Background = Br("Blue"), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border _track = new() { Height = 3, CornerRadius = new CornerRadius(2), Background = Br("Line"), Margin = M(0, 10, 0, 0) };

        public SectorBox(string name)
        {
            _track.Child = _bar;
            Root = new Border
            {
                Style = St("Inner"), BorderThickness = new Thickness(0, 3, 0, 0), BorderBrush = Brushes.Transparent,
                Child = Stack(Label(name), _time.With(M(0, 4, 0, 0)), _sub, _track),
            };
        }

        public void Set(string time, string? sub, bool sessionBest, bool running, double? progress, bool fasterThanPb = false)
        {
            _time.Text = time;
            _time.Foreground = Br(running ? "ChipInk" : sessionBest ? "PurpleInk" : "Ink");
            _sub.Text = sub ?? (running ? "진행 중" : "");
            _sub.Foreground = Br(sub == null ? "Dim" : fasterThanPb ? "Green" : "Invalid");
            Root.BorderBrush = sessionBest ? Br("Purple") : running ? Br("Blue") : Brushes.Transparent;
            _track.Visibility = progress != null ? Visibility.Visible : Visibility.Hidden;
            if (progress is double p) _bar.Width = Math.Max(0, (_track.ActualWidth > 0 ? _track.ActualWidth : 100) * p);
        }
    }
}
