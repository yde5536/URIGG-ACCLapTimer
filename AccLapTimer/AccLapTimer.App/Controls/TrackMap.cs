using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AccLapTimer.Core;

namespace AccLapTimer.App.Controls;

/// <summary>
/// 트랙 도미넌스 지도. 랩 A가 달린 길을 미니 섹터로 나눠, 그 구간에서 더 빨랐던 랩의 색으로 칠한다.
/// 마우스를 올리면 그 구간의 두 랩 속도와 시간 차이를 보여 준다.
/// </summary>
public sealed class TrackMap : FrameworkElement
{
    private LapTrace? _a, _b;
    private DominanceResult? _dom;
    private int[] _sectorIdx = [];
    private IReadOnlyList<Corner> _corners = [];
    private int _hover = -1;
    private double _scale, _ox, _oy;
    private Point[] _pts = [];

    public Brush ABrush { get; set; } = Brushes.DodgerBlue;
    public Brush BBrush { get; set; } = Brushes.Orange;

    /// <summary>ACC 서킷 이름(monza 등). 지도 왼쪽 위 머리글(서킷 이름 · 정식 명칭 · 나라·길이·코너 수)에 쓴다.</summary>
    public string TrackId { get; set; } = "";

    // 확대·이동: 화면 점 = 기본 배치 점 × _zoom + _off
    private double _zoom = 1;
    private Vector _off;
    private Point? _dragFrom;
    private Vector _dragStartOff;
    private const double MaxZoom = 10;

    public TrackMap()
    {
        Height = 480;
        ClipToBounds = true;
        MouseWheel += OnWheel;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { ResetZoom(); return; }
            if (_zoom <= 1) return;
            _dragFrom = e.GetPosition(this); _dragStartOff = _off;
            CaptureMouse(); Cursor = System.Windows.Input.Cursors.SizeAll;
        };
        MouseLeftButtonUp += (_, _) => { if (_dragFrom != null) { _dragFrom = null; ReleaseMouseCapture(); Cursor = null; } };
        MouseMove += (_, e) =>
        {
            if (_dragFrom is Point from) { _off = _dragStartOff + (e.GetPosition(this) - from); InvalidateVisual(); return; }
            Hover(e.GetPosition(this));
        };
        MouseLeave += (_, _) => { _hover = -1; InvalidateVisual(); HoverChanged?.Invoke(-1); };
        SizeChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>마우스를 올린 주행 기록 칸이 바뀔 때 (-1 = 벗어남). 그래프와 함께 움직이게 할 때 쓴다.</summary>
    public event Action<int>? HoverChanged;

    /// <summary>다른 곳(그래프)에서 가리킨 칸을 지도에 표시한다.</summary>
    public void ShowAt(int idx)
    {
        idx = idx < 0 || idx >= _pts.Length ? -1 : idx;
        if (idx != _hover) { _hover = idx; InvalidateVisual(); }
    }

    /// <summary>sectorIdx: 섹터 경계가 있는 주행 기록 칸 번호 (S2·S3 시작점).</summary>
    public void Set(LapTrace? a, LapTrace? b, DominanceResult? dom, int[] sectorIdx, IReadOnlyList<Corner>? corners = null)
    {
        _a = a; _b = b; _dom = dom; _sectorIdx = sectorIdx; _corners = corners ?? []; _hover = -1;
        _zoom = 1; _off = default;
        InvalidateVisual();
    }

    private void ResetZoom()
    {
        _zoom = 1; _off = default;
        InvalidateVisual();
    }

    /// <summary>휠: 마우스가 가리킨 곳을 중심으로 확대·축소. 원래 크기에서 더 줄이려 하면 페이지가 스크롤되게 넘긴다.</summary>
    private void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (_pts.Length == 0) return;
        double next = Math.Clamp(_zoom * (e.Delta > 0 ? 1.25 : 0.8), 1, MaxZoom);
        if (Math.Abs(next - _zoom) < 1e-9) return;
        var m = e.GetPosition(this);
        _off = (Vector)m - ((Vector)m - _off) * (next / _zoom);
        _zoom = next;
        if (_zoom <= 1.0001) { _zoom = 1; _off = default; }
        e.Handled = true;
        InvalidateVisual();
    }

    private bool HasShape => _a != null && _a.X.Max() - _a.X.Min() + (_a.Z.Max() - _a.Z.Min()) > 1;

    private void Layout()
    {
        var a = _a!;
        float minX = a.X.Min(), maxX = a.X.Max(), minZ = a.Z.Min(), maxZ = a.Z.Max();
        const double pad = 28;
        double w = Math.Max(10, ActualWidth - pad * 2), h = Math.Max(10, ActualHeight - pad * 2);
        _scale = Math.Min(w / Math.Max(1, maxX - minX), h / Math.Max(1, maxZ - minZ));
        // 가운데 정렬, 북쪽이 위 (지도처럼 항상 고정).
        // ACC 좌표는 +X = 동쪽, +Z = 남쪽: 몬차 실제 위치(OpenStreetMap)와 맞춰 확인
        // (파라볼리카가 남서쪽, 메인 직선은 거의 정북으로 달림 → 주행 기록의 직선 방향과 3° 안에서 일치).
        _ox = pad + (w - (maxX - minX) * _scale) / 2 - minX * _scale;
        _oy = pad + (h - (maxZ - minZ) * _scale) / 2 - minZ * _scale;
        _pts = new Point[a.Points];
        for (int i = 0; i < a.Points; i++) _pts[i] = new Point(_ox + a.X[i] * _scale, _oy + a.Z[i] * _scale);

        // 머리글과 겹치면 길을 오른쪽으로 민다 (오른쪽 여백이 허락하는 만큼)
        var head = HeaderRect();
        if (head.IsEmpty) { ApplyZoom(); return; }
        double left = _pts.Min(p => p.X), right = _pts.Max(p => p.X);
        bool overlaps = _pts.Any(p => p.Y < head.Bottom + 10 && p.X < head.Right + 24);
        if (!overlaps) { ApplyZoom(); return; }
        double shift = Math.Min(head.Right + 24 - left, ActualWidth - pad - right);
        if (shift > 0)
        {
            _ox += shift;
            for (int i = 0; i < _pts.Length; i++) _pts[i].X += shift;
        }
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (_zoom == 1 && _off == default) return;
        for (int i = 0; i < _pts.Length; i++) _pts[i] = new Point(_pts[i].X * _zoom + _off.X, _pts[i].Y * _zoom + _off.Y);
    }

    private (FormattedText Name, FormattedText Official, FormattedText Facts)? Header()
    {
        if (_a == null || TrackId.Length == 0) return null;
        var info = Format.Circuit(TrackId);
        double km = Corners.LengthM(_a) / 1000;
        var facts = new List<string>();
        if (info is var (_, country)) facts.Add(country);
        if (km > 0.5) facts.Add($"{km:0.00} km");
        if (_corners.Count > 0) facts.Add($"코너 {_corners.Count}");
        return (Text(Format.Track(TrackId), 30, Ui.Br("Ink"), bold: true),
                Text(info?.Official ?? "", 13, Ui.Br("Muted")),
                Text(string.Join("  ·  ", facts), 12, Ui.Br("Dim")));
    }

    private Rect HeaderRect()
    {
        if (Header() is not var (n, o, f)) return Rect.Empty;
        return new Rect(0, 0, Math.Max(n.Width, Math.Max(o.Width, f.Width)), n.Height + 2 + o.Height + 10 + f.Height);
    }

    /// <summary>
    /// 머리글: 큰 서킷 이름, 그 아래 정식 명칭, 짧은 선, 나라 · 길이(주행 기록으로 잰 값) · 코너 수.
    /// 확대하면 길이 그 아래로 지나갈 수 있어, 길 위에 그리고 바탕색 테두리를 둘러 읽히게 한다.
    /// </summary>
    private void DrawHeader(DrawingContext dc)
    {
        if (Header() is not var (n, o, f)) return;
        var halo = new Pen(Ui.Br("PanelBg"), 4) { LineJoin = PenLineJoin.Round };
        void Put(FormattedText t, Point at, string ink)
        {
            var g = t.BuildGeometry(at);
            dc.DrawGeometry(null, halo, g);
            dc.DrawGeometry(Ui.Br(ink), null, g);
        }
        Put(n, new Point(0, 0), "Ink");
        double y = n.Height + 2;
        if (o.Width > 0) { Put(o, new Point(1, y), "Muted"); y += o.Height; }
        y += 6;
        dc.DrawRectangle(ABrush, null, new Rect(1, y, 22, 2));
        Put(f, new Point(1, y + 6), "Dim");
    }

    /// <summary>오른쪽 위 나침반: 지도는 항상 북쪽이 위라 바늘도 고정 (빨간 쪽 = 북).</summary>
    private void DrawCompass(DrawingContext dc)
    {
        const double r = 22;
        var c = new Point(ActualWidth - r - 6, r + 18);
        dc.DrawEllipse(Ui.Br("PanelBg"), new Pen(Ui.Br("Line"), 1.5), c, r, r);
        StreamGeometry Needle(double dir)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(c.X, c.Y + dir * (r - 7)), true, true);
                s.LineTo(new Point(c.X - 5, c.Y), true, true);
                s.LineTo(new Point(c.X + 5, c.Y), true, true);
            }
            g.Freeze();
            return g;
        }
        dc.DrawGeometry(Ui.Br("Invalid"), null, Needle(-1));
        dc.DrawGeometry(Ui.Br("Dim"), null, Needle(1));
        var n = Text("N", 11, Ui.Br("Ink"), bold: true);
        dc.DrawText(n, new Point(c.X - n.Width / 2, c.Y - r - n.Height - 1));
    }

    /// <summary>오른쪽 아래 조작 안내 (확대 중이면 배율도).</summary>
    private void DrawZoomHint(DrawingContext dc)
    {
        var t = Text((_zoom > 1 ? $"×{_zoom:0.0}   ·   " : "") + "휠: 확대 · 끌기: 이동 · 두 번 클릭: 원래 크기", 11, Ui.Br("Dim"));
        dc.DrawText(t, new Point(ActualWidth - t.Width - 2, ActualHeight - t.Height - 2));
    }

    private Corner? CornerAt(int idx) => _corners.FirstOrDefault(c => idx >= c.Start - 5 && idx <= c.End + 5);

    private int MiniAt(int idx)
    {
        if (_dom == null) return -1;
        for (int k = 0; k < _dom.MiniSectors; k++)
            if (idx < _dom.Boundaries[k + 1]) return k;
        return _dom.MiniSectors - 1;
    }

    private void Hover(Point p)
    {
        if (_pts.Length == 0) return;
        int best = -1; double bd = 20 * 20;
        for (int i = 0; i < _pts.Length; i++)
        {
            double dx = _pts[i].X - p.X, dy = _pts[i].Y - p.Y, d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = i; }
        }
        if (best != _hover) { _hover = best; InvalidateVisual(); HoverChanged?.Invoke(best); }
    }

    private static FormattedText Text(string s, double size, Brush b, bool mono = false, bool bold = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(mono ? Ui.Mono : new FontFamily("Segoe UI, Malgun Gothic"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, b, 1.0);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_a == null || _dom == null || !HasShape)
        {
            var t = Text(_a == null ? "주행 기록이 있는 랩 두 개를 고르세요." : "이 랩에는 위치 좌표가 없어 지도를 그릴 수 없습니다.", 13, Ui.Br("Dim"));
            dc.DrawText(t, new Point((ActualWidth - t.Width) / 2, (ActualHeight - t.Height) / 2));
            _pts = [];
            return;
        }
        Layout();

        // 바탕 길 (조금 두껍게) 위에 구간별 색
        dc.DrawGeometry(null, new Pen(Ui.Br("Line"), 12) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Poly(0, _pts.Length - 1));
        var penA = new Pen(ABrush, 6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        var penB = new Pen(BBrush, 6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        penA.Freeze(); penB.Freeze();
        for (int k = 0; k < _dom.MiniSectors; k++)
        {
            int s = _dom.Boundaries[k], e = Math.Min(_pts.Length - 1, _dom.Boundaries[k + 1]);
            if (e <= s) continue;
            dc.DrawGeometry(null, _dom.AFaster[k] ? penA : penB, Poly(s, e));
        }

        // 섹터 경계: 길을 가로지르는 회색 막대 + 바깥 끝에 "S2"·"S3"
        var ink = Ui.Br("Ink");
        for (int i = 0; i < _sectorIdx.Length; i++)
        {
            var (p, n) = Across(_sectorIdx[i]);
            Bar(dc, p, n * 11, Ui.Br("Muted"));
            var t = Text($"S{i + 2}", 11, Ui.Br("Muted"));
            var lp = p + n * 22;
            dc.DrawText(t, new Point(lp.X - t.Width / 2, lp.Y - t.Height / 2));
        }

        DrawCorners(dc);

        // 출발·결승선: 진행 방향에 수직인 흰 막대 (섹터 막대보다 길고 밝게)
        var (p0, n0) = Across(0);
        Bar(dc, p0, n0 * 13, ink);
        DrawStartArrow(dc, ink);

        DrawHeader(dc);
        DrawCompass(dc);
        DrawZoomHint(dc);
        if (_hover >= 0) DrawTip(dc, _hover);
    }

    /// <summary>
    /// 코너 번호: 가장 느렸던 지점 가까이에 작은 원으로 표시한다.
    /// 바깥쪽(앞뒤 지점을 이은 선의 가운데에서 멀어지는 방향)부터 둘레로 돌아가며 자리를 찾고,
    /// 길이나 다른 번호와 겹치지 않는 가장 가까운 자리를 쓴다. 멀어졌으면 가는 선으로 이어 준다.
    /// </summary>
    private void DrawCorners(DrawingContext dc)
    {
        // 섹터 표시(원과 "S2" 글자 자리)와도 겹치지 않게 미리 넣어 둔다
        var placed = new List<Point>();
        foreach (int si in _sectorIdx)
        {
            var (sp, sn) = Across(si);
            placed.Add(sp + sn * 11); placed.Add(sp - sn * 11); placed.Add(sp + sn * 22);
        }
        var (s0, n0) = Across(0);
        placed.Add(s0 + n0 * 13); placed.Add(s0 - n0 * 13);
        var (ac, _) = StartArrow(); placed.Add(ac);
        var ink = Ui.Br("Ink");
        var halo = new Pen(Ui.Br("PanelBg"), 3.5) { LineJoin = PenLineJoin.Round };
        var leader = new Pen(Ui.Br("Dim"), 1);
        int last = _pts.Length - 1;
        // 중요한 코너(속도가 많이 떨어지는 곳)부터 자리를 잡는다. 자리가 없으면 그 번호는 숨긴다:
        // 코너가 많은 서킷은 확대하면 숨은 번호가 나타나고, 마우스를 올리면 어느 코너든 번호가 보인다.
        foreach (var c in _corners.OrderByDescending(Priority))
        {
            var apex = _pts[c.Apex];
            var before = _pts[Math.Max(0, c.Apex - 10)]; var after = _pts[Math.Min(last, c.Apex + 10)];
            var outward = apex - new Point((before.X + after.X) / 2, (before.Y + after.Y) / 2);
            if (outward.Length < 0.5) { var d = after - before; outward = new Vector(-d.Y, d.X); }
            if (outward.Length < 1e-6) continue;
            outward.Normalize();

            Point? pos = null;
            foreach (double dist in new[] { 18.0, 26, 34, 44 })
            {
                foreach (double deg in new[] { 0.0, 30, -30, 60, -60, 90, -90, 120, -120, 150, -150, 180 })
                {
                    double r = deg * Math.PI / 180;
                    var dir = new Vector(outward.X * Math.Cos(r) - outward.Y * Math.Sin(r), outward.X * Math.Sin(r) + outward.Y * Math.Cos(r));
                    var cand = apex + dir * dist;
                    if (placed.Any(p => (p - cand).Length < 21)) continue;
                    if (NearTrack(cand, 14)) continue;
                    pos = cand;
                    break;
                }
                if (pos != null) break;
            }
            if (pos is not Point at) continue;
            placed.Add(at);
            if ((at - apex).Length > 26) dc.DrawLine(leader, apex + (at - apex) / (at - apex).Length * 6, at - (at - apex) / (at - apex).Length * 9);
            // 숫자만: 바탕색 테두리를 둘러 길이나 배경 위에서도 읽히게
            var t = Text(c.Number.ToString(), 12.5, ink, bold: true);
            var geo = t.BuildGeometry(new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
            dc.DrawGeometry(null, halo, geo);
            dc.DrawGeometry(ink, null, geo);
        }
    }

    /// <summary>코너 앞 최고 속도 − 코너 최저 속도 (km/h). 같으면 많이 꺾이는 코너가 먼저.</summary>
    private double Priority(Corner c)
    {
        var s = _a!.Speed;
        int from = Math.Max(0, c.Start - 40);
        float top = 0;
        for (int i = from; i <= c.Apex; i++) top = Math.Max(top, s[i]);
        return top - s[c.Apex] + c.AngleDeg * 0.01;
    }

    private bool NearTrack(Point p, double minDist)
    {
        double m2 = minDist * minDist;
        foreach (var q in _pts)
        {
            double dx = q.X - p.X, dy = q.Y - p.Y;
            if (dx * dx + dy * dy < m2) return true;
        }
        return false;
    }

    /// <summary>칸 i의 위치와, 진행 방향에 수직인 단위 벡터.</summary>
    private (Point P, Vector N) Across(int i)
    {
        i = Math.Clamp(i, 0, _pts.Length - 1);
        var d = _pts[Math.Min(_pts.Length - 1, i + 4)] - _pts[Math.Max(0, i - 4)];
        if (d.Length < 1e-6) d = new Vector(1, 0);
        d.Normalize();
        return (_pts[i], new Vector(-d.Y, d.X));
    }

    /// <summary>출발선 옆 화살표 자리: 길에서 더 떨어진 쪽, 진행 방향 단위 벡터.</summary>
    private (Point C, Vector D) StartArrow()
    {
        var (p, n) = Across(0);
        var d = new Vector(n.Y, -n.X);
        Point a = p + n * 28, b = p - n * 28;
        double da = _pts.Min(q => (q - a).LengthSquared), db = _pts.Min(q => (q - b).LengthSquared);
        return (da >= db ? a : b, d);
    }

    private void DrawStartArrow(DrawingContext dc, Brush ink)
    {
        var (c, d) = StartArrow();
        var side = new Vector(-d.Y, d.X);
        Point tail = c - d * 13, tip = c + d * 13, baseP = tip - d * 9;
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(baseP + side * 6.5, true, true);
            g.LineTo(baseP - side * 6.5, true, true);
        }
        head.Freeze();
        var halo = new Pen(Ui.Br("PanelBg"), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawLine(halo, tail, baseP);
        dc.DrawGeometry(null, halo, head);
        dc.DrawLine(new Pen(ink, 2.5) { StartLineCap = PenLineCap.Round }, tail, baseP + d);
        dc.DrawGeometry(ink, null, head);
    }

    private static void Bar(DrawingContext dc, Point p, Vector half, Brush brush)
    {
        dc.DrawLine(new Pen(Ui.Br("PanelBg"), 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, p - half, p + half);
        dc.DrawLine(new Pen(brush, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, p - half, p + half);
    }

    private StreamGeometry Poly(int from, int to)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(_pts[from], false, false);
            for (int i = from + 1; i <= to; i++) c.LineTo(_pts[i], true, true);
        }
        g.Freeze();
        return g;
    }

    private void DrawTip(DrawingContext dc, int idx)
    {
        var p = _pts[idx];
        int k = MiniAt(idx);
        dc.DrawEllipse(Ui.Br("Ink"), new Pen(Ui.Br("PanelBg"), 2), p, 5, 5);
        float d = _dom!.DeltaMs[k];
        var muted = Ui.Br("Muted");
        var lines = new[]
        {
            Text(CornerAt(idx) is Corner c ? $"코너 {c.Number} · 구간 {k + 1} / {_dom.MiniSectors}" : $"구간 {k + 1} / {_dom.MiniSectors} · 진행 {idx * 100.0 / _pts.Length:0}%", 12, muted),
            Text($"랩 A  {_a!.Speed[idx],5:0} km/h", 13, ABrush, mono: true),
            Text($"랩 B  {_b!.Speed[idx],5:0} km/h", 13, BBrush, mono: true),
            Text(Math.Abs(d) < 0.5 ? "이 구간 차이 없음" : $"이 구간 {(d < 0 ? "랩 A" : "랩 B")}가 {Math.Abs(d) / 1000:0.000}초 빠름", 12, Ui.Br("Ink")),
        };
        double tw = lines.Max(t => t.Width) + 20, th = lines.Sum(t => t.Height) + 16 + 6;
        double x = p.X + 14 + tw > ActualWidth ? p.X - 14 - tw : p.X + 14;
        double y = Math.Clamp(p.Y - th / 2, 0, Math.Max(0, ActualHeight - th));
        dc.DrawRoundedRectangle(Ui.Br("InnerBg"), new Pen(Ui.Br("InputLine"), 1), new Rect(x, y, tw, th), 6, 6);
        double cy = y + 8;
        foreach (var t in lines) { dc.DrawText(t, new Point(x + 10, cy)); cy += t.Height + 2; }
    }
}
