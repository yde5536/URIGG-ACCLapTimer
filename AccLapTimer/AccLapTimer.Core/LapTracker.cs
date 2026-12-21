using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>한 번 폴링했을 때 랩 판정에 필요한 값.</summary>
public sealed record Sample(
    int Status, string Session, int CompletedLaps, int CurrentTimeMs, int LastTimeMs,
    int SectorIndex, int LastSectorMs, bool InPitLane, bool IsValidLap,
    string Track, string Car, string Player, int SectorCount = 3,
    float Position = 0, float X = 0, float Z = 0, float Speed = 0, float Gas = 0, float Brake = 0)
{
    public static Sample From(AccSnapshot s) => new(
        s.Status, AccLayout.SessionName(s.Session), s.CompletedLaps, s.CurrentTimeMs, s.LastTimeMs,
        s.SectorIndex, s.LastSectorMs, s.InPitLane || s.InPit, s.IsValidLap,
        s.Track, s.Car, s.Player, s.SectorCount, s.Position, s.X, s.Z, s.SpeedKmh, s.Gas, s.Brake);
}

/// <summary>확정된 랩 하나.</summary>
public sealed record LapRecord(
    DateTime RecordedAt, string Track, string Car, string Session, string Player,
    int LapNumber, int LapTimeMs, int[]? SectorsMs, bool IsValid, bool IsPitLap,
    LapTrace? Trace, int SessionGeneration, OffTrack? OffTrack = null);

/// <summary>
/// 완주하지 않고 다시 시작한 랩 (차고로 돌아가기 등). 랩 시간은 없고, 이탈 위치와 그때까지의 주행 기록을 남긴다.
/// ReachedMs = 다시 시작하기 직전까지 흐른 랩 시간. IsValid = 다시 시작할 때까지 트랙을 벗어나지 않았는지.
/// </summary>
public sealed record AbortedLap(
    DateTime RecordedAt, string Track, string Car, string Session, string Player,
    int LapNumber, int ReachedMs, OffTrack? OffTrack, int SessionGeneration, bool IsValid = false,
    LapTrace? Trace = null);

/// <summary>랩이 무효가 된 순간의 위치 (트랙 이탈 지점): 진행률과 게임 좌표.</summary>
public sealed record OffTrack(float Position, float X, float Z);

/// <summary>
/// 랩 완주 감지 상태 머신. 파이썬 버전(lap_tracker.py)을 옮긴 것으로, 판정 규칙은 같다.
/// 공유 메모리와 분리해 둔 이유: 게임 없이 Sample만 넣어 이 로직을 테스트할 수 있게 하려고.
/// </summary>
public sealed class LapTracker
{
    /// <summary>
    /// completedLaps가 늘어난 뒤 iLastTime이 바뀌기를 기다리는 최대 시간(초).
    /// 두 값이 같은 프레임에 바뀐다는 보장이 없어서, 바로 저장하면 전전 랩 시간을 저장할 수 있다.
    /// </summary>
    public const double PendingTimeout = 1.5;

    /// <summary>
    /// 새 랩이 시작된 직후 이 시간(ms) 동안은 isValidLap을 무시한다.
    /// 결승선을 지난 프레임에 이전 랩의 "무효"가 잠시 남아 있으면 새 랩까지 무효가 되기 때문.
    /// </summary>
    public const int ValidFlagGraceMs = 1000;

    /// <summary>
    /// 랩 시간이 이보다 많이(ms) 되돌아가면 랩이 처음부터 다시 시작된 것으로 본다.
    /// 핫랩은 파라볼리카 앞(몬차)에서 출발해 출발선에서 시간이 0이 되고, 트랙 이탈·차고로 돌아가기도 그 자리로 되돌린다.
    /// 이때 completedLaps는 늘지 않아서, 랩 시간을 봐야 버린 시도와 새 랩을 나눌 수 있다.
    /// </summary>
    public const int RestartDropMs = 500;

    /// <summary>완주할 때 랩 시간이 completedLaps보다 먼저 0이 될 수 있다. 이 시간(초) 안에 완주하면 되돌아가기 전 랩의 완주로 본다.</summary>
    public const double RestartDoneWindow = 1.0;

    /// <summary>다시 시작한 무효 랩을 남기려면 이만큼(ms)은 달렸어야 한다 (출발 직후 튄 값은 무시).</summary>
    public const int AbortMinMs = 3000;

    /// <summary>
    /// 출발선에서 시작한 랩만 "포기한 랩"으로 남긴다. 핫랩의 출발 전 구간(파라볼리카 앞 등)에서 시작한 시도는 랩이 아니다.
    /// 결승선을 지나는 순간 진행률이 0 근처이거나, 아직 1에서 넘어가기 직전일 수 있다.
    /// </summary>
    private static bool AtStartLine(float pos) => pos < 0.1f || pos > 0.99f;

    /// <summary>랩 시간이 되돌아가기 직전의 랩 상태 (되돌아간 게 재시작이 아니었을 때 되살린다).</summary>
    private sealed record Dropped(
        double At, int TimeMs, bool Valid, bool Pit, bool Observed, List<int> Splits, List<TraceSample> Trace, OffTrack? Off,
        float StartPos, int LapNumber, string Track, string Car, string Session, string Player, int Generation, Jump? Jumped);

    /// <summary>
    /// 차가 순간 이동하기 직전의 랩 상태. 핫랩에서 차고로 돌아가면 차는 바로 출발 자리로 옮겨지지만
    /// 랩 시간은 출발선을 지날 때까지(몬차 약 30초) 계속 흐르다가 0이 된다. 버린 랩은 옮겨진 순간에 끝난 것으로 본다.
    /// </summary>
    private sealed record Jump(double At, int TimeMs, bool Valid, bool Pit, bool Observed, OffTrack? Off, int Samples, float X, float Z, float Pos);

    /// <summary>차가 낼 수 있는 가장 빠른 속도(m/s)와 여유(m): 두 번 읽는 사이에 이보다 멀리 가면 순간 이동.</summary>
    private const double JumpMps = 110, JumpMarginM = 60;

    private sealed class Pending
    {
        public int LapNumber; public bool IsValid; public bool IsPit; public List<int> Splits = [];
        public bool Complete; public string Track = "", Car = "", Session = "", Player = "";
        public int SectorCount; public int PrevLastTime; public double Deadline; public int LatestLastTime;
        public List<TraceSample> Trace = []; public int Generation; public OffTrack? Off;
    }

    private (string, string, string)? _key;   // (서킷, 차량, 세션) — 바뀌면 다른 세션
    private int _prevCompleted, _prevSector, _prevCurrentTime, _prevLastTime;
    private bool _lapValid = true, _lapPit, _observedFromStart;
    private float _startPos;                   // 현재 랩이 시작된 곳의 진행률
    private readonly List<AbortedLap> _aborted = [];
    private List<int> _splits = [];           // 현재 랩의 누적 스플릿(ms): [S1 끝, S2 끝, ...]
    private List<TraceSample> _trace = [];    // 현재 랩의 주행 기록 (위치·속도)
    private OffTrack? _off;                    // 현재 랩이 무효가 된 위치
    private Pending? _pending;
    private Dropped? _dropped;
    private Jump? _jump;
    private (double Now, float X, float Z, float Pos)? _at;   // 직전에 읽은 차 위치

    /// <summary>세션이 새로 시작될 때마다 1씩 는다. 저장할 때 세션 행을 나누는 데 쓴다.</summary>
    public int SessionGeneration { get; private set; }

    /// <summary>주행 기록을 모을지 (설정에서 끌 수 있다).</summary>
    public bool CollectTrace { get; set; } = true;

    /// <summary>현재 랩의 누적 스플릿 (화면의 섹터 칸 표시용).</summary>
    public IReadOnlyList<int> CurrentSplits => _splits;

    /// <summary>현재 랩이 지금까지 유효한지 (랩 도중 한 번이라도 무효가 되면 false).</summary>
    public bool CurrentLapValid => _lapValid;
    /// <summary>출발선을 지나기 전 구간(핫랩 출발 자리 등)을 달리는 중인지: 랩 시간과 위치가 맞지 않아 델타를 낼 수 없다.</summary>
    public bool OnRunUp => _jump != null || (_observedFromStart && !AtStartLine(_startPos));
    /// <summary>이번 랩에 피트(차고·피트 레인)를 거쳤는지 (아웃 랩·인 랩).</summary>
    public bool CurrentLapPit => _lapPit;

    /// <summary>그동안 확정된 "트랙 이탈 후 다시 시작한 랩"을 꺼낸다 (꺼낸 것은 지운다).</summary>
    public List<AbortedLap> TakeAborted()
    {
        if (_aborted.Count == 0) return [];
        var list = _aborted.ToList();
        _aborted.Clear();
        return list;
    }

    public void Reset()
    {
        _key = null;
        _prevCompleted = _prevSector = _prevCurrentTime = _prevLastTime = 0;
        _lapValid = true; _lapPit = false; _observedFromStart = false;
        _splits = []; _trace = []; _pending = null; _off = null; _dropped = null; _startPos = 0; _jump = null; _at = null;
    }

    /// <summary>
    /// 되돌아간 시도가 정말 버려졌다고 확정한다 (되살릴 시간이 지났거나, 세션이 끝났거나, 새 시도로 바뀌었을 때).
    /// 시간 없이 "다시 시작한 랩"으로 남긴다 (유효였는지도 함께). 아웃 랩(피트를 거친 랩)은 뺀다.
    /// 레이스는 랩만 다시 시작할 수 없으니, 무효가 아닌데 시간이 되돌아간 건(출발 전 포메이션 랩 등) 남기지 않는다.
    /// </summary>
    private void SettleDropped()
    {
        if (_dropped is not { } d) return;
        _dropped = null;
        // 순간 이동한 뒤의 주행(출발선까지)은 버린 랩의 것이 아니다: 시간·무효·주행 기록을 옮겨지기 직전으로 되돌린다
        if (d.Jumped is { } j)
            d = d with { TimeMs = j.TimeMs, Valid = j.Valid, Pit = j.Pit, Observed = j.Observed, Off = j.Off, Trace = d.Trace.GetRange(0, j.Samples) };
        if (!d.Pit && d.Observed && !(d.Valid && d.Session == "RACE") && d.TimeMs >= AbortMinMs && AtStartLine(d.StartPos))
            _aborted.Add(new AbortedLap(DateTime.Now, d.Track, d.Car, d.Session, d.Player, d.LapNumber, d.TimeMs, d.Off, d.Generation, d.Valid,
                LapTrace.BuildPartial(d.Trace, d.TimeMs)));
    }

    public List<LapRecord> Update(Sample s, double now)
    {
        var output = new List<LapRecord>();
        var key = (s.Track, s.Car, s.Session);

        // 세션 리셋: 서킷/차량/세션이 바뀌거나, 완주 랩 수가 줄면(재시작) 이전 상태를 이어 쓰면 안 된다.
        if (_key != null && (key != _key || s.CompletedLaps < _prevCompleted))
        {
            output.AddRange(Flush());
            Reset();
        }
        if (_dropped is { } old && now - old.At > RestartDoneWindow) SettleDropped();

        if (_key == null)
        {
            Start(s, key);
            return output;
        }

        // 1) 보류 중인 랩 확정
        if (_pending != null)
        {
            _pending.LatestLastTime = s.LastTimeMs;
            if (s.LastTimeMs != _pending.PrevLastTime || now >= _pending.Deadline)
            {
                var rec = FinalizeLap(_pending, s.LastTimeMs);
                _pending = null;
                if (rec != null) output.Add(rec);
            }
        }

        bool lapDone = s.CompletedLaps > _prevCompleted;

        // 완주 없이 랩 시간만 되돌아갔다: 버린 시도의 무효·섹터·주행 기록을 새 랩에 물려주지 않는다
        // 메뉴로 나가면서 시간이 0이 된 건 다시 시작이 아니다
        if (!lapDone && s.CurrentTimeMs < _prevCurrentTime - RestartDropMs && s.Status == AccLayout.StatusOff)
            BeginLap(s, observed: false);
        else if (!lapDone && s.CurrentTimeMs < _prevCurrentTime - RestartDropMs)
        {
            SettleDropped();   // 앞서 되돌아간 시도가 아직 남아 있으면 그건 버려진 것으로 확정
            _dropped = new Dropped(now, _prevCurrentTime, _lapValid, _lapPit, _observedFromStart, _splits, _trace, _off,
                _startPos, _prevCompleted + 1, s.Track, s.Car, s.Session, s.Player, SessionGeneration, _jump);
            BeginLap(s, observed: s.CurrentTimeMs is >= 0 and < 2000);
        }
        // 되돌아간 게 재시작이 아니었다: 바로 뒤에 완주했거나(게임 값이 한 프레임 어긋남), 시간이 잠깐 튀었다가 제자리로 왔다
        else if (_dropped is { } d && (lapDone ? now - d.At <= RestartDoneWindow
                                               : s.CurrentTimeMs >= d.TimeMs && s.CurrentTimeMs - _prevCurrentTime > RestartDropMs
                                                 && now - d.At <= RestartDoneWindow))
        {
            (_lapValid, _lapPit, _observedFromStart, _splits, _trace, _off, _startPos) = (d.Valid, d.Pit, d.Observed, d.Splits, d.Trace, d.Off, d.StartPos);
            _dropped = null;
        }
        else if (!lapDone) WatchJump(s, now);
        _at = (now, s.X, s.Z, s.Position);

        // 2) 섹터 통과 (랩 완주와 같은 프레임이면 섹터 0으로 돌아가므로 여기서는 빼고 처리)
        if (!lapDone && s.SectorIndex == _prevSector + 1)
            RecordSplit(_prevSector, s);

        // 3) 랩 완주: completedLaps 증가가 가장 확실한 신호
        if (lapDone)
        {
            if (_pending != null)
            {
                var rec = FinalizeLap(_pending, _pending.LatestLastTime);
                if (rec != null) output.Add(rec);
            }
            _pending = new Pending
            {
                LapNumber = s.CompletedLaps, IsValid = _lapValid, IsPit = _lapPit, Splits = [.. _splits],
                Complete = _observedFromStart, Track = s.Track, Car = s.Car, Session = s.Session, Player = s.Player,
                SectorCount = s.SectorCount, PrevLastTime = _prevLastTime, Deadline = now + PendingTimeout,
                LatestLastTime = s.LastTimeMs, Trace = _trace, Generation = SessionGeneration, Off = _off,
            };
            if (s.LastTimeMs != _prevLastTime)
            {
                var rec = FinalizeLap(_pending, s.LastTimeMs);
                _pending = null;
                if (rec != null) output.Add(rec);
            }
            // 새 랩 시작: 이번 랩은 처음부터 보고 있으므로 섹터·주행 기록 계산이 가능하다
            BeginLap(s, observed: true);
            _dropped = null;
        }
        else
        {
            // isValidLap은 "현재 랩" 상태만 보여 준다. 랩 도중 한 번이라도 0이면 그 랩 전체가 무효.
            if (s.CurrentTimeMs >= ValidFlagGraceMs && !s.IsValidLap)
            {
                // 무효가 된 첫 순간의 위치를 남긴다 (트랙 이탈이 잦은 곳을 지도에 보여 주려고)
                if (_lapValid && _observedFromStart && (s.X != 0 || s.Z != 0)) _off = new OffTrack(s.Position, s.X, s.Z);
                _lapValid = false;
            }
            // 피트 레인을 한 번이라도 지난 랩은 아웃/인 랩이라 기록 비교에서 뺀다.
            if (s.InPitLane) _lapPit = true;
        }

        if (CollectTrace && _observedFromStart && s.Status == AccLayout.StatusLive)
            _trace.Add(new TraceSample(s.Position, s.CurrentTimeMs, s.X, s.Z, s.Speed, s.Gas, s.Brake));

        _prevCompleted = s.CompletedLaps;
        _prevSector = s.SectorIndex;
        _prevCurrentTime = s.CurrentTimeMs;
        _prevLastTime = s.LastTimeMs;
        return output;
    }

    /// <summary>메뉴로 나가거나 게임이 꺼질 때, 보류 중인 랩을 마지막으로 본 값으로 확정한다.</summary>
    public List<LapRecord> Flush()
    {
        SettleDropped();
        if (_pending == null) return [];
        var p = _pending;
        _pending = null;
        var rec = FinalizeLap(p, p.LatestLastTime);
        return rec == null ? [] : [rec];
    }

    /// <summary>차가 순간 이동했으면 그 직전의 랩 상태를 적어 둔다. 위치 값이 잠깐 튀었다가 제자리로 오면 없던 일로 한다.</summary>
    private void WatchJump(Sample s, double now)
    {
        if (_at is not { } p || (p.X == 0 && p.Z == 0) || (s.X == 0 && s.Z == 0)) return;
        // 게임이 잠깐 끊기면 그동안 간 거리가 한꺼번에 들어온다. 그때는 랩 시간도 같이 뛰므로 둘 중 긴 쪽으로 따진다
        if (!Far(s, p.X, p.Z, p.Pos, Math.Max(now - p.Now, (s.CurrentTimeMs - _prevCurrentTime) / 1000.0))) return;
        if (_jump == null) _jump = new Jump(p.Now, _prevCurrentTime, _lapValid, _lapPit, _observedFromStart, _off, _trace.Count, p.X, p.Z, p.Pos);
        else if (now - _jump.At <= RestartDoneWindow
                 && !Far(s, _jump.X, _jump.Z, _jump.Pos, Math.Max(now - _jump.At, (s.CurrentTimeMs - _jump.TimeMs) / 1000.0))) _jump = null;
    }

    /// <summary>그 시간(초)에 달려서 갈 수 없는 곳인지: 좌표로 너무 멀거나, 트랙을 거꾸로 1% 넘게 돌아갔다.</summary>
    private static bool Far(Sample s, float x, float z, float pos, double seconds)
    {
        double dx = s.X - x, dz = s.Z - z, dp = s.Position - pos;
        dp -= Math.Round(dp);   // 출발선을 넘는 것(0.99 → 0.01)은 앞으로 간 것
        return Math.Sqrt(dx * dx + dz * dz) > JumpMarginM + JumpMps * seconds || dp < -0.01 - 0.005 * seconds;
    }

    /// <summary>현재 랩을 처음부터 새로 센다.</summary>
    private void BeginLap(Sample s, bool observed)
    {
        _lapValid = true;
        _lapPit = s.InPitLane;
        _splits = [];
        _trace = [];
        _off = null;
        _observedFromStart = observed;
        _startPos = s.Position;
        _jump = null;
    }

    private void Start(Sample s, (string, string, string) key)
    {
        _key = key;
        SessionGeneration++;
        _prevCompleted = s.CompletedLaps;
        _prevSector = s.SectorIndex;
        _prevCurrentTime = s.CurrentTimeMs;
        _prevLastTime = s.LastTimeMs;
        _lapPit = s.InPitLane;
        _startPos = s.Position;
        // 랩 도중에 켰다면 앞쪽 섹터와 유효 여부를 놓쳤으므로 "불완전". 랩 시작 직후(섹터 0, 2초 이내)는 인정.
        _observedFromStart = s.SectorIndex == 0 && s.CurrentTimeMs is >= 0 and < 2000;
        _lapValid = s.IsValidLap || s.CurrentTimeMs < ValidFlagGraceMs;
        _splits = [];
        _trace = [];
        _off = null;
        _jump = null;
        _at = null;
    }

    /// <summary>
    /// 섹터가 끝났을 때 누적 스플릿을 저장한다.
    /// lastSectorTime이 "그 섹터만의 시간"인지 "랩 시작부터의 누적"인지는 버전마다 다르게 보고된다.
    /// 그래서 직접 잰 근사 누적값(직전 iCurrentTime)과 비교해 더 가까운 해석을 고른다.
    /// 근사값만 쓰지 않는 이유: 폴링 간격만큼 오차가 생기기 때문(게임 값은 ms 단위로 정확).
    /// </summary>
    private void RecordSplit(int finishedSector, Sample s)
    {
        if (_splits.Count != finishedSector)
        {
            // 앞 섹터를 놓쳤다면 누적값이 틀어지므로 이번 랩 섹터는 포기한다.
            _observedFromStart = false;
            return;
        }
        int approxCum = _prevCurrentTime;
        int prevCum = _splits.Count > 0 ? _splits[^1] : 0;
        int raw = s.LastSectorMs;
        int cum;
        if (raw <= 0 || raw == AccLayout.InvalidTime) cum = approxCum;
        else if (finishedSector == 0) cum = raw;   // 첫 섹터는 두 해석이 같다
        else if (Math.Abs(raw - approxCum) <= Math.Abs(prevCum + raw - approxCum)) cum = raw;
        else cum = prevCum + raw;
        _splits.Add(cum);
    }

    private static LapRecord? FinalizeLap(Pending p, int lapTimeMs)
    {
        // 랩타임이 없거나(INT_MAX) 0이면 실제 랩이 아니다 (세션 시작 직후 등).
        if (lapTimeMs <= 0 || lapTimeMs == AccLayout.InvalidTime) return null;
        int[]? sectors = null;
        if (p.Complete && p.Splits.Count == p.SectorCount - 1)
        {
            // 마지막 섹터는 따로 알려 주지 않으므로 "랩타임 - 마지막 스플릿"으로 구한다.
            var cums = p.Splits.Append(lapTimeMs).ToArray();
            sectors = new int[cums.Length];
            sectors[0] = cums[0];
            for (int i = 1; i < cums.Length; i++) sectors[i] = cums[i] - cums[i - 1];
            if (sectors.Any(x => x <= 0)) sectors = null;  // 어긋났다면 틀린 값을 저장하느니 비운다
        }
        var trace = p.Complete ? LapTrace.Build(p.Trace, lapTimeMs) : null;
        return new LapRecord(DateTime.Now, p.Track, p.Car, p.Session, p.Player, p.LapNumber, lapTimeMs,
            sectors, p.IsValid, p.IsPit, trace, p.Generation, p.IsValid ? null : p.Off);
    }
}
