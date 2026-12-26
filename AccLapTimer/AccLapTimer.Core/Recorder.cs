using System.Diagnostics;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

public enum GameState { Waiting, Menu, Replay, Live, Pause }

/// <summary>화면에 보여 줄 실시간 상태 (기록 스레드가 만들고 화면이 읽는다. 바뀌지 않는 객체라 스레드 사이에 안전).</summary>
public sealed record LiveState(
    GameState State, string Track = "", string Car = "", string Session = "", string Tyre = "",
    int LapNumber = 0, int CurrentMs = 0, int SectorIndex = 0, int[]? Splits = null, bool LapValid = true,
    float? DeltaMs = null, int?[]? PbSectors = null, long? SessionId = null, float Position = 0,
    int RacePosition = 0, string Driver = "", bool PitLap = false, FuelPlan? Fuel = null, string Game = "", string Mode = "auto");

/// <summary>랩 하나가 저장됐을 때 화면에 알려 주는 내용.</summary>
public sealed record LapSaved(LapRecord Record, long LapId, long SessionId, int? PrevBestMs, bool IsPersonalBest);

/// <summary>
/// 게임을 감시하는 기록기. 별도 스레드에서 공유 메모리를 읽어 랩을 판정·저장한다.
/// 화면과 분리한 이유: 화면이 바쁘거나 멈춰도 1초에 50번 읽는 기록이 밀리지 않게 하려고.
/// </summary>
public sealed class Recorder : IDisposable
{
    public const int PollMs = 20;                  // 50Hz: 섹터 통과 시점 오차가 작고 CPU 부담은 거의 없다
    public const int ReconnectMs = 2000;           // 게임이 꺼져 있을 때 재연결 간격
    public const double StaleSeconds = 5;          // packetId가 이만큼 멈추면 게임이 꺼진 것으로 본다

    private readonly LapStore _store;
    private readonly AccSharedMemory _shm = new();
    private readonly LapTracker _tracker = new();
    private readonly ConditionMeter _meter = new();
    private readonly FuelMeter _fuel = new();
    private (string, string, int)? _fuelKey;
    private (float? PerLap, int? LapMs) _fuelPast;
    private readonly Dictionary<int, long> _sessionIds = [];   // 추적기의 세션 번호 → DB 세션 id
    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;
    private volatile LiveState _state = new(GameState.Waiting);
    private volatile AccTelemetry? _tele;

    // 실시간 델타용: 지금 서킷·차량의 개인 최고와 그 주행 기록
    private (string, string)? _pbKey;
    private LapRow? _pb;
    private LapTrace? _pbTrace;
    private volatile bool _dataChanged;
    // 아직 저장하지 못한 랩: 저장하다 오류가 나면(디스크가 가득 참, 파일이 잠김 등) 버리지 않고 다음 차례에 다시 저장한다
    private readonly Queue<AbortedLap> _unsavedAborts = new();
    private readonly Queue<(LapRecord Lap, LapConditions? Cond)> _unsavedLaps = new();

    // 게임: 두 게임의 공유 메모리 이름이 같아서, 열 때 실행 중인 프로그램을 보고 정한다 (설정에서 직접 고를 수도 있다)
    private Game? _detected;
    private string? _acRoot;                 // AC1 설치 폴더 (차·서킷 이름을 읽는다)
    private (string, string)? _namesKey;     // 이름을 읽어 본 서킷·차량
    private AcDiagnostics? _diag;

    public Recorder(LapStore store) => _store = store;

    public LiveState State => _state with { Mode = GameMode };

    /// <summary>게임 고르기: "auto"(실행 중인 프로그램으로), "acc", "ac".</summary>
    public string GameMode { get; set; } = "auto";

    /// <summary>AC1 차·서킷 이름을 새로 읽었을 때 (기록 스레드에서 호출된다).</summary>
    public event Action? NamesLearned;

    /// <summary>지금 읽을 게임: 설정에서 고른 것, 자동이면 감지한 것 (못 찾으면 ACC).</summary>
    private Game CurrentGame => GameMode switch { "ac" => Game.Ac, "acc" => Game.Acc, _ => _detected ?? Game.Acc };

    private static string GameId(Game g) => g == Game.Ac ? "ac" : "acc";

    /// <summary>실행 중인 게임 찾기: AC1 = acs.exe, ACC = AC2-Win64-Shipping.exe. AC1이면 설치 폴더도.</summary>
    private static (Game? Game, string? AcRoot) DetectGame()
    {
        foreach (var name in new[] { "acs", "acs_x86" })
        {
            var ps = Process.GetProcessesByName(name);
            try
            {
                if (ps.Length == 0) continue;
                string? root = null;
                try { root = Path.GetDirectoryName(ps[0].MainModule?.FileName); } catch (Exception) { }
                return (Game.Ac, root);
            }
            finally { foreach (var p in ps) p.Dispose(); }
        }
        var acc = Process.GetProcessesByName("AC2-Win64-Shipping");
        foreach (var p in acc) p.Dispose();
        return (acc.Length > 0 ? Game.Acc : null, null);
    }

    /// <summary>주행 중(주행·일시정지)일 때의 차 상태 (휴대폰 대시보드용). 그 밖에는 null.</summary>
    public AccTelemetry? Telemetry => _tele;

    /// <summary>주행 기록(도미넌스용)을 모으고 저장할지.</summary>
    public bool SaveTraces { get => _tracker.CollectTrace; set => _tracker.CollectTrace = value; }

    /// <summary>레이스 연료 계산에 더할 여유 랩.</summary>
    public int FuelSpare { get; set; } = 1;

    /// <summary>완주하지 않고 다시 시작한 랩이 남겨질 때 (기록 스레드에서 호출된다).</summary>
    public event Action<AbortedLap>? LapAborted;

    /// <summary>랩이 저장될 때 (기록 스레드에서 호출된다).</summary>
    public event Action<LapSaved>? LapSaved;

    /// <summary>오류가 났을 때 (기록 스레드에서 호출된다).</summary>
    public event Action<Exception>? Error;

    /// <summary>
    /// 기록이 밖에서 지워졌다고 알린다 (세션 삭제). 기록기 스레드가 다음 차례에
    /// 없어진 세션 번호를 잊고(다음 랩은 새 세션으로 저장) 개인 최고 기준을 다시 불러온다.
    /// </summary>
    public void DataChanged() => _dataChanged = true;

    private void ApplyDataChange()
    {
        if (!_dataChanged) return;
        _dataChanged = false;
        foreach (var (gen, sid) in _sessionIds.ToList())
            if (!_store.SessionExists(sid)) _sessionIds.Remove(gen);
        _pbKey = null;
    }

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "ACC 기록기" };
        _thread.Start();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _thread?.Join(2000);
        _shm.Dispose();
    }

    private bool Sleep(int ms) => !_cts.Token.WaitHandle.WaitOne(ms);

    private void Run()
    {
        var clock = Stopwatch.StartNew();
        (int, int)? lastIds = null;
        double lastChange = 0, lastProbe = 0;
        bool wasLive = false;

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                double now = clock.Elapsed.TotalSeconds;
                ApplyDataChange();

                // 1. 게임 연결: 꺼져 있으면 기다렸다가 켜지면 자동 연결
                if (!_shm.IsOpen)
                {
                    if (!_shm.TryOpen())
                    {
                        _state = new LiveState(GameState.Waiting);
                        _tele = null;
                        if (!Sleep(ReconnectMs)) break;
                        continue;
                    }
                    lastIds = null;
                    lastChange = now;
                    (_detected, _acRoot) = DetectGame();
                    _namesKey = null;
                }

                var game = CurrentGame;
                var snap = _shm.Read(game);

                // 2. 게임 종료 감지: packetId가 멈췄는지 (일시정지 중에는 멈추는 게 정상이라 제외)
                var ids = (snap.PhysicsPacket, snap.GraphicsPacket);
                if (ids != lastIds) { lastIds = ids; lastChange = now; }
                else if (now - lastChange > StaleSeconds && (snap.Status != AccLayout.StatusPause || GameGone(now, ref lastProbe)))
                {
                    Save(_tracker.Flush());
                    _tracker.Reset();
                    _meter.Reset();
                    wasLive = false;
                    _shm.Close();   // 닫아야 다음 TryOpen()으로 게임이 다시 켜졌는지 알 수 있다
                    continue;
                }

                var sample = Sample.From(snap);
                // 3. 실제 주행(LIVE)이나 일시정지 중에만 랩을 추적한다
                if (snap.Status is AccLayout.StatusLive or AccLayout.StatusPause)
                {
                    _meter.Update(snap, now);
                    Save(_tracker.Update(sample, now));
                    wasLive = true;
                    if (game == Game.Ac) AcExtras(snap, now);
                    _state = BuildState(snap);
                    _tele = snap.Tele;
                    if (!Sleep(PollMs)) break;
                }
                else
                {
                    // 메뉴·리플레이에서는 기록하지 않는다 (리플레이를 랩으로 저장하면 중복된다).
                    // 다만 결승선 통과 직후 바로 메뉴로 나가면 완주를 못 볼 수 있어, 메뉴로 바뀐 첫 값을 한 번 반영한다.
                    if (snap.Status == AccLayout.StatusOff && wasLive) { _meter.Update(snap, now); Save(_tracker.Update(sample, now)); }
                    Save(_tracker.Flush());
                    _tracker.Reset();
                    _meter.Reset();
                    wasLive = false;
                    _state = new LiveState(snap.Status == AccLayout.StatusReplay ? GameState.Replay : GameState.Menu, Game: GameId(game));
                    _tele = null;
                    if (!Sleep(500)) break;
                }
            }
            catch (Exception ex)
            {
                // 한 번의 오류로 기록기가 멈추지 않게 한다 (DB 잠김 등). 알리고 잠시 쉬었다가 계속.
                Error?.Invoke(ex);
                if (!Sleep(1000)) break;
            }
        }
    }

    /// <summary>
    /// 일시정지 중에 게임이 꺼졌는지. 우리가 쥐고 있는 동안은 게임이 꺼져도 옛 값이 남아 계속 "일시정지"로 보이므로,
    /// 몇 초마다 놓았다가 다시 열어 본다: 게임이 켜져 있으면 바로 다시 열린다.
    /// </summary>
    private bool GameGone(double now, ref double lastProbe)
    {
        if (now - lastProbe < StaleSeconds) return false;
        lastProbe = now;
        _shm.Close();
        return !_shm.TryOpen();
    }

    private LiveState BuildState(AccSnapshot s)
    {
        if (_pbKey != (s.Track, s.Car)) LoadPb(s.Track, s.Car);
        float? delta = null;
        // 피트에 있거나 이번 랩에 피트를 거쳤으면(아웃 랩·인 랩) 델타를 내지 않는다:
        // 차고에 서 있어도 랩 시간은 흐르므로 델타가 1초에 1초씩 커지기만 해서 의미가 없다
        bool pit = s.InPit || s.InPitLane || _tracker.CurrentLapPit;
        // 실시간 델타: 지금 위치에서 개인 최고 랩은 몇 ms에 지나갔는지와 비교 (결승선 근처는 값이 튀어 뺀다)
        if (!pit && !_tracker.OnRunUp && _pbTrace != null && s.Position is > 0.02f and < 0.98f && s.CurrentTimeMs > 0)
            delta = s.CurrentTimeMs - _pbTrace.TimeAt(s.Position);
        _sessionIds.TryGetValue(_tracker.SessionGeneration, out var sid);
        return new LiveState(
            s.Status == AccLayout.StatusPause ? GameState.Pause : GameState.Live,
            s.Track, s.Car, AccLayout.SessionName(s.Session), s.Tyre,
            s.CompletedLaps + 1, s.CurrentTimeMs, s.SectorIndex, [.. _tracker.CurrentSplits], _tracker.CurrentLapValid,
            delta, _pb?.Sectors, sid == 0 ? null : sid, s.Position,
            s.RacePosition, s.Surname.Length > 0 ? s.Surname : s.Player, pit, Fuel(s), GameId(s.Game));
    }

    /// <summary>레이스에서만: 완주까지 필요한 연료.</summary>
    private FuelPlan? Fuel(AccSnapshot s)
    {
        if (AccLayout.SessionName(s.Session) != "RACE" || s.Tele is not { } t) return null;
        bool byLaps = t.RaceLaps > 0 && !(t.SessionLeftMs > 0);                // AC1: 시간이 아니라 랩 수로 정한 레이스
        if (!byLaps && s.CompletedLaps == 0 && !(t.SessionLeftMs > 0)) return null;      // 시작 전: 남은 시간이 아직 없다
        int gen = _tracker.SessionGeneration;
        if (_fuelKey != (s.Track, s.Car, gen)) { _fuelPast = _store.FuelBase(s.Track, s.Car); _fuelKey = (s.Track, s.Car, gen); }
        float per = _fuel.PerLap(gen, t.FuelPerLap, _fuelPast.PerLap); int ms = _fuel.LapMs(gen, _fuelPast.LapMs, t.EstimatedMs);
        return byLaps ? FuelPlan.ForLaps(t.Fuel, per, ms, t.RaceLaps - s.CompletedLaps, s.Position, FuelSpare)
            : FuelPlan.Build(t.Fuel, per, ms, Math.Max(0, t.SessionLeftMs), s.Position, FuelSpare);
    }

    /// <summary>AC1 주행 중에만: 처음 보는 차·서킷 이름 읽기, 진단 기록 남기기.</summary>
    private void AcExtras(AccSnapshot s, double now)
    {
        if (s.Track.Length > 0 && _namesKey != (s.Track, s.Car))
        {
            _namesKey = (s.Track, s.Car);
            if (_acRoot == null) (_, _acRoot) = DetectGame();
            // 시험용: 가짜 게임 폴더
            if (ContentNames.Learn(_store, Environment.GetEnvironmentVariable("ACC_AC_ROOT") ?? _acRoot, s.Track, s.Car)) NamesLearned?.Invoke();
        }
        _diag ??= new AcDiagnostics(Path.GetDirectoryName(_store.Path)!);
        _diag.Add(s, _tracker.CurrentLapValid, now);
    }

    private void LoadPb(string track, string car)
    {
        _pbKey = (track, car);
        _pb = _store.BestLap(track, car);
        var withTrace = _store.BestLapWithTrace(track, car);
        _pbTrace = withTrace == null ? null : _store.LoadTrace(withTrace.Id);
    }

    /// <summary>추적기의 세션 번호에 맞는 DB 세션 (없으면 만든다: 랩이나 포기한 랩이 처음 남을 때).</summary>
    private long SessionFor(int generation, DateTime startedAt, string track, string car, string session)
    {
        if (!_sessionIds.TryGetValue(generation, out var sid))
        {
            sid = _store.CreateSession(startedAt, track, car, session);
            _sessionIds[generation] = sid;
        }
        return sid;
    }

    private void Save(List<LapRecord> records)
    {
        // 포기한 랩은 완주한 랩보다 먼저 일어난 일이라 먼저 남긴다
        foreach (var a in _tracker.TakeAborted()) _unsavedAborts.Enqueue(a);
        foreach (var r in records)
        {
            var cond = _meter.For(r.LapNumber);
            _fuel.Add(r, cond);
            _unsavedLaps.Enqueue((r, cond));
        }
        while (_unsavedAborts.TryPeek(out var a))
        {
            long asid = SessionFor(a.SessionGeneration, a.RecordedAt.AddMilliseconds(-a.ReachedMs), a.Track, a.Car, a.Session);
            _store.InsertAbort(a, asid, SaveTraces);
            _unsavedAborts.Dequeue();
            LapAborted?.Invoke(a);
        }
        while (_unsavedLaps.TryPeek(out var next))
        {
            var r = next.Lap;
            // 세션은 첫 랩이 저장될 때 만든다 (랩 없이 끝난 세션은 남기지 않는다). 시작 시각은 첫 랩이 시작된 때.
            long sid = SessionFor(r.SessionGeneration, r.RecordedAt.AddMilliseconds(-r.LapTimeMs), r.Track, r.Car, r.Session);
            // 신기록 판정은 저장하기 "전"의 최고 기록과 비교해야 한다.
            var prev = _store.BestLap(r.Track, r.Car);
            long id = _store.InsertLap(r, sid, SaveTraces, next.Cond);
            _unsavedLaps.Dequeue();
            bool clean = r.IsValid && !r.IsPitLap;
            bool pb = clean && (prev == null || r.LapTimeMs < prev.LapTimeMs);
            if (pb) _pbKey = null;   // 다음 상태 계산 때 새 개인 최고(와 주행 기록)를 다시 불러온다
            LapSaved?.Invoke(new LapSaved(r, id, sid, prev?.LapTimeMs, pb));
        }
    }
}
