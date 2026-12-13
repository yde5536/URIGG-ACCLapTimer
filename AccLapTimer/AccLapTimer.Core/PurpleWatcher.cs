

namespace AccLapTimer.Core;

/// <summary>
/// 퍼플 섹터(이번 세션에서 가장 빠른 섹터)를 찾는다. 주행 탭 섹터 칸의 보라색과 같은 기준이다.
/// 비교할 이전 기록이 있을 때만 알린다: 세션 첫 랩은 모든 섹터가 "최고"라 매번 울리면 의미가 없다.
/// 어느 탭을 보고 있든 동작하도록 화면이 아니라 메인 창 타이머에서 부른다.
/// </summary>
public sealed class PurpleWatcher(LapStore store)
{
    private long? _sessionId;
    private int?[] _best = new int?[3];
    private int _lap = -1, _seen;

    /// <summary>실시간 상태를 받는다. 방금 끝난 섹터(S1·S2)가 퍼플이면 true.</summary>
    public bool OnTick(LiveState s)
    {
        if (s.State != GameState.Live) return false;
        if (s.SessionId != _sessionId) { _sessionId = s.SessionId; Reload(); }
        if (s.LapNumber != _lap) { _lap = s.LapNumber; _seen = s.Splits?.Length ?? 0; return false; }   // 랩 도중 켜졌으면 이미 지난 섹터는 넘긴다
        var splits = s.Splits ?? [];
        bool purple = false;
        for (int i = _seen; i < splits.Length && i < 2; i++)
        {
            int sec = splits[i] - (i == 0 ? 0 : splits[i - 1]);
            if (s.LapValid && _best[i] is int b && sec < b) purple = true;
        }
        _seen = splits.Length;
        return purple;
    }

    /// <summary>랩이 저장됐을 때: 마지막 섹터가 퍼플이면 true. 그 뒤 세션 최고를 다시 읽는다.</summary>
    public bool OnLapSaved(LapSaved e)
    {
        var r = e.Record;
        bool purple = r.IsValid && !r.IsPitLap && r.SectorsMs is { Length: >= 3 } sec && _sessionId == e.SessionId
                      && _best[2] is int b && sec[2] < b;
        _sessionId = e.SessionId;
        Reload();
        return purple;
    }

    // 퍼플은 정상 랩(유효 + 피트 아님) 기준: 주행 탭의 이번 세션 최고와 같다
    private void Reload() =>
        _best = _sessionId is long id ? Stats.Summarize(store.SessionLaps(id)).BestSectors : new int?[3];
}
