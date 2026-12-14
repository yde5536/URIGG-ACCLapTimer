namespace AccLapTimer.Core;

/// <summary>
/// 기록 색 (F1 중계 타이밍 화면과 같은 약속):
/// 보라 = 이번 세션에서 가장 빠름, 초록 = 직전 랩보다 빠름, 노랑 = 직전 랩보다 느림, 없음 = 비교할 기록 없음.
/// 보라 기준은 주행 탭 섹터 칸·퍼플 섹터 알림음과 같다.
/// </summary>
public enum Pace { None, Purple, Green, Yellow }

/// <summary>위젯에 그릴 한 순간의 내용.</summary>
public sealed record TimingView(
    bool Driving, int LapNumber, int TimeMs, bool Running, bool LapValid, float? DeltaMs,
    int?[] Sectors, Pace[] SectorPace, int CurrentSector, Pace[] Minis, Pace LapPace, string Note,
    int RacePosition = 0, string Driver = "", string Tyre = "", string Car = "", int? TargetMs = null, string TargetLabel = "");

/// <summary>
/// 타이밍 위젯용 계산: 섹터와 미니 섹터(섹터마다 6칸)의 시간을 재고 색을 정한다.
/// 미니 섹터 경계를 지난 시각은 두 번의 상태(0.1초 간격) 사이를 위치로 보간해 구한다 (0.1초 단위로 끊으면 오차가 커서).
/// 기준(세션 최고·직전 랩)은 이번 세션에서 주행 기록이 있는 랩들로 만든다.
/// 랩을 마치면 그 랩의 결과를 몇 초 동안 보여 준다 (중계 화면처럼).
/// </summary>
public sealed class TimingBoard(LapStore store)
{
    public const int MiniPerSector = 6;
    public const int Minis = MiniPerSector * 3;
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(6);

    private long? _sessionId;
    private (string, string)? _combo;
    private float[] _bounds = Even();              // 미니 섹터 경계 위치 (Minis + 1개)
    private int?[] _bestSec = new int?[3], _prevSec = new int?[3];
    private float?[] _bestMini = new float?[Minis], _prevMini = new float?[Minis];
    private int? _bestLap, _prevLap, _pbLap;
    private LapTrace? _refTrace;                       // 목표 기록 랩의 주행 기록 (실시간 델타용)
    private LiveState? _live;

    private int _lap = -1;
    private float?[] _cross = new float?[Minis + 1];   // 경계를 지난 시각(ms)
    private (float Pos, int Ms)? _last;
    private (int Lap, float?[] Cross)? _finished;      // 방금 끝난 랩의 경계 시각 (랩 저장 때 마무리)
    private (DateTime Until, TimingView View)? _hold;

    private static float[] Even() => Enumerable.Range(0, Minis + 1).Select(k => (float)k / Minis).ToArray();

    public TimingView Update(LiveState s, DateTime now)
    {
        if (s.State is not (GameState.Live or GameState.Pause))
            return Idle(s.State switch
            {
                GameState.Waiting => "ACC 대기 중",
                GameState.Replay => "리플레이",
                _ => "메뉴",
            });

        _live = s;
        if (_combo != (s.Track, s.Car)) { _combo = (s.Track, s.Car); _sessionId = s.SessionId; Reload(); }
        else if (s.SessionId != _sessionId) { _sessionId = s.SessionId; Reload(); }

        if (s.LapNumber != _lap)
        {
            if (_lap >= 0 && s.LapNumber == _lap + 1) _finished = (_lap, _cross);
            _lap = s.LapNumber;
            _cross = new float?[Minis + 1];
            if (s.CurrentMs < 2000) _cross[0] = 0;     // 결승선부터 봤을 때만 첫 칸을 잰다
            _last = (s.Position, s.CurrentMs);
        }
        else if (_last is var (lp, lms) && s.Position > lp && s.Position - lp < 0.2f && s.CurrentMs >= lms)
        {
            for (int k = 1; k < Minis; k++)
                if (_cross[k] == null && lp < _bounds[k] && _bounds[k] <= s.Position)
                    _cross[k] = lms + (s.CurrentMs - lms) * (_bounds[k] - lp) / (s.Position - lp);
            _last = (s.Position, s.CurrentMs);
        }
        else _last = (s.Position, s.CurrentMs);

        if (_hold is var (until, view) && now < until) return view;
        _hold = null;

        var splits = s.Splits ?? [];
        var sectors = new int?[3];
        var pace = new Pace[3];
        for (int i = 0; i < 3 && i < splits.Length; i++)
        {
            sectors[i] = splits[i] - (i == 0 ? 0 : splits[i - 1]);
            pace[i] = s.LapValid ? Judge(sectors[i]!.Value, _bestSec[i], _prevSec[i]) : Pace.None;
        }
        int cur = Math.Min(2, splits.Length);
        return Decorate(new TimingView(true, s.LapNumber, s.CurrentMs, true, s.LapValid, LiveDelta(s),
            sectors, pace, cur, MiniPaces(_cross, null, s.LapValid), Pace.None, ""));
    }

    /// <summary>랩이 저장됐을 때: 그 랩 결과를 잠시 보여 주고, 기준을 새로 읽는다.</summary>
    public void OnLapSaved(LapSaved e, DateTime now)
    {
        var r = e.Record;
        bool clean = r.IsValid && !r.IsPitLap;
        // 저장 알림이 화면 타이머보다 먼저 올 수 있다: 아직 랩이 바뀐 걸 못 봤으면 지금 재고 있던 칸이 그 랩이다
        var cross = _finished is var (lap, c) && lap == r.LapNumber ? c
                  : _lap == r.LapNumber ? _cross
                  : new float?[Minis + 1];
        var sectors = new int?[3];
        var pace = new Pace[3];
        if (r.SectorsMs is { Length: >= 3 } sm)
            for (int i = 0; i < 3; i++)
            {
                sectors[i] = sm[i];
                pace[i] = clean ? Judge(sm[i], _bestSec[i], _prevSec[i]) : Pace.None;
            }
        var lapPace = clean ? Judge(r.LapTimeMs, _bestLap, _prevLap) : Pace.None;
        // 이 랩 전 목표와의 차이. 피트를 거친 랩(아웃 랩·인 랩)은 목표와 비교할 의미가 없어 내지 않는다
        float? final = Target is int tgt && !r.IsPitLap ? r.LapTimeMs - tgt : null;
        var view = Decorate(new TimingView(true, r.LapNumber, r.LapTimeMs, false, r.IsValid, final, sectors, pace, 3,
            MiniPaces(cross, r.LapTimeMs, clean), lapPace, r.IsValid ? (r.IsPitLap ? "피트 랩" : "") : "무효 랩"));
        _finished = null;
        _sessionId = e.SessionId;
        Reload();
        // 색은 이 랩 전 기준으로 정했고, 목표 기록은 이 랩까지 반영해 보여 준다 (세션 최고를 갱신했으면 새 기록)
        var after = Decorate(view);
        _hold = (now + Hold, view with { TargetMs = after.TargetMs, TargetLabel = after.TargetLabel });
    }

    private int? Target => _bestLap ?? _pbLap;

    /// <summary>
    /// 실시간 델타: 지금 위치를 목표 기록 랩은 몇 ms에 지나갔는지와 비교 (음수 = 앞서는 중).
    /// 목표 기록 랩의 주행 기록이 있을 때만. 결승선 근처는 진행률 값이 튀어서 뺀다.
    /// </summary>
    private float? LiveDelta(LiveState s) =>
        !s.PitLap && _refTrace is LapTrace rt && rt.LapTimeMs == Target && s.Position is > 0.02f and < 0.98f && s.CurrentMs > 0
            ? s.CurrentMs - rt.TimeAt(s.Position) : null;

    /// <summary>순위·이름·타이어와 목표 기록(세션 최고, 없으면 개인 최고)을 붙인다.</summary>
    private TimingView Decorate(TimingView v)
    {
        var s = _live;
        (int? target, string label) = _bestLap is int b ? (b, "SESSION BEST") : _pbLap is int p ? (p, "PERSONAL BEST") : ((int?)null, "");
        return v with
        {
            RacePosition = s?.RacePosition ?? 0, Driver = s?.Driver ?? "", Tyre = s?.Tyre ?? "", Car = s?.Car ?? "",
            TargetMs = target, TargetLabel = label,
        };
    }

    private Pace[] MiniPaces(float?[] cross, int? lapMs, bool valid)
    {
        var res = new Pace[Minis];
        for (int k = 0; k < Minis; k++)
        {
            float? end = k + 1 == Minis ? lapMs : cross[k + 1];
            if (cross[k] is not float a || end is not float b) continue;
            res[k] = valid ? Judge(b - a, _bestMini[k], _prevMini[k]) : Pace.Yellow;
        }
        return res;
    }

    /// <summary>
    /// 보라: 세션 최고보다 빠름. 초록: 직전 랩보다 빠름. 노랑: 그 외. 비교할 게 하나도 없으면 없음.
    /// 미니 섹터는 0.1초 간격 보간이라 아주 작은 차이는 같은 것으로 본다.
    /// </summary>
    private static Pace Judge(double t, double? best, double? prev)
    {
        if (best == null && prev == null) return Pace.None;
        if (best is double b && t < b) return Pace.Purple;
        if (prev is double p && t < p) return Pace.Green;
        return Pace.Yellow;
    }

    private TimingView Idle(string note)
    {
        _lap = -1; _last = null; _hold = null;
        return new TimingView(false, 0, 0, false, true, null, new int?[3], new Pace[3], 0, new Pace[Minis], Pace.None, note);
    }

    /// <summary>
    /// 기준 다시 읽기: 이번 세션 정상 랩의 섹터·랩 최고와 직전 랩,
    /// 주행 기록이 있는 랩의 미니 섹터 최고와 직전 랩, 그리고 미니 섹터 경계 위치.
    /// </summary>
    private void Reload()
    {
        _bestSec = new int?[3]; _prevSec = new int?[3]; _bestMini = new float?[Minis]; _prevMini = new float?[Minis];
        _bestLap = _prevLap = _pbLap = null;
        _refTrace = null;
        if (_combo is not var (track, car)) return;
        _pbLap = store.BestLap(track, car)?.LapTimeMs;

        var laps = _sessionId is long id ? store.SessionLaps(id).Where(l => l.IsClean).ToList() : [];
        _bestSec = Stats.Summarize(laps).BestSectors;
        _bestLap = laps.Count > 0 ? laps.Min(l => l.LapTimeMs) : null;
        if (laps.Count > 0)
        {
            var last = laps.MaxBy(l => (l.RecordedAt, l.Id))!;
            _prevSec = last.Sectors;
            _prevLap = last.LapTimeMs;
        }

        // 경계: 섹터 경계를 기준 랩(세션 최고, 없으면 개인 최고)의 주행 기록에서 찾아 섹터마다 6등분
        var refRow = laps.Where(l => l.HasTrace && l.S1 != null && l.S2 != null).MinBy(l => l.LapTimeMs)
                     ?? store.BestLapWithTrace(track, car);
        var refTrace = refRow != null ? store.LoadTrace(refRow.Id) : null;
        _refTrace = refTrace;
        _bounds = refTrace != null && refRow!.S1 is int s1 && refRow.S2 is int s2 ? Bounds(refTrace, s1, s1 + s2) : Even();

        LapRow? lastWithTrace = null;
        foreach (var l in laps.Where(l => l.HasTrace).OrderBy(l => (l.RecordedAt, l.Id)))
        {
            if (store.LoadTrace(l.Id) is not LapTrace t) continue;
            for (int k = 0; k < Minis; k++)
            {
                float m = t.TimeAt(_bounds[k + 1]) - t.TimeAt(_bounds[k]);
                if (_bestMini[k] is not float b || m < b) _bestMini[k] = m;
            }
            lastWithTrace = l;
        }
        if (lastWithTrace != null && store.LoadTrace(lastWithTrace.Id) is LapTrace lt)
            for (int k = 0; k < Minis; k++) _prevMini[k] = lt.TimeAt(_bounds[k + 1]) - lt.TimeAt(_bounds[k]);
    }

    private static float[] Bounds(LapTrace t, int cum1, int cum2)
    {
        float p1 = PosAt(t, cum1), p2 = PosAt(t, cum2);
        if (!(p1 > 0.05f && p2 > p1 + 0.05f && p2 < 0.95f)) return Even();
        float[] sb = [0, p1, p2, 1];
        var b = new float[Minis + 1];
        for (int s = 0; s < 3; s++)
            for (int j = 0; j < MiniPerSector; j++)
                b[s * MiniPerSector + j] = sb[s] + (sb[s + 1] - sb[s]) * j / MiniPerSector;
        b[Minis] = 1;
        return b;
    }

    private static float PosAt(LapTrace t, int ms)
    {
        int i = Array.FindIndex(t.Time, v => v >= ms);
        return i < 0 ? 1 : (float)i / t.Points;
    }
}
