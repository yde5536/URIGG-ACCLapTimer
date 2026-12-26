namespace AccLapTimer.Core;

/// <summary>
/// 레이스 연료 계산. Laps = 완주까지 남은 거리(랩, 지금 랩의 남은 부분 포함), Need = 거기에 쓸 연료(L),
/// End = 지금 연료로 끝까지 달렸을 때 남는 양(모자라면 음수), Add = 여유 랩까지 더해 넣어야 할 양(L, 올림).
/// </summary>
public sealed record FuelPlan(float Fuel, float PerLap, int LapMs, double Laps, double Need, double End, int Add, int Spare)
{
    public const float MinPerLap = 0.1f;            // 이보다 적으면 연료를 쓰지 않는 세션이거나 아직 값이 없는 것
    private const double MaxLeftMs = 48 * 3600e3;   // 남은 시간이 이보다 길면 게임이 값을 채우지 않은 것

    /// <summary>
    /// 레이스는 시간이 다 된 뒤 결승선을 지날 때 끝난다. 그래서 지금 랩을 마친 뒤, 시간이 남아 있는 동안 한 바퀴씩 더 센다.
    /// 선두보다 먼저 지나가면 한 바퀴를 더 돌 수 있는데, 그 몫은 여유 랩(spare)이 맡는다.
    /// </summary>
    public static FuelPlan? Build(float fuel, float perLap, int lapMs, double leftMs, double position, int spare)
    {
        if (!(perLap >= MinPerLap) || lapMs <= 0 || !(leftMs <= MaxLeftMs) || !(fuel >= 0) || double.IsNaN(position)) return null;
        double rest = 1 - Math.Clamp(position, 0, 1), after = leftMs - rest * lapMs;
        return Of(fuel, perLap, lapMs, rest + (after > 0 ? Math.Ceiling(after / lapMs) : 0), spare);
    }

    /// <summary>랩 수로 정한 레이스 (AC1). lapsLeft = 아직 완주하지 않은 랩 (지금 랩 포함).</summary>
    public static FuelPlan? ForLaps(float fuel, float perLap, int lapMs, int lapsLeft, double position, int spare) =>
        !(perLap >= MinPerLap) || lapMs <= 0 || lapsLeft <= 0 || !(fuel >= 0) || double.IsNaN(position) ? null
            : Of(fuel, perLap, lapMs, lapsLeft - Math.Clamp(position, 0, 1), spare);

    private static FuelPlan Of(float fuel, float perLap, int lapMs, double laps, int spare)
    {
        double need = laps * perLap;
        return new(fuel, perLap, lapMs, laps, need, fuel - need, (int)Math.Max(0, Math.Ceiling(need + spare * perLap - fuel - 1e-4)), spare);
    }
}

/// <summary>
/// 랩당 연료와 랩타임을 정한다: 이번 세션에서 잰 값이 먼저, 없으면 게임 값, 그것도 없으면 같은 서킷·차량의 지난 기록.
/// 사고나 정체로 유난히 느린 랩 하나에 흔들리지 않게 최근 5랩의 가운데 값을 쓴다.
/// </summary>
public sealed class FuelMeter
{
    private const int Recent = 5;
    private readonly List<int> _ms = [];
    private readonly List<float> _used = [];
    private int _generation = -1;

    public void Add(LapRecord r, LapConditions? c)
    {
        if (r.SessionGeneration != _generation) { _ms.Clear(); _used.Clear(); _generation = r.SessionGeneration; }
        if (r.IsPitLap) return;
        _ms.Add(r.LapTimeMs);
        if (c?.FuelUsed is float u and >= FuelPlan.MinPerLap) _used.Add(u);
    }

    public float PerLap(int generation, float game, float? past) =>
        generation == _generation && _used.Count > 0 ? Median(_used.TakeLast(Recent)) : game >= FuelPlan.MinPerLap ? game : past ?? 0;

    public int LapMs(int generation, int? past, int estimated)
    {
        // 첫 랩은 정지 출발이라 느리다: 지난 기록이 있으면 그것을 쓰고, 둘째 랩부터는 첫 랩을 뺀다
        var own = generation == _generation ? _ms : [];
        if (own.Count > 1) return (int)Median(own.Skip(1).TakeLast(Recent).Select(v => (float)v));
        return past ?? (own.Count == 1 ? own[0] : estimated is > 0 and < Shm.AccLayout.InvalidTime ? estimated : 0);
    }

    public static float Median(IEnumerable<float> v)
    {
        var a = v.Order().ToArray();
        return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }
}
