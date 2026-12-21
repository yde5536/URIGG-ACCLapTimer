using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 랩 하나를 달린 조건. 공기압(psi)·타이어 온도(°C)는 달리는 동안의 평균이고 순서는 앞좌·앞우·뒤좌·뒤우.
/// Fuel = 랩을 시작할 때 연료(L), FuelUsed = 그 랩에 쓴 연료(L). 못 잰 값은 null.
/// </summary>
public sealed record LapConditions(
    float? Air, float? Road, int? Grip, string Tyre, float? Fuel, float? FuelUsed, float[]? Psi, float[]? TyreTemp);

/// <summary>
/// 달리는 동안 조건을 모아, 완주한 랩 번호로 꺼내 준다.
/// 랩 판정은 LapTracker가 하고 여기서는 같은 신호(완주 랩 수, 랩 시간이 되돌아감)로 랩 경계만 나눈다.
/// </summary>
public sealed class ConditionMeter
{
    private const float MovingKmh = 30;   // 차고나 피트에 서 있을 때의 공기압·온도는 평균에 넣지 않는다
    private const float RefuelL = 0.5f;   // 연료가 이만큼 늘면 급유했다고 보고 쓴 연료를 내지 않는다

    private sealed class Lap
    {
        public int Weather, Tyres; public double Air, Road;
        public readonly double[] Psi = new double[4], Temp = new double[4];
        public float? FuelStart; public float FuelLast; public bool Refuelled; public int Grip = -1; public string Tyre = "";

        public void Add(AccSnapshot s, AccTelemetry t)
        {
            // 온도가 둘 다 0이면 게임이 아직 값을 채우지 않은 것
            if (t.AirTemp != 0 || t.RoadTemp != 0) { Air += t.AirTemp; Road += t.RoadTemp; Weather++; }
            if (t.Kmh > MovingKmh && t.TyrePsi.All(v => v > 1))
            {
                for (int i = 0; i < 4; i++) { Psi[i] += t.TyrePsi[i]; Temp[i] += t.TyreTemp[i]; }
                Tyres++;
            }
            if (FuelStart == null && s.CurrentTimeMs is >= 0 and < 3000) FuelStart = t.Fuel;
            else if (t.Fuel > FuelLast + RefuelL) Refuelled = true;
            FuelLast = t.Fuel; Grip = t.Grip; Tyre = s.Tyre;
        }

        public LapConditions? Build()
        {
            if (Weather == 0 && Tyres == 0) return null;
            float? used = FuelStart is float f && !Refuelled && f - FuelLast > 0 ? f - FuelLast : null;
            return new LapConditions(
                Weather > 0 ? (float)(Air / Weather) : null, Weather > 0 ? (float)(Road / Weather) : null, Grip >= 0 ? Grip : null, Tyre,
                FuelStart is > 0 ? FuelStart : null, used,
                Tyres > 0 ? [.. Psi.Select(v => (float)(v / Tyres))] : null, Tyres > 0 ? [.. Temp.Select(v => (float)(v / Tyres))] : null);
        }
    }

    private (string, string, int)? _key;
    private int _completed, _prevTime;
    private Lap _cur = new();
    private Lap? _dropped; private double _droppedAt;
    private (int Lap, LapConditions? Cond) _done;

    public void Reset() { _key = null; _cur = new(); _dropped = null; _done = default; }

    /// <summary>LapTracker.Update보다 먼저 부른다 (완주가 확정될 때 그 랩의 조건이 준비돼 있게).</summary>
    public void Update(AccSnapshot s, double now)
    {
        var key = (s.Track, s.Car, s.Session);
        if (_key != key || s.CompletedLaps < _completed) { Reset(); _key = key; }
        else if (s.CompletedLaps > _completed)
        {
            // 랩 시간이 랩 수보다 한 프레임 먼저 0이 되는 일이 있다: 그때는 방금 되돌아간 랩이 완주한 랩이다
            bool early = _dropped != null && now - _droppedAt <= LapTracker.RestartDoneWindow;
            _done = (s.CompletedLaps, (early ? _dropped! : _cur).Build());
            _cur = new(); _dropped = null;
        }
        else if (s.CurrentTimeMs < _prevTime - LapTracker.RestartDropMs) { _dropped = _cur; _droppedAt = now; _cur = new(); }
        _completed = s.CompletedLaps; _prevTime = s.CurrentTimeMs;
        if (s.Status == AccLayout.StatusLive && s.Tele is { } t) _cur.Add(s, t);
    }

    /// <summary>완주한 랩의 조건 (마지막으로 완주한 랩이 아니면 null).</summary>
    public LapConditions? For(int lapNumber) => _done.Lap == lapNumber && lapNumber > 0 ? _done.Cond : null;
}
