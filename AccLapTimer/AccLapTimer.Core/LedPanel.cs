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
public readonly record struct LedInput(LiveState State, AccTelemetry? Tele, TimingView? Timing, DateTime Clock, bool ShowClock, LedOptions? Opt = null);

/// <summary>직접 그린 그림: 한 장이 RGB 16진수 384글자, 1초에 Fps장씩 되풀이한다.</summary>
public sealed class LedArt
{
    public const int MaxFrames = 16, MaxFps = 20;
    public int Fps { get; set; } = 4;
    public List<string> Frames { get; set; } = [];

    public bool Ok => Fps is >= 1 and <= MaxFps && Frames is { Count: >= 1 and <= MaxFrames }
        && Frames.All(f => f is { Length: LedImage.Size * LedImage.Size * 6 } && f.All(char.IsAsciiHexDigit));

    public void Show(LedImage img, double now, double speed = 1)
    {
        int n = (int)((long)Math.Floor(now * Fps * speed) % Frames.Count);
        Convert.FromHexString(Frames[n < 0 ? 0 : n]).CopyTo(img.Rgb, 0);
    }
}

/// <summary>기어 숫자를 칠하는 방법: 단색, 위아래 그라데이션, 회전수만큼 아래부터 차오르기.</summary>
public enum GearStyle { Solid, Fade, Fill }

/// <summary>사용자가 고른 것: 끈 알림과 직접 그린 그림. 바꿀 때는 새로 만들어 통째로 갈아 끼운다.</summary>
public sealed record LedOptions(IReadOnlySet<string> Off, IReadOnlyDictionary<string, LedArt> Art, GearStyle Gear = GearStyle.Fade)
{
    public static readonly LedOptions Default = new(new HashSet<string>(), new Dictionary<string, LedArt>());

    /// <summary>끌 수 있는 알림. 깃발은 늘 켜져 있다.</summary>
    public static readonly string[] Modules = ["spotter", "gear", "sector", "invalid", "limiter", "pitspeed", "pitexit", "damage", "fuel"];
}

/// <summary>
/// LED 패널에 무엇을 보여 줄지 정한다. 한 번에 하나만:
/// 나란히 있는 차 > 피트 과속 > 깃발 > 붙는 차 > 피트 출구 > 손상 > 랩 무효 > 피트 리미터 > 연료 부족 > 기어(변속 색).
/// 깃발이 계속 나와 있으면 처음만 크게 보여 주고, 그 뒤에는 테두리로 남겨 안쪽에 옆 차 화살표나 기어를 보여 준다.
/// 전체가 번쩍이는 것은 1초에 두 번을 넘지 않게 한다 (눈부심).
/// </summary>
public sealed class LedPanel
{
    public const double FlagFullSec = 2.5, InvalidSec = 2.5, SectorSec = 2, FuelEverySec = 15, FuelShowSec = 2, StartSec = 15, DamageSec = 3, ExitSec = 6;
    public const float DamageStep = 3, PitFastKmh = 30;
    public const double ShiftFrom = 0.88, ShiftSoon = 0.93, ShiftNow = 0.96;   // 최대 rpm 대비 (대시보드 변속 표시와 같은 96%)
    public const float LowFuelLaps = 1.5f;

    private static readonly (byte, byte, byte) White = (255, 255, 255), Red = (255, 0, 0), Green = (0, 255, 40), Yellow = (255, 170, 0),
        Blue = (0, 60, 255), Amber = (255, 90, 0), Purple = (170, 0, 255), Cyan = (0, 200, 220), Black = (0, 0, 0), Gray = (90, 90, 90);

    private readonly Spotter _spotter = new();
    private bool _valid = true, _wasLive;
    private int _lap = -1, _sector = -1, _flag;
    private double _invalidUntil, _sectorUntil, _flagSince;
    private Pace _sectorPace;
    private float[]? _damage;
    private double _damageUntil, _exitUntil;
    private int _damageSide;
    private bool _inPit;
    private LedOptions _opt = LedOptions.Default;

    private bool On(string module) => !_opt.Off.Contains(module);

    /// <summary>직접 그린 그림이 있으면 그것을 보여 준다.</summary>
    private bool Own(LedImage img, string key, double now, double speed = 1)
    {
        if (!_opt.Art.TryGetValue(key, out var a)) return false;
        a.Show(img, now, speed);
        return true;
    }

    public Side Left => _spotter.Left;
    public Side Right => _spotter.Right;

    /// <param name="now">흐른 시간(초). 움직임과 표시 시간에 쓴다.</param>
    public LedImage Next(LedInput i, double now)
    {
        var img = new LedImage();
        var s = i.State;
        _opt = i.Opt ?? LedOptions.Default;
        bool live = s.State == GameState.Live && i.Tele != null, pause = s.State == GameState.Pause && i.Tele != null;
        if (!live && !pause)
        {
            _wasLive = false; _spotter.Reset(); _flag = 0; _lap = -1; _invalidUntil = _sectorUntil = _damageUntil = _exitUntil = 0; _damage = null; _inPit = false;
            if (i.ShowClock) DrawClock(img, i.Clock, now);
            return img;
        }
        var t = i.Tele!;
        Watch(s, t, i.Timing, now, live);

        string flag = _flag == RedFlag ? "red" : AccLayout.FlagName(_flag);
        bool fresh = now - _flagSince < FlagFullSec;
        if (flag == "green" && !fresh) flag = "";                 // 상황이 끝났다는 뜻이라 잠깐만
        Side left = On("spotter") ? Left : Side.Clear, right = On("spotter") ? Right : Side.Clear;
        bool beside = left != Side.Clear || right != Side.Clear;
        if (t.InPitLane && !t.PitLimiter && t.Kmh > PitFastKmh && On("pitspeed")) { DrawPitFast(img, now); return img; }
        // 나란히 있는 차는 어떤 깃발보다 먼저 알린다 (깃발은 테두리에 남는다)
        if (flag.Length > 0 && left != Side.Beside && right != Side.Beside && (fresh || !Frames(flag)))
            DrawFlag(img, flag, now);
        else
        {
            // 테두리 색: 깃발, 없으면 방금 지난 섹터. 기어 숫자가 테두리와 섞이지 않게 칠하려면 먼저 알아야 한다
            (byte, byte, byte)? frame = flag.Length > 0 ? FlagColor(flag)
                : !beside && now < _sectorUntil && _sectorPace != Pace.None && On("sector")
                    ? _sectorPace == Pace.Purple ? Purple : _sectorPace == Pace.Green ? Green : Red : null;
            if (beside) DrawArrows(img, left, right, now);
            else if (now < _exitUntil && _spotter.FastBehind && On("pitexit")) DrawPitExit(img, now);
            else if (now < _damageUntil && On("damage")) DrawDamage(img, _damageSide, now);
            else if (now < _invalidUntil && On("invalid")) DrawInvalid(img, now);
            else if (t.PitLimiter && On("limiter")) DrawPit(img, now);
            else if (LowFuel(s, t) && now % FuelEverySec < FuelShowSec && On("fuel")) DrawFuel(img, now);
            else if (On("gear")) DrawGear(img, t, _opt.Gear, frame);
            if (frame is { } fc) Frame(img, fc, !beside);
            if (flag.Length > 0) { img.Label = FlagLabel(flag) + " + " + img.Label; }
            else if (frame != null) img.Label = (_sectorPace == Pace.Yellow ? "섹터 느림" : "섹터 빠름") + " + " + img.Label;
            else if (!beside && t.YellowSectors != 0) DrawYellowSectors(img, t.YellowSectors);
            if (img.Label.EndsWith(" + ")) img.Label = img.Label[..^3];        // 안쪽에 보일 것이 없을 때 (기어를 껐을 때)
        }
        return img;
    }

    /// <summary>테두리를 두른다. 안쪽 그림이 테두리와 같은 색이면 한 덩어리로 보이므로 어둡게 한다 (하얀 테두리 안의 하얀 숫자 → 회색).</summary>
    private static void Frame(LedImage img, (byte R, byte G, byte B) c, bool dimSame)
    {
        if (dimSame)
            for (int y = 1; y < LedImage.Size - 1; y++)
                for (int x = 1; x < LedImage.Size - 1; x++)
                    if (img.At(x, y) == c) img.Set(x, y, Scale(c, c == White ? 0.6 : 0.35));   // 하양은 0.35면 너무 잿빛으로 보인다
        img.Border(c);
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

        int flag = t.RedFlag ? RedFlag : t.Flag;
        if (flag != _flag) { _flag = flag; _flagSince = now; }

        // 손상: 앞·뒤·왼쪽·오른쪽 값 중 가장 많이 늘어난 곳. 고치면 줄어드니 기준만 따라간다.
        if (t.Damage is { Length: 4 } d)
        {
            if (_damage is { } was)
            {
                int side = 0;
                for (int k = 1; k < 4; k++) if (d[k] - was[k] > d[side] - was[side]) side = k;
                if (d[side] - was[side] >= DamageStep) { _damageSide = side; _damageUntil = now + DamageSec; _damage = d; }
                else if (Enumerable.Range(0, 4).Any(k => d[k] < was[k])) _damage = [.. d.Zip(was, Math.Min)];
            }
            else _damage = d;
        }

        if (_inPit && !t.InPitLane && t.Kmh > PitFastKmh) _exitUntil = now + ExitSec;
        else if (t.InPitLane) _exitUntil = 0;
        _inPit = t.InPitLane;

        bool start = s.Session == "RACE" && s.LapNumber <= 1 && s.CurrentMs < StartSec * 1000;
        _spotter.Update(t.Others ?? [], t.X, t.Y, t.Z, t.Kmh, live && !t.InPitLane, start, now);
    }

    // 핫랩은 연료를 신경 쓸 일이 없어 뺀다
    private static bool LowFuel(LiveState s, AccTelemetry t) => !s.Session.StartsWith("HOTLAP") && t.FuelPerLap > 0.1f && t.Fuel > 0 && t.Fuel / t.FuelPerLap < LowFuelLaps;

    private const int RedFlag = 100;     // graphics.flag에는 빨간 깃발이 없어 따로 온 값을 이 번호로 다룬다

    /// <summary>테두리로 줄여 보여도 되는 깃발. 나머지(체커·검정·페널티)는 계속 크게.</summary>
    private static bool Frames(string flag) => flag is "yellow" or "blue" or "white" or "green";

    private static (byte, byte, byte) FlagColor(string f) => f switch
    {
        "yellow" => Yellow, "blue" => Blue, "white" => White, "green" => Green, "red" => Red, "orange" or "penalty" => Amber, _ => Gray,
    };

    private static string FlagLabel(string f) => f switch
    {
        "yellow" => "노란 깃발", "blue" => "파란 깃발", "white" => "하얀 깃발", "green" => "초록 깃발", "black" => "검은 깃발",
        "checkered" => "체커 깃발", "penalty" => "페널티", "orange" => "검정·주황 깃발", "red" => "빨간 깃발", _ => "",
    };

    private void DrawFlag(LedImage img, string flag, double now)
    {
        img.Label = FlagLabel(flag);
        if (Own(img, flag, now)) return;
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
                // 밝은 띠가 흘러 깃발이 펄럭이는 것처럼 보인다. 골은 거의 끈다: 옆 칸 빛이 번져 와 메워 주고,
                // 보드가 전체 전류를 막으므로 어두운 칸에서 아낀 만큼 밝은 띠가 더 밝아진다
                var (r, g, b) = FlagColor(flag);
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        double w = 0.5 + 0.5 * Math.Sin((x + y * 0.5) * 0.9 - now * 9), k = 0.03 + 0.97 * w * w;
                        img.Set(x, y, ((byte)(r * k), (byte)(g * k), (byte)(b * k)));
                    }
                break;
        }
    }

    /// <summary>
    /// 옆 차 화살표. 차가 있는 쪽으로 흘러간다: 붙는 중 = 주황·천천히, 나란히 = 빨강·빠르게.
    /// 양쪽에 있으면 가운데에서 양쪽으로 벌어진다.
    /// </summary>
    private void DrawArrows(LedImage img, Side left, Side right, double now)
    {
        if (left != Side.Clear && right != Side.Clear)
        {
            img.Label = "양쪽에 차";
            if (Own(img, "both", now)) return;
            Chevron(img, left, -1, 0, 3, now);
            Chevron(img, right, 1, 4, 7, now);
        }
        else
        {
            bool l = left != Side.Clear;
            if (!Own(img, l ? "left" : "right", now, (l ? left : right) == Side.Near ? 0.5 : 1)) Chevron(img, l ? left : right, l ? -1 : 1, 0, 7, now);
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

    private void DrawInvalid(LedImage img, double now)
    {
        img.Label = "랩 무효";
        if (Own(img, "invalid", now)) return;
        for (int k = 0; k < 8; k++) { img.Set(k, k, Red); img.Set(7 - k, k, Red); }
    }

    private void DrawPit(LedImage img, double now)
    {
        img.Label = "피트 리미터";
        if (Own(img, "pit", now)) return;
        img.Draw(Letter('P'), 1, 1, now % 1 < 0.5 ? Cyan : White);
    }

    /// <summary>피트 레인인데 리미터가 꺼져 있다: 빨간 P와 테두리가 깜빡인다.</summary>
    private void DrawPitFast(LedImage img, double now)
    {
        img.Label = "피트 레인 · 리미터 꺼짐";
        if (Own(img, "pitspeed", now)) return;
        img.Draw(Letter('P'), 1, 1, Red);
        if (now % 0.5 < 0.25) img.Border(Red);
    }

    /// <summary>피트에서 나가는데 뒤에서 빠른 차가 온다: 파랑과 노랑 빗금이 흐른다.</summary>
    private void DrawPitExit(LedImage img, double now)
    {
        img.Label = "피트 출구 · 뒤에 빠른 차";
        if (Own(img, "pitexit", now)) return;
        int step = (int)Math.Floor(now * 8);
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) img.Set(x, y, (((x + y - step) % 8 + 8) % 8) < 2 ? Yellow : Blue);
    }

    /// <summary>위에서 본 차. 부딪힌 쪽이 빨갛게 깜빡인다 (0 앞, 1 뒤, 2 왼쪽, 3 오른쪽).</summary>
    private void DrawDamage(LedImage img, int side, double now)
    {
        img.Label = "손상: " + (side switch { 0 => "앞", 1 => "뒤", 2 => "왼쪽", _ => "오른쪽" });
        if (Own(img, "damage", now)) return;
        img.Draw([".##.", "####", "####", "####", "####", ".##."], 2, 1, Gray);
        if (now % 0.5 >= 0.3) return;
        for (int k = 1; k < 7; k++)
            switch (side)
            {
                case 0: img.Set(k, 0, Red); img.Set(k, 1, Red); break;
                case 1: img.Set(k, 6, Red); img.Set(k, 7, Red); break;
                case 2: img.Set(0, k, Red); img.Set(1, k, Red); break;
                default: img.Set(6, k, Red); img.Set(7, k, Red); break;
            }
    }

    /// <summary>다른 섹터에 노란 깃발: 맨 아랫줄의 왼쪽·가운데·오른쪽이 섹터 1·2·3.</summary>
    private static void DrawYellowSectors(LedImage img, int mask)
    {
        var on = new List<int>();
        for (int k = 0; k < 3; k++)
            if ((mask >> k & 1) != 0) { on.Add(k + 1); img.Set(k * 3, 7, Yellow); img.Set(k * 3 + 1, 7, Yellow); }
        img.Label = $"섹터 {string.Join("·", on)} 노란 깃발" + (img.Label.Length > 0 ? " + " + img.Label : "");
    }

    /// <summary>직접 그릴 수 있는 그림의 이름들.</summary>
    public static readonly string[] ArtKeys = ["left", "right", "both", "yellow", "blue", "white", "green", "red", "checkered", "black", "orange", "penalty",
        "invalid", "pit", "pitspeed", "pitexit", "damage", "fuel"];

    /// <summary>처음 들어 있는 그림을 장면으로 뽑는다 (고쳐 그리기의 시작점).</summary>
    public static LedArt BuiltIn(string key)
    {
        // 한 바퀴 도는 데 필요한 장수와 빠르기는 각 그리기 함수의 움직임에 맞췄다
        (int n, int fps) = key switch
        {
            "left" or "right" or "both" => (6, 16), "yellow" or "blue" or "white" or "green" or "red" => (8, 11), "pitexit" => (8, 8),
            "pit" or "penalty" => (2, 2), "pitspeed" or "damage" => (2, 4), _ => (1, 1),
        };
        var p = new LedPanel();
        var art = new LedArt { Fps = fps };
        for (int k = 0; k < n; k++)
        {
            var img = new LedImage();
            double t = key switch
            {
                "yellow" or "blue" or "white" or "green" or "red" => k * 2 * Math.PI / 9 / n,
                "penalty" => k * 0.7, "damage" => k * 0.4, _ => (k + 0.01) / fps,
            };
            switch (key)
            {
                case "left": p.DrawArrows(img, Side.Beside, Side.Clear, t); break;
                case "right": p.DrawArrows(img, Side.Clear, Side.Beside, t); break;
                case "both": p.DrawArrows(img, Side.Beside, Side.Beside, t); break;
                case "invalid": p.DrawInvalid(img, t); break;
                case "pit": p.DrawPit(img, t); break;
                case "pitspeed": p.DrawPitFast(img, t); break;
                case "pitexit": p.DrawPitExit(img, t); break;
                case "damage": p.DrawDamage(img, 0, t); break;
                case "fuel": p.DrawFuel(img, t); break;
                default: p.DrawFlag(img, key, t); break;
            }
            art.Frames.Add(Convert.ToHexString(img.Rgb));
        }
        return art;
    }

    private void DrawFuel(LedImage img, double now)
    {
        img.Label = "연료 부족";
        if (Own(img, "fuel", now)) return;
        // 주유기 모양
        img.Draw(["####..", "#..#.#", "#..#.#", "####.#", "####.#", "######"], 1, 1, Amber);
    }

    private static void DrawGear(LedImage img, AccTelemetry t, GearStyle style, (byte R, byte G, byte B)? frame)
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
        var rows = Letter(c);
        (byte R, byte G, byte B) color = k >= ShiftSoon ? Red : k >= ShiftFrom ? Yellow : White;
        img.Label = $"기어 {c}";
        for (int y = 0; y < rows.Length; y++)
        {
            var row = color;
            // 테두리와 같은 색이면 그라데이션을 넣지 않는다: 단색이어야 Frame이 통째로 어둡게 해서 테두리와 갈린다
            if (style == GearStyle.Fade && frame != color) row = Scale(color, 1 - 0.72 * y / (rows.Length - 1));
            else if (style == GearStyle.Fill && t.Gear >= 2)
            {
                int up = rows.Length - 1 - y;                     // 아래에서 몇 번째 줄
                bool lit = up < (k - FillFrom) / (ShiftNow - FillFrom) * rows.Length;
                row = lit ? up < 3 ? Green : up < 5 ? Yellow : Red : Scale(White, 0.22);
            }
            img.Draw([rows[y]], 1, 1 + y, row);
        }
    }

    private const double FillFrom = 0.5;                          // 차오르기를 시작하는 회전수 (최대 대비)

    private static (byte, byte, byte) Scale((byte R, byte G, byte B) c, double k) => ((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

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
