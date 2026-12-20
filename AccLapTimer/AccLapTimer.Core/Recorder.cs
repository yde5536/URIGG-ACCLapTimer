using System.Diagnostics;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

public enum GameState { Waiting, Menu, Replay, Live, Pause }

/// <summary>화면에 보여 줄 실시간 상태 (기록 스레드가 만들고 화면이 읽는다. 바뀌지 않는 객체라 스레드 사이에 안전).</summary>
public sealed record LiveState(
    GameState State, string Track = "", string Car = "", string Session = "", string Tyre = "",
    int LapNumber = 0, int CurrentMs = 0, int SectorIndex = 0, int[]? Splits = null, bool LapValid = true,
    float? DeltaMs = null, int?[]? PbSectors = null, long? SessionId = null, float Position = 0,
    int RacePosition = 0, string Driver = "", bool PitLap = false, bool Rally = false);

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
    private readonly RallyAdapter _rally;
    private bool _isRally;          // 아세토코르사 랠리(acr.exe)가 켜져 있다
    private double _nextGameCheck;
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

    public Recorder(LapStore store)
    {
        _store = store;
        _rally = new RallyAdapter(store.RallyLength, store.SetRallyLength);
    }

    /// <summary>
    /// 랠리가 켜져 있는지. 공유 메모리 이름이 ACC와 같아서 실행 중인 프로그램으로 가른다.
    /// ACC_GAME=rally 는 테스트용 (가짜 ACC로 랠리 측정 기록을 재생할 때).
    /// </summary>
    private static bool RallyRunning()
    {
        if (Environment.GetEnvironmentVariable("ACC_GAME") is { } g) return g == "rally";
        var ps = Process.GetProcessesByName(Rally.ProcessName);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    public LiveState State => _state;

    /// <summary>주행 중(주행·일시정지)일 때의 차 상태 (휴대폰 대시보드용). 그 밖에는 null.</summary>
    public AccTelemetry? Telemetry => _tele;

    /// <summary>주행 기록(도미넌스용)을 모으고 저장할지.</summary>
    public bool SaveTraces { get => _tracker.CollectTrace; set => _tracker.CollectTrace = value; }

    /// <summary>트랙을 벗어난 뒤 다시 시작한 랩이 남겨질 때 (기록 스레드에서 호출된다).</summary>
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
        double lastChange = 0;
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
                }

                var snap = _shm.Read();
                if (now >= _nextGameCheck)
                {
                    _nextGameCheck = now + 3;
                    bool rally = RallyRunning();
                    if (rally != _isRally)
                    {
                        // 게임이 바뀌면 이어 쓰던 랩을 정리한다
                        Save(_tracker.Flush());
                        _tracker.Reset();
                        _isRally = _tracker.RallyMode = rally;
                    }
                }
                if (_isRally) snap = _rally.Convert(snap, now);

                // 2. 게임 종료 감지: packetId가 멈췄는지 (ACC는 일시정지 중에 멈추는 게 정상이라 제외.
                //    랠리는 일시정지에도 physics가 계속 갱신되므로 둘 다 멈추면 꺼진 것)
                var ids = (snap.PhysicsPacket, snap.GraphicsPacket);
                if (ids != lastIds) { lastIds = ids; lastChange = now; }
                else if (now - lastChange > StaleSeconds && (snap.Status != AccLayout.StatusPause || _isRally))
                {
                    Save(_tracker.Flush());
                    _tracker.Reset();
                    wasLive = false;
                    _shm.Close();   // 닫아야 다음 TryOpen()으로 게임이 다시 켜졌는지 알 수 있다
                    continue;
                }

                var sample = Sample.From(snap);
                // 3. 실제 주행(LIVE)이나 일시정지 중에만 랩을 추적한다
                if (snap.Status is AccLayout.StatusLive or AccLayout.StatusPause)
                {
                    Save(_tracker.Update(sample, now));
                    wasLive = true;
                    _state = BuildState(snap);
                    _tele = snap.Tele;
                    if (!Sleep(PollMs)) break;
                }
                else
                {
                    // 메뉴·리플레이에서는 기록하지 않는다 (리플레이를 랩으로 저장하면 중복된다).
                    // 다만 결승선 통과 직후 바로 메뉴로 나가면 완주를 못 볼 수 있어, 메뉴로 바뀐 첫 값을 한 번 반영한다.
                    if (snap.Status == AccLayout.StatusOff && wasLive) Save(_tracker.Update(sample, now));
                    Save(_tracker.Flush());
                    _tracker.Reset();
                    wasLive = false;
                    _state = new LiveState(snap.Status == AccLayout.StatusReplay ? GameState.Replay : GameState.Menu, Rally: _isRally);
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

    private LiveState BuildState(AccSnapshot s)
    {
        if (_pbKey != (s.Track, s.Car)) LoadPb(s.Track, s.Car);
        float? delta = null;
        // 피트에 있거나 이번 랩에 피트를 거쳤으면(아웃 랩·인 랩) 델타를 내지 않는다:
        // 차고에 서 있어도 랩 시간은 흐르므로 델타가 1초에 1초씩 커지기만 해서 의미가 없다
        bool pit = s.InPit || s.InPitLane || _tracker.CurrentLapPit;
        // 실시간 델타: 지금 위치에서 개인 최고 랩은 몇 ms에 지나갔는지와 비교 (결승선 근처는 값이 튀어 뺀다)
        if (!pit && _pbTrace != null && s.Position is > 0.02f and < 0.98f && s.CurrentTimeMs > 0)
            delta = s.CurrentTimeMs - _pbTrace.TimeAt(s.Position);
        _sessionIds.TryGetValue(_tracker.SessionGeneration, out var sid);
        return new LiveState(
            s.Status == AccLayout.StatusPause ? GameState.Pause : GameState.Live,
            s.Track, s.Car, AccLayout.SessionName(s.Session), s.Tyre,
            s.CompletedLaps + 1, s.CurrentTimeMs, s.SectorIndex, [.. _tracker.CurrentSplits], _tracker.CurrentLapValid,
            delta, _pb?.Sectors, sid == 0 ? null : sid, s.Position,
            s.RacePosition, s.Surname.Length > 0 ? s.Surname : s.Player, pit, _isRally);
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
        foreach (var a in _tracker.TakeAborted())
        {
            long asid = SessionFor(a.SessionGeneration, a.RecordedAt.AddMilliseconds(-a.ReachedMs), a.Track, a.Car, a.Session);
            _store.InsertAbort(a, asid);
            LapAborted?.Invoke(a);
        }
        foreach (var rec in records)
        {
            var r = rec;
            // 랠리 첫 완주는 스테이지 길이를 몰라 섹터를 못 쟀다: 주행 기록에서 거리 3등분 지점의 시간으로 구한다
            if (r.SectorsMs == null && r.Trace != null && Rally.IsRally(r.Track))
            {
                int a = (int)Math.Round(r.Trace.TimeAt(1 / 3f)), b = (int)Math.Round(r.Trace.TimeAt(2 / 3f));
                if (a > 0 && b > a && r.LapTimeMs > b) r = r with { SectorsMs = [a, b - a, r.LapTimeMs - b] };
            }
            // 세션은 첫 랩이 저장될 때 만든다 (랩 없이 끝난 세션은 남기지 않는다). 시작 시각은 첫 랩이 시작된 때.
            long sid = SessionFor(r.SessionGeneration, r.RecordedAt.AddMilliseconds(-r.LapTimeMs), r.Track, r.Car, r.Session);
            // 신기록 판정은 저장하기 "전"의 최고 기록과 비교해야 한다.
            var prev = _store.BestLap(r.Track, r.Car);
            long id = _store.InsertLap(r, sid, SaveTraces);
            bool clean = r.IsValid && !r.IsPitLap;
            bool pb = clean && (prev == null || r.LapTimeMs < prev.LapTimeMs);
            if (pb) _pbKey = null;   // 다음 상태 계산 때 새 개인 최고(와 주행 기록)를 다시 불러온다
            LapSaved?.Invoke(new LapSaved(r, id, sid, prev?.LapTimeMs, pb));
        }
    }
}
