using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AccLapTimer.Core;

namespace AccLapTimer.App.Controls;

/// <summary>
/// 랩타임 추이 그래프. 가로 = 랩 순서(시간순), 세로 = 랩타임이며 빠를수록 위.
/// 유효 랩은 채운 점, 무효·피트 랩은 빈 점, 개인 최고는 보라 점선.
/// 세션이 바뀌는 곳에 세로선과 날짜를 그려 "언제 늘었는지"를 바로 볼 수 있게 한다.
/// 직접 그리는 이유: 점이 수백 개여도 가볍고, 축·툴팁을 디자인 시안대로 맞추기 쉽다.
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    private List<LapRow> _laps = [];
    private int _hover = -1;
    private double _yMin, _yMax, _step = 1000;
    private Rect _plot;

    private const double PadL = 64, PadR = 16, PadT = 34, PadB = 28;

    public TrendChart()
    {
        Height = 300;
        MouseMove += (_, e) => UpdateHover(e.GetPosition(this));
        MouseLeave += (_, _) => { _hover = -1; InvalidateVisual(); };
    }

    public void SetLaps(IEnumerable<LapRow> laps)
    {
        _laps = laps.OrderBy(l => l.RecordedAt).ThenBy(l => l.Id).ToList();
        // 세로 범위: 정상 랩 기준. 피트 랩처럼 훨씬 느린 랩까지 맞추면 나머지가 납작해지므로 가장자리에 붙인다.
        var basis = _laps.Where(l => l.IsClean).Select(l => (double)l.LapTimeMs).ToList();
        if (basis.Count == 0) basis = _laps.Select(l => (double)l.LapTimeMs).ToList();
        if (basis.Count > 0)
        {
            basis.Sort();
            double lo = basis[0], hi = basis[(int)Math.Floor((basis.Count - 1) * 0.95)];
            double pad = Math.Max(300, (hi - lo) * 0.12);
            // 눈금이 0.5초·1초처럼 읽기 쉬운 값에 오도록 범위를 눈금 간격에 맞춘다
            _step = new double[] { 100, 200, 250, 500, 1000, 2000, 5000, 10000, 30000, 60000 }
                .FirstOrDefault(st => (hi - lo + pad * 2) / st <= 5, 60000);
            _yMin = Math.Floor((lo - pad) / _step) * _step;
            _yMax = Math.Ceiling((hi + pad) / _step) * _step;
        }
        _hover = -1;
        InvalidateVisual();
    }

    private double X(int i) => _laps.Count <= 1 ? _plot.Left + _plot.Width / 2 : _plot.Left + _plot.Width * i / (_laps.Count - 1);
    // 빠를수록 위: 작은 값이 위쪽
    private double Y(double ms) => _plot.Top + _plot.Height * Math.Clamp((ms - _yMin) / (_yMax - _yMin), 0, 1);

    private void UpdateHover(Point p)
    {
        int best = -1; double bestD = 14;
        for (int i = 0; i < _laps.Count; i++)
        {
            double d = Math.Abs(X(i) - p.X) + (Math.Abs(Y(_laps[i].LapTimeMs) - p.Y) * 0.25);
            if (d < bestD) { bestD = d; best = i; }
        }
        if (best != _hover) { _hover = best; InvalidateVisual(); }
    }

    private static FormattedText Text(string s, double size, Brush b, bool mono = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(mono ? Ui.Mono : new FontFamily("Segoe UI, Malgun Gothic"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            size, b, 1.0);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // 빈 곳에서도 마우스를 받도록
        _plot = new Rect(PadL, PadT, Math.Max(10, w - PadL - PadR), Math.Max(10, h - PadT - PadB));
        var line = Ui.Br("Line"); var dim = Ui.Br("Dim"); var muted = Ui.Br("Muted");

        if (_laps.Count == 0)
        {
            var t = Text("아직 기록된 랩이 없습니다.", 13, dim);
            dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
            return;
        }

        // 가로 눈금선 4개 + 시간 표시
        var gridPen = new Pen(line, 1);
        for (double ms = _yMin; ms <= _yMax + 1; ms += _step)
        {
            double y = Math.Round(Y(ms)) + 0.5;
            dc.DrawLine(gridPen, new Point(_plot.Left, y), new Point(_plot.Right, y));
            var lbl = Text(Format.Lap(ms), 11, dim, mono: true);
            dc.DrawText(lbl, new Point(_plot.Left - lbl.Width - 8, y - lbl.Height / 2));
        }
        var cap = Text("↑ 위로 갈수록 빠름", 11, dim);
        dc.DrawText(cap, new Point(_plot.Left, _plot.Bottom + 8));

        // 세션 경계: 세로선 + 날짜·세션
        var sepPen = new Pen(line, 1) { DashStyle = new DashStyle([3, 3], 0) };
        double lastLabelRight = double.NegativeInfinity;
        for (int i = 0; i < _laps.Count; i++)
        {
            if (i > 0 && _laps[i].SessionId == _laps[i - 1].SessionId) continue;
            double x = i == 0 ? _plot.Left : (X(i - 1) + X(i)) / 2;
            if (i > 0) dc.DrawLine(sepPen, new Point(x, _plot.Top - 6), new Point(x, _plot.Bottom));
            var lbl = Text($"{_laps[i].RecordedAt:MM-dd} {Format.Session(_laps[i].SessionType)}", 11, muted);
            if (x + 4 > lastLabelRight && x + 4 + lbl.Width < w)    // 겹치면 생략
            {
                dc.DrawText(lbl, new Point(x + 4, _plot.Top - 20));
                lastLabelRight = x + 4 + lbl.Width + 8;
            }
        }

        // 개인 최고 점선
        var clean = _laps.Where(l => l.IsClean).ToList();
        if (clean.Count > 0)
        {
            int pb = clean.Min(l => l.LapTimeMs);
            double y = Y(pb);
            dc.DrawLine(new Pen(Ui.Br("Purple"), 1.5) { DashStyle = new DashStyle([4, 3], 0) },
                new Point(_plot.Left, y), new Point(_plot.Right, y));
            var lbl = Text($"개인 최고 {Format.Lap(pb)}", 11, Ui.Br("PurpleInk"));
            dc.DrawText(lbl, new Point(_plot.Right - lbl.Width, y - lbl.Height - 2));
        }

        // 정상 랩끼리 잇는 얇은 선
        var blue = Ui.Br("Blue");
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            bool started = false;
            for (int i = 0; i < _laps.Count; i++)
            {
                if (!_laps[i].IsClean) continue;
                var p = new Point(X(i), Y(_laps[i].LapTimeMs));
                if (!started) { g.BeginFigure(p, false, false); started = true; }
                else g.LineTo(p, true, true);
            }
        }
        path.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x4C, 0x9A, 0xFF)), 1.5), path);

        // 점: 유효 = 채움, 무효·피트 = 빈 원. 바탕색 테두리로 겹친 점을 구분한다.
        var ring = new Pen(Ui.Br("PanelBg"), 2);
        var hollow = new Pen(dim, 1.5);
        for (int i = 0; i < _laps.Count; i++)
        {
            var p = new Point(X(i), Y(_laps[i].LapTimeMs));
            double r = i == _hover ? 6 : 4.5;
            if (_laps[i].IsClean) dc.DrawEllipse(blue, ring, p, r, r);
            else dc.DrawEllipse(Ui.Br("PanelBg"), hollow, p, r - 0.5, r - 0.5);
        }

        if (_hover >= 0) DrawTip(dc, _laps[_hover], new Point(X(_hover), Y(_laps[_hover].LapTimeMs)), w);
    }

    private void DrawTip(DrawingContext dc, LapRow l, Point at, double w)
    {
        var ink = Ui.Br("Ink"); var muted = Ui.Br("Muted");
        var lines = new List<FormattedText>
        {
            Text(Format.Lap(l.LapTimeMs), 14, l.IsValid ? ink : Ui.Br("Invalid"), mono: true),
            Text($"{l.RecordedAt:yyyy-MM-dd HH:mm} · 랩 {l.LapNumber}", 12, muted),
            Text($"{Format.Session(l.SessionType)} · {Views.DriveView.StatusText(l)}", 12, muted),
        };
        if (l.S1 != null) lines.Add(Text($"{Format.Lap(l.S1)}  {Format.Lap(l.S2)}  {Format.Lap(l.S3)}", 11, muted, mono: true));
        double tw = lines.Max(t => t.Width) + 20, th = lines.Sum(t => t.Height) + 16 + (lines.Count - 1) * 2;
        double x = at.X + 12 + tw > w ? at.X - 12 - tw : at.X + 12;
        double y = Math.Clamp(at.Y - th / 2, 0, Math.Max(0, ActualHeight - th));
        dc.DrawRoundedRectangle(Ui.Br("InnerBg"), new Pen(Ui.Br("InputLine"), 1), new Rect(x, y, tw, th), 6, 6);
        double cy = y + 8;
        foreach (var t in lines) { dc.DrawText(t, new Point(x + 10, cy)); cy += t.Height + 2; }
    }
}
