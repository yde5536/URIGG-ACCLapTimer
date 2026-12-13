using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AccLapTimer.Core;

namespace AccLapTimer.App.Controls;

/// <summary>
/// 두 랩의 주행 데이터 그래프. 가로 = 트랙 위 거리, 세로로 네 칸:
///   속도 · 시간 차이(누적, 아래로 갈수록 랩 A가 앞섬) · 스로틀 · 브레이크.
/// 위에 코너 번호, 섹터 경계는 점선. 마우스를 올리면 그 지점 값을 보여 주고 지도에도 같은 곳을 표시한다.
/// </summary>
public sealed class TelemetryChart : FrameworkElement
{
    private LapTrace? _a, _b;
    private int[] _sectorIdx = [];
    private IReadOnlyList<Corner> _corners = [];
    private double _lengthM;
    private int _hover = -1;
    private Rect _plot;

    private const double PadL = 56, PadR = 16, PadT = 38, PadB = 26, Gap = 26;
    private static readonly (string Title, double Height)[] Lanes = [("속도 km/h", 170), ("시간 차이 (A − B)", 96), ("스로틀 %", 62), ("브레이크 %", 62)];

    public Brush ABrush { get; set; } = Brushes.DodgerBlue;
    public Brush BBrush { get; set; } = Brushes.Orange;

    /// <summary>마우스를 올린 칸이 바뀔 때 (-1 = 벗어남).</summary>
    public event Action<int>? HoverChanged;

    public TelemetryChart()
    {
        Height = PadT + Lanes.Sum(l => l.Height) + Gap * (Lanes.Length - 1) + PadB;
        MouseMove += (_, e) => Hover(e.GetPosition(this).X);
        MouseLeave += (_, _) => { _hover = -1; InvalidateVisual(); HoverChanged?.Invoke(-1); };
        SizeChanged += (_, _) => InvalidateVisual();
    }

    public void Set(LapTrace? a, LapTrace? b, int[] sectorIdx, IReadOnlyList<Corner> corners)
    {
        _a = a; _b = b; _sectorIdx = sectorIdx; _corners = corners; _hover = -1;
        _lengthM = a != null ? Corners.LengthM(a) : 0;
        InvalidateVisual();
    }

    /// <summary>다른 곳(지도)에서 가리킨 칸을 표시한다.</summary>
    public void ShowAt(int idx)
    {
        if (_a == null) return;
        idx = idx < 0 || idx >= _a.Points ? -1 : idx;
        if (idx != _hover) { _hover = idx; InvalidateVisual(); }
    }

    private int N => _a?.Points ?? 0;
    private double X(int i) => _plot.Left + _plot.Width * i / Math.Max(1, N - 1);

    private void Hover(double x)
    {
        if (_a == null || _plot.Width <= 0) return;
        int idx = x < _plot.Left - 4 || x > _plot.Right + 4 ? -1
            : (int)Math.Round(Math.Clamp((x - _plot.Left) / _plot.Width, 0, 1) * (N - 1));
        if (idx != _hover) { _hover = idx; InvalidateVisual(); HoverChanged?.Invoke(idx); }
    }

    private static FormattedText Text(string s, double size, Brush b, bool mono = false, bool bold = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(mono ? Ui.Mono : new FontFamily("Segoe UI, Malgun Gothic"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, b, 1.0);

    /// <summary>칸 k의 세로 범위.</summary>
    private Rect Lane(int k)
    {
        double top = _plot.Top;
        for (int i = 0; i < k; i++) top += Lanes[i].Height + Gap;
        return new Rect(_plot.Left, top, _plot.Width, Lanes[k].Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        _plot = new Rect(PadL, PadT, Math.Max(10, w - PadL - PadR), Math.Max(10, h - PadT - PadB));
        var line = Ui.Br("Line"); var dim = Ui.Br("Dim"); var muted = Ui.Br("Muted");
        if (_a == null || _b == null || _a.Points != _b.Points)
        {
            var t = Text("주행 기록이 있는 랩 두 개를 고르세요.", 13, dim);
            dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
            return;
        }
        var a = _a; var b = _b; int n = N;
        var grid = new Pen(line, 1);
        var dash = new Pen(dim, 1) { DashStyle = new DashStyle([3, 3], 0) };

        // 1. 속도
        var speed = Lane(0);
        double sMax = Math.Ceiling(Math.Max(a.Speed.Max(), b.Speed.Max()) / 50) * 50;
        double sMin = Math.Floor(Math.Min(a.Speed.Min(), b.Speed.Min()) / 50) * 50;
        if (sMax - sMin < 50) sMax = sMin + 50;
        double sStep = sMax - sMin > 200 ? 100 : 50;
        for (double v = sMin; v <= sMax + 0.1; v += sStep) Tick(dc, speed, (v - sMin) / (sMax - sMin), $"{v:0}", grid, dim);
        Series(dc, speed, a.Speed, sMin, sMax, ABrush);
        Series(dc, speed, b.Speed, sMin, sMax, BBrush);

        // 2. 시간 차이 (누적): 0 위 = 랩 A가 뒤짐(주황), 아래 = 앞섬(파랑)
        var diff = Lane(1);
        var d = new float[n];
        for (int i = 0; i < n; i++) d[i] = a.Time[i] - b.Time[i];
        double dMax = Math.Max(100, Math.Ceiling(d.Max(v => Math.Abs(v)) / 100) * 100);
        Tick(dc, diff, 0, $"−{dMax / 1000:0.0}", grid, dim);
        Tick(dc, diff, 0.5, "0", new Pen(muted, 1), dim);
        Tick(dc, diff, 1, $"+{dMax / 1000:0.0}", grid, dim);
        DeltaSeries(dc, diff, d, dMax);

        // 3·4. 스로틀·브레이크
        for (int k = 2; k <= 3; k++)
        {
            var lane = Lane(k);
            Tick(dc, lane, 0, "0", grid, dim);
            Tick(dc, lane, 1, "100", grid, dim);
            var (va, vb) = k == 2 ? (a.Gas, b.Gas) : (a.Brake, b.Brake);
            Series(dc, lane, va, 0, 1, ABrush);
            Series(dc, lane, vb, 0, 1, BBrush);
        }

        // 칸 제목 (그래프 왼쪽 위, 바탕색을 깔아 선 위에서도 읽히게)
        for (int k = 0; k < Lanes.Length; k++)
        {
            var r = Lane(k);
            var t = Text(Lanes[k].Title, 11, muted);
            dc.DrawRectangle(Ui.Br("PanelBg"), null, new Rect(r.Left + 4, r.Top + 2, t.Width + 8, t.Height));
            dc.DrawText(t, new Point(r.Left + 8, r.Top + 2));
        }
        var hint = Text("아래 = 랩 A가 앞섬", 11, dim);
        dc.DrawText(hint, new Point(diff.Right - hint.Width - 4, diff.Bottom - hint.Height - 2));

        // 섹터 경계 점선 + 코너 번호
        var lastLane = Lane(Lanes.Length - 1);
        // 섹터 이름은 점선 아래쪽 끝(거리 눈금 줄)에, 코너 번호는 위에 두 줄로 (가까운 코너는 아랫줄로 내린다)
        for (int i = 0; i < _sectorIdx.Length; i++)
        {
            double x = Math.Round(X(_sectorIdx[i])) + 0.5;
            dc.DrawLine(dash, new Point(x, _plot.Top - 2), new Point(x, lastLane.Bottom));
            var t = Text($"S{i + 2}", 11, muted);
            dc.DrawRectangle(Ui.Br("PanelBg"), null, new Rect(x + 2, speed.Top + 1, t.Width + 4, t.Height));
            dc.DrawText(t, new Point(x + 4, speed.Top + 1));
        }
        double[] rowRight = [double.NegativeInfinity, double.NegativeInfinity];
        foreach (var c in _corners)
        {
            double x = X(c.Apex);
            var t = Text(c.Number.ToString(), 11.5, Ui.Br("Ink"), bold: true);
            int row = x - t.Width / 2 >= rowRight[0] + 4 ? 0 : x - t.Width / 2 >= rowRight[1] + 4 ? 1 : -1;
            if (row < 0) continue;
            double y = row == 0 ? _plot.Top - 34 : _plot.Top - 19;
            dc.DrawText(t, new Point(x - t.Width / 2, y));
            rowRight[row] = x + t.Width / 2;
            dc.DrawLine(new Pen(line, 1), new Point(x, y + t.Height + 1), new Point(x, speed.Top));
        }

        // 아래 거리 눈금
        if (_lengthM > 100)
        {
            double stepM = _lengthM > 4000 ? 1000 : 500;
            for (double m = 0; m <= _lengthM; m += stepM)
            {
                double x = _plot.Left + _plot.Width * m / _lengthM;
                var t = Text(m == 0 ? "0" : $"{m / 1000:0.#} km", 11, dim);
                dc.DrawText(t, new Point(Math.Min(x - t.Width / 2, _plot.Right - t.Width), lastLane.Bottom + 6));
            }
        }

        if (_hover >= 0) DrawHover(dc, _hover, d);
    }

    private void Tick(DrawingContext dc, Rect lane, double frac, string label, Pen pen, Brush ink)
    {
        double y = Math.Round(lane.Bottom - lane.Height * frac) + 0.5;
        dc.DrawLine(pen, new Point(lane.Left, y), new Point(lane.Right, y));
        var t = Text(label, 11, ink, mono: true);
        dc.DrawText(t, new Point(lane.Left - t.Width - 8, y - t.Height / 2));
    }

    private void Series(DrawingContext dc, Rect lane, float[] v, double min, double max, Brush brush)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            for (int i = 0; i < v.Length; i++)
            {
                var p = new Point(X(i), lane.Bottom - lane.Height * Math.Clamp((v[i] - min) / (max - min), 0, 1));
                if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
            }
        }
        g.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round }, g);
    }

    /// <summary>누적 시간 차이: 0보다 아래(랩 A 앞섬)는 파랑, 위는 주황. 0 선까지 옅게 채운다.</summary>
    private void DeltaSeries(DrawingContext dc, Rect lane, float[] d, double max)
    {
        double Y(float v) => lane.Top + lane.Height * (0.5 - Math.Clamp(v / max, -1, 1) / 2);
        double zero = lane.Top + lane.Height / 2;
        int i = 0;
        while (i < d.Length)
        {
            bool ahead = d[i] <= 0;
            int j = i;
            while (j + 1 < d.Length && (d[j + 1] <= 0) == ahead) j++;
            var brush = ahead ? ABrush : BBrush;
            var fill = new StreamGeometry();
            var stroke = new StreamGeometry();
            using (var f = fill.Open())
            using (var s = stroke.Open())
            {
                int end = Math.Min(d.Length - 1, j + 1);     // 다음 조각과 이어지게 한 칸 더
                f.BeginFigure(new Point(X(i), zero), true, true);
                for (int k = i; k <= end; k++) f.LineTo(new Point(X(k), Y(d[k])), true, false);
                f.LineTo(new Point(X(end), zero), true, false);
                s.BeginFigure(new Point(X(i), Y(d[i])), false, false);
                for (int k = i + 1; k <= end; k++) s.LineTo(new Point(X(k), Y(d[k])), true, true);
            }
            fill.Freeze(); stroke.Freeze();
            var c = ((SolidColorBrush)brush).Color;
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B)), null, fill);
            dc.DrawGeometry(null, new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round }, stroke);
            i = j + 1;
        }
    }

    private void DrawHover(DrawingContext dc, int idx, float[] d)
    {
        var a = _a!; var b = _b!;
        double x = Math.Round(X(idx)) + 0.5;
        var last = Lane(Lanes.Length - 1);
        dc.DrawLine(new Pen(Ui.Br("Muted"), 1), new Point(x, _plot.Top), new Point(x, last.Bottom));

        var corner = _corners.FirstOrDefault(c => idx >= c.Start - 5 && idx <= c.End + 5);
        string where = (_lengthM > 0 ? $"{_lengthM * idx / N:0} m" : $"{idx * 100.0 / N:0}%") + (corner != null ? $" · 코너 {corner.Number}" : "");
        float dd = d[idx];
        var ink = Ui.Br("Ink"); var muted = Ui.Br("Muted");

        // 표 모양: [이름] [속도] [스로틀] [브레이크], 숫자는 칸 오른쪽에 맞춘다
        double[] right = [0, 92, 150, 216];        // 이름 칸 다음 각 칸의 오른쪽 끝 (상자 안 x)
        FormattedText[][] rows =
        [
            [Text("", 11, muted), Text("속도", 11, muted), Text("스로틀", 11, muted), Text("브레이크", 11, muted)],
            [Text("랩 A", 12.5, ABrush), Text($"{a.Speed[idx]:0}", 12.5, ABrush, mono: true), Text($"{a.Gas[idx] * 100:0}%", 12.5, ABrush, mono: true), Text($"{a.Brake[idx] * 100:0}%", 12.5, ABrush, mono: true)],
            [Text("랩 B", 12.5, BBrush), Text($"{b.Speed[idx]:0}", 12.5, BBrush, mono: true), Text($"{b.Gas[idx] * 100:0}%", 12.5, BBrush, mono: true), Text($"{b.Brake[idx] * 100:0}%", 12.5, BBrush, mono: true)],
        ];
        var head = Text(where, 12, muted);
        var foot = Text(Math.Abs(dd) < 1 ? "여기까지 차이 없음" : $"여기까지 {(dd < 0 ? "랩 A" : "랩 B")}가 {Math.Abs(dd) / 1000:0.000}초 앞섬", 12, ink);
        double rowH = 19;
        double tw = Math.Max(right[^1], Math.Max(head.Width, foot.Width)) + 22;
        double th = 8 + head.Height + 6 + rowH * rows.Length + 4 + foot.Height + 8;
        double bx = x + 12 + tw > _plot.Right ? x - 12 - tw : x + 12;
        double by = _plot.Top + 6;
        dc.DrawRoundedRectangle(Ui.Br("InnerBg"), new Pen(Ui.Br("InputLine"), 1), new Rect(bx, by, tw, th), 6, 6);
        double cy = by + 8;
        dc.DrawText(head, new Point(bx + 11, cy));
        cy += head.Height + 6;
        foreach (var row in rows)
        {
            dc.DrawText(row[0], new Point(bx + 11, cy + (rowH - row[0].Height) / 2));
            for (int k = 1; k < row.Length; k++)
                dc.DrawText(row[k], new Point(bx + 11 + right[k] - row[k].Width, cy + (rowH - row[k].Height) / 2));
            cy += rowH;
        }
        dc.DrawText(foot, new Point(bx + 11, cy + 4));
    }
}
