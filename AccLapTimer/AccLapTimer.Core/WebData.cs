namespace AccLapTimer.Core;

/// <summary>
/// 앱 화면(웹)에 보내는 JSON. 계산은 모두 여기(C#)에서 하고, 화면은 받은 값을 그리기만 한다.
/// 그래서 PC 창과 태블릿·휴대폰 브라우저가 같은 숫자를 보여 준다.
/// </summary>
public static class WebData
{
    private static string J(object o) => DashJson.S(o);

    private static double R(double v, int digits) => Math.Round(v, digits);

    public static object Lap(LapRow l, DateTime now) => new
    {
        id = l.Id, sessionId = l.SessionId, at = l.RecordedAt.ToString("yyyy-MM-dd HH:mm"), when = Format.When(l.RecordedAt, now),
        session = Format.Session(l.SessionType), lap = l.LapNumber, ms = l.LapTimeMs, s = l.Sectors,
        valid = l.IsValid, pit = l.IsPit, clean = l.IsClean, trace = l.HasTrace, status = Format.LapStatus(l),
    };

    private static object Stats(LapStats st) => new
    {
        best = st.BestMs, mean = st.MeanMs is double m ? (int?)Math.Round(m) : null, sd = st.StdevMs,
        clean = st.CleanCount, count = st.Count, bestSectors = st.BestSectors,
    };

    /// <summary>실시간 상태 (앱 화면 위쪽 연결 표시와 주행 탭).</summary>
    public static string Live(LiveState s, bool widget) => J(new
    {
        state = s.State switch { GameState.Live => "live", GameState.Pause => "pause", GameState.Menu => "menu", GameState.Replay => "replay", _ => "wait" },
        track = s.Track, trackName = Format.Track(s.Track), car = s.Car, session = Format.Session(s.Session), tyre = Format.Tyre(s.Tyre),
        lap = s.LapNumber, cur = s.CurrentMs, valid = s.LapValid, delta = s.DeltaMs is float d ? (int?)Math.Round(d) : null,
        splits = s.Splits ?? [], sectorIndex = s.SectorIndex, pbSectors = s.PbSectors, sessionId = s.SessionId, widget,
    });

    /// <summary>서킷·차량 조합 (최근에 달린 것부터).</summary>
    /// compare = 비교 탭 기본 조합 (주행 기록이 있는 랩을 가장 최근에 달린 조합의 번호, 없으면 -1).
    public static string Combos(LapStore store)
    {
        var combos = store.Combos();
        int compare = -1;
        DateTime latest = DateTime.MinValue;
        for (int i = 0; i < combos.Count; i++)
            if (store.LapsWithTrace(combos[i].Track, combos[i].Car).FirstOrDefault() is { } l && l.RecordedAt > latest) { latest = l.RecordedAt; compare = i; }
        return J(new { list = combos.Select(c => new { track = c.Track, car = c.Car, label = $"{Format.Track(c.Track)} · {c.Car}" }), compare });
    }

    /// <summary>주행 탭: 개인 최고, 이번 세션 랩·최고·이론 최고.</summary>
    /// 세션을 모르면(게임을 켜기 전) 가장 최근 세션을 보여 준다.
    public static string Drive(LapStore store, string track, string car, long? sessionId)
    {
        var now = DateTime.Now;
        string? title = null;
        if (sessionId == null && track.Length == 0 && store.Sessions(null, null).FirstOrDefault() is { } last)
        {
            sessionId = last.Id; track = last.Track; car = last.Car;
            title = $"{Format.When(last.StartedAt, now)} · {Format.Session(last.SessionType)}";
        }
        var pb = track.Length > 0 ? store.BestLap(track, car) : null;
        var laps = sessionId is long id ? store.SessionLaps(id) : [];
        var st = Core.Stats.Summarize(laps);
        var (ideal, mini) = store.Ideal(laps.Where(l => l.IsClean).ToList(), st.IdealMs);
        var best = laps.Where(l => l.IsClean).MinBy(l => l.LapTimeMs);
        return J(new
        {
            track, trackName = track.Length > 0 ? Format.Track(track) : "", car, sessionId, lastSession = title,
            pb = pb == null ? null : new { ms = pb.LapTimeMs, at = pb.RecordedAt.ToString("yyyy-MM-dd HH:mm") },
            best = best?.LapTimeMs, bestLap = best?.LapNumber, ideal, idealMini = mini, bestSectors = st.BestSectors,
            laps = laps.Select(l => Lap(l, now)),
        });
    }

    /// <summary>기록 탭.</summary>
    public static string Records(LapStore store, string track, string car, bool all)
    {
        var now = DateTime.Now;
        var laps = store.Laps(track, car, includeInvalid: true);
        var st = Core.Stats.Summarize(laps, all);
        var (ideal, _) = store.Ideal(laps.Where(l => all || l.IsClean).ToList(), st.IdealMs);
        var shown = all ? laps : laps.Where(l => l.IsClean).ToList();
        return J(new
        {
            stats = Stats(st), ideal, bestClean = laps.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min(),
            laps = shown.OrderBy(l => l.RecordedAt).ThenBy(l => l.Id).Select(l => Lap(l, now)),
        });
    }

    /// <summary>세션 탭 목록 (필터용 서킷·차량 목록 포함).</summary>
    public static string Sessions(LapStore store, string? track, string? car)
    {
        var now = DateTime.Now;
        var combos = store.Combos();
        return J(new
        {
            tracks = combos.Select(c => c.Track).Distinct().OrderBy(Format.Track).Select(t => new { value = t, text = Format.Track(t) }),
            cars = combos.Select(c => c.Car).Distinct().Order().Select(c => new { value = c, text = c }),
            sessions = store.Sessions(track, car).Select(s => Session(s, now)),
        });
    }

    private static object Session(SessionRow s, DateTime now) => new
    {
        id = s.Id, started = s.StartedAt.ToString("yyyy-MM-dd HH:mm"), when = Format.When(s.StartedAt, now),
        range = $"{s.StartedAt:HH:mm}–{s.LastAt:HH:mm}", session = Format.Session(s.SessionType),
        track = s.Track, trackName = Format.Track(s.Track), car = s.Car, laps = s.Laps, valid = s.ValidLaps,
        best = s.BestMs, mean = s.MeanMs is double m ? (int?)Math.Round(m) : null,
    };

    /// <summary>세션 하나의 랩과 통계.</summary>
    public static string SessionDetail(LapStore store, long id)
    {
        var now = DateTime.Now;
        var laps = store.SessionLaps(id);
        var st = Core.Stats.Summarize(laps);
        return J(new { stats = Stats(st), laps = laps.Select(l => Lap(l, now)) });
    }

    /// <summary>비교 탭의 고를 거리: 주행 기록이 있는 랩(최근 순)과 그 랩들이 있는 세션.</summary>
    public static string CompareList(LapStore store, string track, string car)
    {
        var now = DateTime.Now;
        var laps = store.LapsWithTrace(track, car);
        var ids = laps.Where(l => l.SessionId != null).Select(l => l.SessionId!.Value).ToHashSet();
        return J(new
        {
            laps = laps.Select(l => Lap(l, now)),
            sessions = store.Sessions(track, car).Where(s => ids.Contains(s.Id)).Select(s => Session(s, now)),
        });
    }

    /// <summary>두 랩 비교: 주행 기록 두 개, 도미넌스, 섹터 경계, 코너와 코너별 비교, 서킷 머리글.</summary>
    public static string Compare(LapStore store, long aId, long bId)
    {
        var now = DateTime.Now;
        var la = store.Lap(aId); var lb = store.Lap(bId);
        var ta = la == null ? null : store.LoadTrace(aId);
        var tb = lb == null ? null : store.LoadTrace(bId);
        if (la == null || lb == null || ta == null || tb == null || ta.Points != tb.Points) return J(new { ok = false });
        var dom = Dominance.Compare(ta, tb);
        var idx = new List<int>();
        if (la.S1 is int s1 && la.S2 is int s2)
            foreach (var cum in new[] { s1, s1 + s2 })
            {
                int i = Array.FindIndex(ta.Time, t => t >= cum);
                if (i > 0) idx.Add(i);
            }
        var corners = Corners.Detect(ta);
        var diffs = CornerCompare.Compare(ta, tb, corners);
        var info = Format.Circuit(la.Track);
        object Trace(LapTrace t) => new
        {
            time = t.Time.Select(v => (int)Math.Round(v)), x = t.X.Select(v => R(v, 1)), z = t.Z.Select(v => R(v, 1)),
            speed = t.Speed.Select(v => R(v, 1)), gas = t.Gas.Select(v => R(v, 2)), brake = t.Brake.Select(v => R(v, 2)), lapMs = t.LapTimeMs,
        };
        return J(new
        {
            ok = true, a = Lap(la, now), b = Lap(lb, now), ta = Trace(ta), tb = Trace(tb),
            dom = new { mini = dom.MiniSectors, aFaster = dom.AFaster, delta = dom.DeltaMs.Select(v => R(v, 1)), shareA = dom.ShareA, bounds = dom.Boundaries, lapDiff = dom.LapDiffMs },
            sectorIdx = idx,
            corners = corners.Select(c => new { n = c.Number, start = c.Start, end = c.End, apex = c.Apex, left = c.Left, angle = R(c.AngleDeg, 1) }),
            cornerDiffs = diffs.Select(d => new
            {
                n = d.Corner.Number, left = d.Corner.Left, minA = R(d.MinSpeedA, 1), minB = R(d.MinSpeedB, 1),
                deltaMs = R(d.DeltaMs, 1), brakeLaterM = d.BrakeLaterM is double m ? R(m, 1) : (double?)null,
            }),
            lengthM = R(Corners.LengthM(ta), 1),
            circuit = new { name = Format.Track(la.Track), official = info?.Official ?? "", country = info?.Country ?? "" },
        });
    }
}
