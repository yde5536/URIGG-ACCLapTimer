using System.Globalization;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 아세토코르사 랠리(acr.exe). 공유 메모리 이름과 구조는 ACC와 같지만, 채워 주는 값이 다르다 (2026-12 측정).
///   주는 것: 현재 시간 "글자"(graphics 12), 달린 거리(156), 차 좌표(256), physics 전부, 차 이름(static 68)·스테이지 이름(static 134, 게임 언어로)
///   안 주는 것: 상태 · 세션 · 완주 수 · 숫자 시간 · 직전/최고 기록 · 진행률 · 섹터 · 유효 여부 (모두 0)
/// 그래서 RallyAdapter가 글자와 거리의 변화로 출발 · 결승 · 재시작 · 일시정지를 알아내,
/// ACC 스냅샷 모양(스테이지 1회 = 랩 1개)으로 바꿔 LapTracker에 넣는다. 나머지(저장 · 화면)는 ACC와 같다.
/// </summary>
public static class Rally
{
    /// <summary>랠리 스테이지 · 차 id 앞에 붙인다. ACC 기록과 섞이지 않게.</summary>
    public const string Prefix = "rally:";

    /// <summary>랠리 게임 실행 파일 이름 (.exe 뺀 것).</summary>
    public const string ProcessName = "acr";

    public static bool IsRally(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>"04:24.273" · "1:02:03.456" → ms. 읽을 수 없으면 null.</summary>
    public static int? ParseTime(string s)
    {
        if (s.Length == 0) return null;
        var parts = s.Split(':');
        double total = 0;
        foreach (var p in parts)
        {
            if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0) return null;
            total = total * 60 + v;
        }
        return (int)Math.Round(total * 1000);
    }

    /// <summary>
    /// 주행 기록의 진행률을 결승까지 간 거리로 0~1에 맞춘다: 결승 직전(시간이 랩타임보다 작은) 가장 먼 점이 1.
    /// 결승 뒤 시간이 멈춘 채 더 간 점(시간 = 랩타임)은 기준에서 뺀다.
    /// </summary>
    public static List<TraceSample> Normalize(List<TraceSample> raw, int lapTimeMs)
    {
        float max = 0;
        foreach (var s in raw) if (s.TimeMs > 0 && s.TimeMs < lapTimeMs && s.Position > max) max = s.Position;
        if (max <= 0) return raw;
        return [.. raw.Select(s => s with { Position = s.Position / max })];
    }
}

/// <summary>
/// 랠리 공유 메모리 값을 ACC 스냅샷 모양으로 바꾼다 (기록 스레드 하나에서만 쓴다).
///   스테이지에 들어감: 시간 글자 "00:00.000" (메뉴에서는 빈 글자)
///   출발: 시간이 0에서 흐르기 시작
///   결승: 화면 값은 계속 갱신되는데 시간 글자만 멈춤 (차는 결승선을 지나 계속 달린다)
///   재시작: 흐르던 시간이 다시 "00:00.000" → LapTracker가 "다시 시작한 랩"으로 남긴다
///   차 복구: 차가 몇 m 뒤로 옮겨지지만 시간은 계속 흐른다 → 아무것도 안 함
///   일시정지: 화면 값(graphics packet)이 멈춤
/// 스테이지 길이를 알면(한 번 완주한 뒤) 진행률 · 섹터(거리 3등분)를 실시간으로 내고, 모르면 진행률만 임시 값으로 낸다.
/// </summary>
public sealed class RallyAdapter(Func<string, float?> lengthOf, Action<string, float> saveLength)
{
    /// <summary>시간 글자가 이만큼(초) 그대로이고 화면 값은 이만큼(프레임) 갱신됐으면 결승으로 본다.</summary>
    public const double FinishFreezeSeconds = 0.4;
    public const int FinishFreezeFrames = 20;

    /// <summary>화면 값이 이만큼(초) 안 바뀌면 일시정지.</summary>
    public const double PauseSeconds = 0.3;

    /// <summary>스테이지 길이를 모를 때 진행률을 낼 임시 길이(m). 완주하면 실제 길이로 맞춘다.</summary>
    public const float GuessLength = 10000;

    private string? _stage;
    private float? _length;
    private int _finishes, _lastFinishMs;
    private bool _running, _fromStart;   // _fromStart: 출발 순간부터 봤는지 (도중에 켰으면 스테이지 길이를 재지 않는다)
    private float _startDist;
    private int _timer = -1, _gfxAtTimerChange;
    private double _timerChangedAt;
    private float _distAtTimerChange;
    private int _gfxPacket = int.MinValue;
    private double _gfxChangedAt;

    public AccSnapshot Convert(AccSnapshot s, double now)
    {
        // 메뉴(스테이지 밖): 시간 글자가 비어 있다
        if (s.TimeText.Length == 0 || s.Track.Length == 0)
        {
            _stage = null;
            return Shape(s, AccLayout.StatusOff, 0, 0, 0);
        }
        string stage = Rally.Prefix + s.Track;
        if (stage != _stage)
        {
            _stage = stage; _length = lengthOf(stage);
            _finishes = 0; _lastFinishMs = 0; _running = false; _timer = -1;
        }

        if (s.GraphicsPacket != _gfxPacket) { _gfxPacket = s.GraphicsPacket; _gfxChangedAt = now; }
        bool paused = now - _gfxChangedAt > PauseSeconds;

        int timer = Rally.ParseTime(s.TimeText) ?? 0;
        if (timer != _timer)
        {
            _timer = timer; _timerChangedAt = now; _gfxAtTimerChange = s.GraphicsPacket; _distAtTimerChange = s.Distance;
        }

        if (timer == 0)
            _running = false;   // 출발 전, 또는 재시작으로 처음으로 돌아옴
        else if (!_running && _timerChangedAt == now && _timer > 0 && !Finished)
        {
            // 출발: 출발선은 시간이 흐르기 시작한 곳. 첫 값까지 흐른 만큼 거리를 되돌려 잡는다
            _running = true;
            _fromStart = timer < 2000;
            _startDist = s.Distance - timer / 1000f * (s.SpeedKmh / 3.6f);
        }
        else if (_running && now - _timerChangedAt >= FinishFreezeSeconds && s.GraphicsPacket - _gfxAtTimerChange >= FinishFreezeFrames)
        {
            // 결승: 시간 글자는 멈췄는데 화면 값은 계속 갱신된다
            _running = false; _finishes++; _lastFinishMs = timer;
            float length = _distAtTimerChange - _startDist;
            if (_fromStart && length > 300)
            {
                _length = length;
                saveLength(stage, length);
            }
        }

        if (!_running)
            return Shape(s, paused ? AccLayout.StatusPause : AccLayout.StatusLive, _finishes, 0, 0);

        float meters = Math.Max(0, s.Distance - _startDist);
        float pos = meters / (_length ?? GuessLength);
        int sector = _length != null ? Math.Clamp((int)(pos * 3), 0, 2) : 0;
        return Shape(s, paused ? AccLayout.StatusPause : AccLayout.StatusLive, _finishes, timer, sector) with { Position = pos };
    }

    /// <summary>결승을 지난 뒤 (다음 출발 · 재시작 전): 멈춘 시간이 다시 흐르면 그건 새 출발이 아니다.</summary>
    private bool Finished => _lastFinishMs > 0 && _timer == _lastFinishMs;

    private AccSnapshot Shape(AccSnapshot s, int status, int completed, int currentMs, int sector) => s with
    {
        Status = status,
        Session = AccLayout.RallySession,
        CompletedLaps = completed,
        CurrentTimeMs = currentMs,
        LastTimeMs = _lastFinishMs,
        BestTimeMs = 0,
        SectorIndex = sector,
        LastSectorMs = 0,
        InPit = false, InPitLane = false, IsValidLap = true,
        Position = 0,
        Track = s.Track.Length > 0 ? Rally.Prefix + s.Track : "",
        Car = s.Car.Length > 0 ? Rally.Prefix + s.Car : "",
        Tyre = "",
        SectorCount = 3,
    };
}
