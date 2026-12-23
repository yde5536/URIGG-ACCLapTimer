using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>8×8 그림 한 장 (RGB, 왼쪽 위부터 오른쪽으로). Label = 지금 보여 주는 것.</summary>
public sealed class LedImage
{
    public const int Size = 8;
    public readonly byte[] Rgb = new byte[Size * Size * 3];
    public string Label = "";

    public void Set(int x, int y, (byte R, byte G, byte B) c)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size) return;
        int i = (y * Size + x) * 3;
        (Rgb[i], Rgb[i + 1], Rgb[i + 2]) = c;
    }

    public (byte R, byte G, byte B) At(int x, int y) { int i = (y * Size + x) * 3; return (Rgb[i], Rgb[i + 1], Rgb[i + 2]); }

    public void Fill((byte, byte, byte) c) { for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) Set(x, y, c); }

    public void Border((byte, byte, byte) c)
    {
        for (int i = 0; i < Size; i++) { Set(i, 0, c); Set(i, Size - 1, c); Set(0, i, c); Set(Size - 1, i, c); }
    }

    /// <summary>글자 그림을 놓는다 ('#' = 켜짐).</summary>
    public void Draw(string[] rows, int x, int y, (byte, byte, byte) c)
    {
        for (int r = 0; r < rows.Length; r++)
            for (int k = 0; k < rows[r].Length; k++)
                if (rows[r][k] == '#') Set(x + k, y + r, c);
    }
}

/// <summary>패널에 그림을 보낼 때의 배치: 패널을 돌려 달았거나 LED가 지그재그로 이어진 것을 맞춘다.</summary>
public static class LedWire
{
    /// <summary>그림 → 패널에 이어진 순서의 RGB 192바이트 (밝기 적용).</summary>
    /// <param name="rotate">시계 방향으로 돌릴 횟수 (0~3, 90도씩)</param>
    /// <param name="zigzag">짝수째 줄이 거꾸로 이어진 패널</param>
    public static byte[] Map(LedImage img, int rotate, bool zigzag, int brightness)
    {
        const int n = LedImage.Size;
        double k = Math.Clamp(brightness, 1, 100) / 100.0;
        var o = new byte[n * n * 3];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                (int px, int py) = (rotate & 3) switch { 1 => (n - 1 - y, x), 2 => (n - 1 - x, n - 1 - y), 3 => (y, n - 1 - x), _ => (x, y) };
                int at = (py * n + (zigzag && py % 2 == 1 ? n - 1 - px : px)) * 3;
                var (r, g, b) = img.At(x, y);
                (o[at], o[at + 1], o[at + 2]) = (Dim(r, k), Dim(g, k), Dim(b, k));
            }
        return o;
    }

    // 어두운 색도 완전히 꺼지지는 않게 1은 남긴다
    private static byte Dim(byte v, double k) => v == 0 ? (byte)0 : (byte)Math.Max(1, Math.Round(v * k));

    /// <summary>시리얼로 보낼 한 장: A5 5A + 192바이트 + 검사합 (firmware/urigg-led와 같은 약속).</summary>
    public static byte[] Packet(byte[] rgb)
    {
        var p = new byte[rgb.Length + 3];
        p[0] = 0xA5; p[1] = 0x5A;
        rgb.CopyTo(p, 2);
        byte sum = 0;
        foreach (var b in rgb) sum += b;
        p[^1] = sum;
        return p;
    }
}

/// <summary>LED 한 장을 정하는 데 쓰는 값.</summary>
public readonly record struct LedInput(LiveState State, AccTelemetry? Tele, TimingView? Timing, DateTime Clock, bool ShowClock);

/// <summary>
/// LED 패널에 무엇을 보여 줄지 정한다. 한 번에 하나만: 나란히 있는 차 > 깃발 > 붙는 차 > 랩 무효 > 피트 리미터 > 연료 부족 > 기어(변속 색).
/// 깃발이 계속 나와 있으면 처음만 크게 보여 주고, 그 뒤에는 테두리로 남겨 안쪽에 옆 차 화살표나 기어를 보여 준다.
/// 전체가 번쩍이는 것은 1초에 두 번을 넘지 않게 한다 (눈부심).
/// </summary>
public sealed class LedPanel
{
    public const double FlagFullSec = 2.5, InvalidSec = 2.5, SectorSec = 2, FuelEverySec = 15, FuelShowSec = 2, StartSec = 15;
    public const double ShiftFrom = 0.88, ShiftSoon = 0.93, ShiftNow = 0.96;   // 최대 rpm 대비 (대시보드 변속 표시와 같은 96%)
    public const float LowFuelLaps = 1.5f;

    private static readonly (byte, byte, byte) White = (255, 255, 255), Red = (255, 0, 0), Green = (0, 255, 40), Yellow = (255, 170, 0),
        Blue = (0, 60, 255), Amber = (255, 90, 0), Purple = (170, 0, 255), Cyan = (0, 200, 220), Black = (0, 0, 0), Gray = (90, 90, 90);

    private readonly Spotter _spotter = new();
    private bool _valid = true, _wasLive;
    private int _lap = -1, _sector = -1, _flag;
    private double _invalidUntil, _sectorUntil, _flagSince;
    private Pace _sectorPace;

    public Side Left => _spotter.Left;
    public Side Right => _spotter.Right;

    /// <param name="now">흐른 시간(초). 움직임과 표시 시간에 쓴다.</param>
    public LedImage Next(LedInput i, double now)
    {
        var img = new LedImage();
        var s = i.State;
        bool live = s.State == GameState.Live && i.Tele != null, pause = s.State == GameState.Pause && i.Tele != null;
        if (!live && !pause)
        {
            _wasLive = false; _spotter.Reset(); _flag = 0; _lap = -1; _invalidUntil = _sectorUntil = 0;
            if (i.ShowClock) DrawClock(img, i.Clock, now);
            return img;
        }
        var t = i.Tele!;
        Watch(s, t, i.Timing, now, live);

        string flag = AccLayout.FlagName(_flag);
        bool fresh = now - _flagSince < FlagFullSec;
        if (flag == "green" && !fresh) flag = "";                 // 상황이 끝났다는 뜻이라 잠깐만
        bool beside = Left != Side.Clear || Right != Side.Clear;
        // 나란히 있는 차는 어떤 깃발보다 먼저 알린다 (깃발은 테두리에 남는다)
        if (flag.Length > 0 && Left != Side.Beside && Right != Side.Beside && (fresh || !Frames(flag)))
            DrawFlag(img, flag, now);
        else
        {
            if (beside) DrawArrows(img, Left, Right, now);
            else if (now < _invalidUntil) DrawInvalid(img);
            else if (t.PitLimiter) DrawPit(img, now);
            else if (LowFuel(s, t) && now % FuelEverySec < FuelShowSec) DrawFuel(img);
            else DrawGear(img, t);
            if (flag.Length > 0) { img.Border(FlagColor(flag)); img.Label = FlagLabel(flag) + " + " + img.Label; }
            else if (!beside && now < _sectorUntil && _sectorPace != Pace.None)
            {
                img.Border(_sectorPace == Pace.Purple ? Purple : _sectorPace == Pace.Green ? Green : Red);
                img.Label = (_sectorPace == Pace.Yellow ? "섹터 느림" : "섹터 빠름") + " + " + img.Label;
            }
        }
        return img;
    }

    /// <summary>달라진 순간을 기억한다: 랩 무효, 섹터 통과, 깃발.</summary>
    private void Watch(LiveState s, AccTelemetry t, TimingView? tv, double now, bool live)
    {
        // 처음 봤을 때 이미 무효인 랩은 알리지 않는다. 피트를 거친 랩도 뺀다 (아웃 랩은 원래 무효로 시작할 수 있다).
        if (_wasLive && _lap == s.LapNumber && _valid && !s.LapValid && !s.PitLap) _invalidUntil = now + InvalidSec;
        _valid = s.LapValid; _lap = s.LapNumber; _wasLive = true;

        if (tv is { Driving: true })
        {
            int sec = tv.CurrentSector;
            if (_sector >= 0 && sec != _sector && sec is >= 1 and <= 3 && sec == _sector + 1)
            {
                _sectorPace = tv.SectorPace[sec - 1];
                _sectorUntil = now + SectorSec;
            }
            _sector = sec;
        }
        else _sector = -1;

        if (t.Flag != _flag) { _flag = t.Flag; _flagSince = now; }

        bool start = s.Session == "RACE" && s.LapNumber <= 1 && s.CurrentMs < StartSec * 1000;
        _spotter.Update(t.Others ?? [], t.X, t.Y, t.Z, t.Kmh, live && !t.InPitLane, start, now);
    }

    // 핫랩은 연료를 신경 쓸 일이 없어 뺀다
    private static bool LowFuel(LiveState s, AccTelemetry t) => !s.Session.StartsWith("HOTLAP") && t.FuelPerLap > 0.1f && t.Fuel > 0 && t.Fuel / t.FuelPerLap < LowFuelLaps;

    /// <summary>테두리로 줄여 보여도 되는 깃발. 나머지(체커·검정·페널티)는 계속 크게.</summary>
    private static bool Frames(string flag) => flag is "yellow" or "blue" or "white" or "green";

    private static (byte, byte, byte) FlagColor(string f) => f switch
    {
        "yellow" => Yellow, "blue" => Blue, "white" => White, "green" => Green, "orange" or "penalty" => Amber, _ => Gray,
    };

    private static string FlagLabel(string f) => f switch
    {
        "yellow" => "노란 깃발", "blue" => "파란 깃발", "white" => "하얀 깃발", "green" => "초록 깃발", "black" => "검은 깃발",
        "checkered" => "체커 깃발", "penalty" => "페널티", "orange" => "검정·주황 깃발", _ => "",
    };

    private static void DrawFlag(LedImage img, string flag, double now)
    {
        img.Label = FlagLabel(flag);
        switch (flag)
        {
            case "checkered":
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) if (((x / 2 + y / 2) & 1) == 0) img.Set(x, y, White);
                break;
            case "black":
                img.Border(White);                                // 검정은 끌 수밖에 없어 흰 테두리로 깃발 모양만
                break;
            case "orange":
                img.Border(Gray);
                img.Draw([".##.", "####", "####", ".##."], 2, 2, Amber);
                break;
            case "penalty":
                img.Draw(["...##...", "...##...", "...##...", "...##...", "...##...", "........", "...##...", "...##..."], 0, 0, now % 1 < 0.6 ? Red : Amber);
                break;
            default:
                // 밝은 띠가 흘러 깃발이 펄럭이는 것처럼 보인다
                var (r, g, b) = FlagColor(flag);
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        double k = 0.62 + 0.38 * Math.Sin((x + y * 0.5) * 0.9 - now * 9);
                        img.Set(x, y, ((byte)(r * k), (byte)(g * k), (byte)(b * k)));
                    }
                break;
        }
    }

    /// <summary>
    /// 옆 차 화살표. 차가 있는 쪽으로 흘러간다: 붙는 중 = 주황·천천히, 나란히 = 빨강·빠르게.
    /// 양쪽에 있으면 가운데에서 양쪽으로 벌어진다.
    /// </summary>
    private static void DrawArrows(LedImage img, Side left, Side right, double now)
    {
        if (left != Side.Clear && right != Side.Clear)
        {
            Chevron(img, left, -1, 0, 3, now);
            Chevron(img, right, 1, 4, 7, now);
            img.Label = "양쪽에 차";
        }
        else
        {
            bool l = left != Side.Clear;
            Chevron(img, l ? left : right, l ? -1 : 1, 0, 7, now);
            img.Label = (l ? "왼쪽 차 " : "오른쪽 차 ") + ((l ? left : right) == Side.Beside ? "나란히" : "붙는 중");
        }
    }

    private static void Chevron(LedImage img, Side side, int dir, int x0, int x1, double now)
    {
        bool near = side == Side.Near;
        double speed = near ? 7 : 16;                            // 1초에 움직이는 칸 수
        const int gap = 6;                                        // 화살표 사이 간격
        int step = (int)Math.Floor(now * speed);
        var (r, g, b) = near ? Amber : Red;
        for (int y = 0; y < 8; y++)
        {
            int bend = y < 4 ? 3 - y : y - 4;                     // 가운데 두 줄이 가장 앞
            for (int x = x0; x <= x1; x++)
            {
                int along = (dir > 0 ? x : 7 - x) + bend - step;
                int m = ((along % gap) + gap) % gap;
                if (m < 2) img.Set(x, y, m == 1 ? (r, g, b) : ((byte)(r / 3), (byte)(g / 3), (byte)(b / 3)));
            }
        }
    }

    private static void DrawInvalid(LedImage img)
    {
        for (int k = 0; k < 8; k++) { img.Set(k, k, Red); img.Set(7 - k, k, Red); }
        img.Label = "랩 무효";
    }

    private static void DrawPit(LedImage img, double now)
    {
        img.Draw(Letter('P'), 1, 1, now % 1 < 0.5 ? Cyan : White);
        img.Label = "피트 리미터";
    }

    private static void DrawFuel(LedImage img)
    {
        // 주유기 모양
        img.Draw(["####..", "#..#.#", "#..#.#", "####.#", "####.#", "######"], 1, 1, Amber);
        img.Label = "연료 부족";
    }

    private static void DrawGear(LedImage img, AccTelemetry t)
    {
        char c = t.Gear switch { 0 => 'R', 1 => 'N', int g => (char)('0' + Math.Clamp(g - 1, 1, 9)) };
        double k = t.MaxRpm > 0 && t.Gear >= 2 ? (double)t.Rpm / t.MaxRpm : 0;
        if (k >= ShiftNow)
        {
            // 변속할 때: 바탕이 켜지고 숫자가 꺼진다
            img.Fill(Blue);
            img.Draw(Letter(c), 1, 1, Black);
            img.Label = $"기어 {c} · 변속";
            return;
        }
        img.Draw(Letter(c), 1, 1, k >= ShiftSoon ? Red : k >= ShiftFrom ? Yellow : White);
        img.Label = $"기어 {c}";
    }

    /// <summary>쉬는 동안의 시계: 시(흰색)와 분(청록)을 번갈아. 아래 점이 초를 따라 움직인다.</summary>
    private static void DrawClock(LedImage img, DateTime at, double now)
    {
        bool hour = now % 4 < 2;
        int v = hour ? at.Hour : at.Minute;
        var c = hour ? Gray : ((byte)0, (byte)80, (byte)90);
        img.Draw(Small[v / 10], 0, 1, c);
        img.Draw(Small[v % 10], 4, 1, c);
        img.Set(at.Second * 8 / 60, 7, (50, 25, 0));
        img.Label = $"시계 {at:HH:mm}";
    }

    /// <summary>패널 방향 확인용: 위를 가리키는 흰 화살표, 왼쪽 위는 초록, 오른쪽 아래는 파랑.</summary>
    public static LedImage Orientation()
    {
        var img = new LedImage { Label = "방향 확인" };
        img.Draw(["...##...", "..####..", ".######.", "...##...", "...##...", "...##...", "...##...", "........"], 0, 0, Gray);
        img.Set(0, 0, Green); img.Set(7, 7, Blue);
        return img;
    }

    /// <summary>6×6 글자 (테두리 안에 들어간다).</summary>
    private static string[] Letter(char c) => c switch
    {
        '1' => ["..##..", ".###..", "..##..", "..##..", "..##..", ".####."],
        '2' => [".####.", "##..##", "...##.", "..##..", ".##...", "######"],
        '3' => ["#####.", "....##", "..###.", "....##", "##..##", ".####."],
        '4' => ["##..##", "##..##", "##..##", "######", "....##", "....##"],
        '5' => ["######", "##....", "#####.", "....##", "##..##", ".####."],
        '6' => [".####.", "##....", "#####.", "##..##", "##..##", ".####."],
        '7' => ["######", "....##", "...##.", "..##..", "..##..", "..##.."],
        '8' => [".####.", "##..##", ".####.", "##..##", "##..##", ".####."],
        '9' => [".####.", "##..##", "##..##", ".#####", "....##", ".####."],
        'R' => ["#####.", "##..##", "##..##", "#####.", "##.##.", "##..##"],
        'P' => ["#####.", "##..##", "##..##", "#####.", "##....", "##...."],
        _ => ["##..##", "###.##", "######", "##.###", "##..##", "##..##"],   // N
    };

    private static readonly string[][] Small =
    [
        ["###", "#.#", "#.#", "#.#", "###"], [".#.", "##.", ".#.", ".#.", "###"], ["###", "..#", "###", "#..", "###"],
        ["###", "..#", ".##", "..#", "###"], ["#.#", "#.#", "###", "..#", "..#"], ["###", "#..", "###", "..#", "###"],
        ["###", "#..", "###", "#.#", "###"], ["###", "..#", ".#.", ".#.", ".#."], ["###", "#.#", "###", "#.#", "###"],
        ["###", "#.#", "###", "..#", "###"],
    ];
}
