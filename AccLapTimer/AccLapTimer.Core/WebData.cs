using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 앱 화면(웹)에 보내는 JSON. 계산은 모두 여기(C#)에서 하고, 화면은 받은 값을 그리기만 한다.
/// 그래서 PC 창과 태블릿·휴대폰 브라우저가 같은 숫자를 보여 준다.
/// </summary>
public static class WebData
{
    private static string J(object o) => DashJson.S(o);

    private static double R(double v, int digits) => Math.Round(v, digits);

    public static object Lap(LapRow l, DateTime now, LapConditions? cond = null) => new
    {
        id = l.Id, sessionId = l.SessionId, car = l.Car, at = l.RecordedAt.ToString("yyyy-MM-dd HH:mm"), ts = l.RecordedAt.ToString("yyyy-MM-dd HH:mm:ss"), when = Format.When(l.RecordedAt, now),
        session = Format.Session(l.SessionType), lap = l.LapNumber, ms = l.LapTimeMs, s = l.Sectors,
        valid = l.IsValid, pit = l.IsPit, clean = l.IsClean, trace = l.HasTrace, status = Format.LapStatus(l),
        cond = cond is not { } k ? null : new
        {
            air = N(k.Air), road = N(k.Road), grip = k.Grip is int g ? AccLayout.GripName(g) : "", tyre = Format.Tyre(k.Tyre), fuel = N(k.Fuel), used = N(k.FuelUsed, 2),
            psi = k.Psi?.Select(v => R(v, 1)), temp = k.TyreTemp?.Select(v => R(v, 0)),
        },
    };

    private static double? N(float? v, int digits = 1) => v is float f ? R(f, digits) : null;

    private static object Stats(LapStats st) => new
    {
        best = st.BestMs, mean = st.MeanMs is double m ? (int?)Math.Round(m) : null, sd = st.StdevMs,
        clean = st.CleanCount, count = st.Count, bestSectors = st.BestSectors,
    };

    /// <summary>실시간 상태 (앱 화면 위쪽 연결 표시와 주행 탭).</summary>
    public static string Live(LiveState s, bool widget) => J(new
    {
        state = s.State switch { GameState.Live => "live", GameState.Pause => "pause", GameState.Menu => "menu", GameState.Replay => "replay", _ => "wait" },
        game = s.Game, mode = s.Mode,
        track = s.Track, trackName = Format.Track(s.Track), car = s.Car, session = Format.Session(s.Session), tyre = Format.Tyre(s.Tyre),
        lap = s.LapNumber, cur = s.CurrentMs, valid = s.LapValid, delta = s.DeltaMs is float d ? (int?)Math.Round(d) : null,
        splits = s.Splits ?? [], sectorIndex = s.SectorIndex, pbSectors = s.PbSectors, sessionId = s.SessionId, widget,
        fuel = s.Fuel is { } f ? new { now = N(f.Fuel), per = N(f.PerLap, 2), laps = Math.Round(f.Laps, 1), need = Math.Round(f.Need, 1), end = Math.Round(f.End, 1), add = f.Add, spare = f.Spare } : null,
    });

    /// <summary>출발 전 연료 계산기: 이 서킷·차량으로 최근에 달린 랩의 랩타임과 랩당 연료 (없으면 null).</summary>
    public static string Fuel(LapStore store, string track, string car, int spare)
    {
        var (per, ms) = store.FuelBase(track, car);
        return J(new { per = N(per, 2), lapMs = ms, spare });
    }

    /// <summary>서킷·차량 조합 (최근에 달린 것부터).</summary>
    /// compare = 비교 탭 기본 조합 (주행 기록이 있는 랩을 가장 최근에 달린 조합의 번호, 없으면 -1).
    public static string Combos(LapStore store)
    {
        var combos = store.Combos();
        var bests = store.ComboStats().ToDictionary(x => (x.Track, x.Car), x => x.BestMs);
        int compare = store.LatestTracedCombo() is { } tc ? combos.IndexOf(tc) : -1;
        return J(new
        {
            list = combos.Select(c => new { track = c.Track, car = c.Car, label = $"{Format.Track(c.Track)} · {c.Car}", best = bests.GetValueOrDefault((c.Track, c.Car)) }),
            compare,
        });
    }

    /// <summary>
    /// 주행 탭 메인 화면 (게임을 안 할 때): 지난 세션 요약, 정해 둔 목표까지 남은 시간, 자주 달린 서킷·차량.
    /// </summary>
    public static string Home(LapStore store)
    {
        var now = DateTime.Now;
        object? last = null;
        if (store.Sessions(null, null).FirstOrDefault() is { } s)
        {
            var laps = store.SessionLaps(s.Id);
            var clean = laps.Where(l => l.IsClean).OrderBy(l => l.LapTimeMs).ToList();
            var start = laps.Count > 0 ? laps.Min(l => l.RecordedAt) : s.StartedAt;
            // 개인 최고: 이 세션 전까지의 최고와 비교해 이 세션에서 갈아 치웠는지
            var allClean = store.Laps(s.Track, s.Car, includeInvalid: false);
            var before = allClean.Where(l => l.SessionId != s.Id && l.RecordedAt < start).Select(l => (int?)l.LapTimeMs).Min();
            var pb = allClean.MinBy(l => l.LapTimeMs);
            last = new
            {
                id = s.Id, track = s.Track, trackName = Format.Track(s.Track), car = s.Car, session = Format.Session(s.SessionType),
                date = start.ToString("yyyy-MM-dd"), when = Format.When(start, now),
                laps = laps.Count(l => !l.IsPit), clean = clean.Count,
                best = clean.FirstOrDefault()?.LapTimeMs,
                top5 = clean.Count > 0 ? (int)Math.Round(clean.Take(5).Average(l => l.LapTimeMs)) : (int?)null, topN = Math.Min(5, clean.Count),
                aborts = store.Aborts(s.Track, s.Car).Count(a => a.SessionId == s.Id),
                newPb = clean.Count > 0 && (before == null || clean[0].LapTimeMs < before), before,
                pb = pb?.LapTimeMs, pbWhen = pb == null ? null : Format.When(pb.RecordedAt, now),
                note = store.Notes([s.Id]).GetValueOrDefault(s.Id),
            };
        }
        var stats = store.ComboStats();
        var goals = store.Targets().Select(t =>
        {
            var st = stats.FirstOrDefault(x => x.Track == t.Track && x.Car == t.Car);
            return new { track = t.Track, trackName = Format.Track(t.Track), car = t.Car, target = t.Ms, pb = st.BestMs, last = st.LastAt };
        }).OrderBy(g => g.pb is int p && p <= g.target ? 1 : 0).ThenByDescending(g => g.last).ToList();
        var favorites = stats.OrderByDescending(x => x.Laps).ThenByDescending(x => x.LastAt).Take(4).Select(x => new
        {
            track = x.Track, trackName = Format.Track(x.Track), car = x.Car, laps = x.Laps, best = x.BestMs, when = Format.When(x.LastAt, now),
        });
        return J(new
        {
            last,
            goals = goals.Select(g => new { g.track, g.trackName, g.car, g.target, g.pb }),
            favorites,
        });
    }

    /// <summary>
    /// 전체 기록 탭 "차량 전체": 한 서킷에서 타 본 차마다 최고 · 빠른 5랩 평균 · 랩 수 · 마지막으로 달린 날.
    /// 최고가 빠른 차부터, 유효 랩이 없는 차는 맨 뒤.
    /// </summary>
    public static string TrackCars(LapStore store, string track)
    {
        var now = DateTime.Now;
        var cars = store.Combos().Where(c => c.Track == track).Select(c =>
        {
            var laps = store.Laps(track, c.Car, includeInvalid: true);
            var clean = laps.Where(l => l.IsClean).OrderBy(l => l.LapTimeMs).ThenBy(l => l.Id).ToList();
            var best = clean.FirstOrDefault();
            var last = laps.Count > 0 ? laps.Max(l => l.RecordedAt) : (DateTime?)null;
            return new
            {
                car = c.Car, best = best?.LapTimeMs, bestWhen = best == null ? null : Format.When(best.RecordedAt, now),
                bestSectors = best?.Sectors,
                top5 = clean.Count > 0 ? (int)Math.Round(clean.Take(5).Average(l => l.LapTimeMs)) : (int?)null, topN = Math.Min(5, clean.Count),
                clean = clean.Count, laps = laps.Count(l => !l.IsPit),
                last = last?.ToString("yyyy-MM-dd"), lastWhen = last is DateTime t ? Format.When(t, now) : null,
            };
        }).OrderBy(x => x.best ?? int.MaxValue).ToList();
        return J(new { track, name = Format.Track(track), cars });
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
        var aborts = sessionId is long sid && track.Length > 0 ? store.Aborts(track, car).Where(a => a.SessionId == sid).ToList() : [];
        return J(new
        {
            track, trackName = track.Length > 0 ? Format.Track(track) : "", car, sessionId, lastSession = title,
            pb = pb == null ? null : new { ms = pb.LapTimeMs, at = pb.RecordedAt.ToString("yyyy-MM-dd HH:mm") },
            target = track.Length > 0 ? store.Target(track, car) : null,
            best = best?.LapTimeMs, bestLap = best?.LapNumber, ideal, idealMini = mini, bestSectors = st.BestSectors,
            laps = laps.Select(l => Lap(l, now)),
            aborts = aborts.Select(a => AbortJson(a)),
            feedback = laps.Count > 0 ? Feedback(store, laps.MaxBy(l => l.Id)!) : null,
        });
    }

    private static object AbortJson(AbortRow a) => new
    {
        sessionId = a.SessionId, at = a.RecordedAt.ToString("yyyy-MM-dd HH:mm"), ts = a.RecordedAt.ToString("yyyy-MM-dd HH:mm:ss"), lap = a.LapNumber, reached = a.ReachedMs,
        session = Format.Session(a.SessionType), valid = a.Valid,
    };

    /// <summary>
    /// 방금 랩 피드백: 개인 최고(주행 기록이 있는 정상 랩)와 비교해 어느 코너에서 얼마나, 왜 잃었는지.
    /// 방금 랩이 새 개인 최고면 이전 개인 최고와 비교해 어디서 줄였는지. 피트 랩이나 주행 기록이 없는 랩은 null.
    /// </summary>
    private static object? Feedback(LapStore store, LapRow l)
    {
        if (l.IsPit || !l.HasTrace || store.LoadTrace(l.Id) is not { } mine) return null;
        var refRow = store.LapsWithTrace(l.Track, l.Car).Where(x => x.IsClean && x.Id != l.Id).MinBy(x => x.LapTimeMs);
        if (refRow == null || store.LoadTrace(refRow.Id) is not { } other || other.Points != mine.Points) return null;
        bool newPb = l.IsClean && l.LapTimeMs < refRow.LapTimeMs;
        var corners = Corners.Detect(other);
        // 잃은 쪽을 a로 넣는다: 방금 랩이 느리면 방금 랩, 새 개인 최고면 이전 최고
        var (slow, fast) = newPb ? (other, mine) : (mine, other);
        var items = Coach.WhereLost(slow, fast, CornerCompare.Compare(slow, fast, corners));
        return new
        {
            lapId = l.Id, refId = refRow.Id,
            lap = l.LapNumber, ms = l.LapTimeMs, valid = l.IsValid, newPb,
            vs = newPb ? "이전 개인 최고" : "개인 최고", refMs = refRow.LapTimeMs, diff = l.LapTimeMs - refRow.LapTimeMs,
            items = items.Select(i => new { n = i.Corner, left = i.Left, ms = R(i.LostMs, 0), reasons = i.Reasons }),
            // 코너 위치 (한 바퀴 중 비율): 화면에서 도감의 코너 이름을 붙일 때 쓴다
            corners = corners.Select(c => new { n = c.Number, f = R(c.Apex / (double)other.Points, 4), left = c.Left }),
        };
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
            target = store.Target(track, car),
            laps = shown.OrderBy(l => l.RecordedAt).ThenBy(l => l.Id).Select(l => Lap(l, now)),
        });
    }

    private static object Session(SessionRow s, DateTime now) => new
    {
        id = s.Id, started = s.StartedAt.ToString("yyyy-MM-dd HH:mm"), when = Format.When(s.StartedAt, now),
        range = $"{s.StartedAt:HH:mm}–{s.LastAt:HH:mm}", session = Format.Session(s.SessionType),
        track = s.Track, trackName = Format.Track(s.Track), car = s.Car, laps = s.Laps, valid = s.ValidLaps,
        best = s.BestMs, mean = s.MeanMs is double m ? (int?)Math.Round(m) : null,
    };

    /// <summary>
    /// 비교 탭의 고를 거리: 주행 기록이 있는 랩(최근 순)과 그 랩들이 있는 세션.
    /// otherCars면 같은 서킷의 다른 차 랩도 넣는다 (랩 B를 다른 차로 고를 때).
    /// </summary>
    public static string CompareList(LapStore store, string track, string car, bool otherCars = false)
    {
        var now = DateTime.Now;
        var laps = otherCars ? store.LapsWithTraceOnTrack(track) : store.LapsWithTrace(track, car);
        var ids = laps.Where(l => l.SessionId != null).Select(l => l.SessionId!.Value).ToHashSet();
        return J(new
        {
            laps = laps.Select(l => Lap(l, now)),
            sessions = store.Sessions(track, otherCars ? null : car).Where(s => ids.Contains(s.Id)).Select(s => Session(s, now)),
        });
    }

    /// <summary>
    /// 한 주 연습 요약 (월요일부터 일요일까지). back = 몇 주 전 (0 = 이번 주).
    /// 서킷·차량마다 랩 수와 이번 주 최고, 그 주 전까지의 개인 최고, 그 주에 개인 최고를 몇 번 갈아 치웠는지.
    /// </summary>
    public static string Week(LapStore store, int back, DateTime? today = null)
    {
        var now = DateTime.Now;
        var day = (today ?? now).Date;
        var from = day.AddDays(-(((int)day.DayOfWeek + 6) % 7) - 7 * back);   // 그 주 월요일
        var to = from.AddDays(7);
        var prevFrom = from.AddDays(-7);
        var all = store.LapsSince(prevFrom);
        var week = all.Where(l => l.RecordedAt >= from && l.RecordedAt < to).ToList();
        var prev = all.Where(l => l.RecordedAt < from).ToList();
        object Sum(List<LapRow> ls) => new
        {
            laps = ls.Count(l => !l.IsPit), clean = ls.Count(l => l.IsClean),
            minutes = (int)Math.Round(ls.Sum(l => (double)l.LapTimeMs) / 60000),
            days = ls.Select(l => l.RecordedAt.Date).Distinct().Count(),
        };
        var combos = week.GroupBy(l => (l.Track, l.Car)).Select(g =>
        {
            // 개인 최고를 갈아 치운 횟수: 이 조합의 정상 랩을 시간 순으로 훑으며 그때까지의 최고보다 빨랐던 랩
            var clean = store.Laps(g.Key.Track, g.Key.Car, includeInvalid: false).Where(l => !l.IsPit && l.RecordedAt < to).ToList();
            int? before = clean.Where(l => l.RecordedAt < from).Select(l => (int?)l.LapTimeMs).Min();
            int? run = before; int pbs = 0;
            foreach (var l in clean.Where(l => l.RecordedAt >= from))
                if (run == null || l.LapTimeMs < run) { if (run != null) pbs++; run = l.LapTimeMs; }
            int? best = g.Where(l => l.IsClean).Select(l => (int?)l.LapTimeMs).Min();
            return new
            {
                track = g.Key.Track, car = g.Key.Car, trackName = Format.Track(g.Key.Track),
                laps = g.Count(l => !l.IsPit), clean = g.Count(l => l.IsClean), best, before, pbs, first = before == null && best != null,
            };
        }).OrderByDescending(c => c.laps).ToList();
        return J(new
        {
            from = from.ToString("yyyy-MM-dd"), to = to.AddDays(-1).ToString("yyyy-MM-dd"), back, current = back == 0,
            days = Enumerable.Range(0, 7).Select(i =>
            {
                var d = from.AddDays(i); var ls = week.Where(l => l.RecordedAt.Date == d).ToList();
                return new { date = d.ToString("yyyy-MM-dd"), laps = ls.Count(l => !l.IsPit), minutes = (int)Math.Round(ls.Sum(l => (double)l.LapTimeMs) / 60000), future = d > now.Date };
            }),
            sum = Sum(week), prev = Sum(prev),
            pbs = combos.Sum(c => c.pbs),
            combos = combos.Select(c => new { c.track, c.car, c.trackName, c.laps, c.clean, c.best, c.before, c.pbs, c.first }),
            older = back < 520 && store.LapsBefore(from),
        });
    }

    /// <summary>서킷·차량의 모든 랩을 CSV로 (엑셀에서 바로 열리게 BOM을 붙여 쓴다).</summary>
    public static string Csv(LapStore store, string track, string car, string? trackName = null, string? carName = null)
    {
        var sb = new System.Text.StringBuilder();
        static string Ms(int? v) => v is int x ? (x / 1000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "";
        static string Q(string s) => s.Contains(',') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var laps = store.Laps(track, car, includeInvalid: true);
        var notes = store.Notes(laps.Where(l => l.SessionId != null).Select(l => l.SessionId!.Value));
        var conds = store.Conditions(laps.Select(l => l.Id));
        static string F(float? v, string f = "0.0") => v?.ToString(f, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        static string Cond(LapConditions? k) => k == null ? new string(',', 13) : string.Join(",", [
            F(k.Air), F(k.Road), k.Grip is int g ? AccLayout.GripName(g) : "", k.Tyre.Length > 0 ? Format.Tyre(k.Tyre) : "", F(k.Fuel), F(k.FuelUsed, "0.00"),
            .. Enumerable.Range(0, 4).Select(i => F(k.Psi?[i])), .. Enumerable.Range(0, 4).Select(i => F(k.TyreTemp?[i], "0"))]);
        sb.Append("날짜,시각,서킷,차량,세션,랩,랩타임,랩타임(초),S1,S2,S3,유효,피트,상태,세션 메모,기온,노면 온도,노면 상태,타이어,출발 연료(L),쓴 연료(L),공기압 앞좌,공기압 앞우,공기압 뒤좌,공기압 뒤우,타이어 온도 앞좌,타이어 온도 앞우,타이어 온도 뒤좌,타이어 온도 뒤우\r\n");
        foreach (var l in laps)
            sb.Append(string.Join(",",
                l.RecordedAt.ToString("yyyy-MM-dd"), l.RecordedAt.ToString("HH:mm:ss"), Q(trackName ?? Format.Track(track)), Q(carName ?? car), Q(Format.Session(l.SessionType)),
                l.LapNumber, Format.Lap(l.LapTimeMs), Ms(l.LapTimeMs), Ms(l.S1), Ms(l.S2), Ms(l.S3),
                l.IsValid ? "O" : "X", l.IsPit ? "O" : "", Q(Format.LapStatus(l)),
                Q(l.SessionId is long sid && notes.TryGetValue(sid, out var n) ? n : ""), Cond(conds.GetValueOrDefault(l.Id)))).Append("\r\n");
        return sb.ToString();
    }

    // ---- 전체 기록 탭의 전체 기간 통계 · 하루 탭의 그날 통계 ----

    private static List<(LapRow Row, LapTrace Trace)> Traced(LapStore store, string track, string car) =>
        store.LapsWithTrace(track, car).Where(l => l.IsClean)
            .Select(l => (Row: l, Trace: store.LoadTrace(l.Id))).Where(x => x.Trace != null).Select(x => (x.Row, Trace: x.Trace!)).ToList();

    /// <summary>이론 최고까지: 랩들 중 가장 빠른 랩이 코너마다 그 코너 최고보다 느린 만큼.</summary>
    private static object? PotentialJson(List<(LapRow Row, LapTrace Trace)> traced, DateTime now)
    {
        if (traced.Count == 0) return null;
        var best = traced.MinBy(x => x.Row.LapTimeMs);
        var byId = traced.ToDictionary(x => x.Row.Id, x => x.Row);
        var gains = Coach.Potential(best.Trace, traced.Select(x => (x.Row.Id, x.Trace)).ToList());
        int? ideal = Core.Stats.MiniSectorIdeal(traced.Select(x => x.Trace).ToList());
        return new
        {
            best = new { ms = best.Row.LapTimeMs, when = Format.When(best.Row.RecordedAt, now), lap = best.Row.LapNumber },
            ideal, laps = traced.Count, total = R(gains.Sum(g => g.GainMs), 0),
            items = gains.Select(g => new
            {
                n = g.Corner, left = g.Left, mine = R(g.BestLapMs, 0), top = R(g.BestMs, 0), gain = R(g.GainMs, 0),
                from = byId.TryGetValue(g.FromLapId, out var f) ? new { lap = f.LapNumber, when = Format.When(f.RecordedAt, now), self = f.Id == best.Row.Id } : null,
            }),
        };
    }

    /// <summary>
    /// 코너별 무효 분석: 지도 모양은 map 랩(비교 탭과 같은 그리기 데이터), 점은 offs,
    /// why는 코너마다 횟수와 유효 랩(valid)과 다르게 달린 점.
    /// </summary>
    private static object? OffJson(LapStore store, (LapRow Row, LapTrace Trace)? map, List<(long LapId, DateTime At, OffTrack Off)> offs, int invalid, string track, DateTime now,
        List<AbortRow> aborts, List<LapTrace> valid)
    {
        if (map is not { } m) return null;
        // 트랙을 벗어난 뒤 다시 시작한 랩도 무효 랩으로 센다 (이탈 위치가 있으면 지도에 점으로). 벗어나지 않고 다시 시작한 랩은 뺀다
        aborts = aborts.Where(a => !a.Valid).ToList();
        // 다시 시작한 랩은 번호를 음수로 넣어 완주한 랩과 나눈다
        offs = [.. offs.Concat(aborts.Where(a => a.Off != null).Select(a => (-a.Id, a.RecordedAt, a.Off!))).OrderBy(o => o.Item2)];
        invalid += aborts.Count;
        var t = m.Trace;
        var corners = Corners.Detect(t);
        var ranges = CornerCompare.Compare(t, t, corners);
        var idx = new List<int>();
        if (m.Row.S1 is int s1 && m.Row.S2 is int s2)
            foreach (var cum in new[] { s1, s1 + s2 })
            {
                int i = Array.FindIndex(t.Time, v => v >= cum);
                if (i > 0) idx.Add(i);
            }
        var why = Coach.WhyOff([.. offs.Select(o => (o.Off.Position, o.LapId < 0, o.LapId < 0 ? store.LoadAbortTrace(-o.LapId) : store.LoadTrace(o.LapId)))], valid, ranges, t);
        var info = Format.Circuit(track);
        return new
        {
            ta = new { x = t.X.Select(v => R(v, 1)), z = t.Z.Select(v => R(v, 1)), speed = t.Speed.Select(v => R(v, 1)) },
            sectorIdx = idx,
            corners = corners.Select(c => new { n = c.Number, start = c.Start, end = c.End, apex = c.Apex, left = c.Left, angle = R(c.AngleDeg, 1) }),
            lengthM = R(Corners.LengthM(t), 1),
            circuit = new { id = track, name = Format.Track(track), official = info?.Official ?? "", country = info?.Country ?? "" },
            points = offs.Select(o => new { x = R(o.Off.X, 1), z = R(o.Off.Z, 1), n = Coach.CornerAt(o.Off.Position, ranges, t.Points), when = Format.When(o.At, now) }),
            why = why.Select(w => new { ns = w.Corners, count = w.Count, aborted = w.Aborted, where = w.Where, traced = w.Traced, reasons = w.Reasons }),
            enoughValid = valid.Count >= Coach.MinValidLaps,
            invalid, aborted = aborts.Count, since = offs.Count > 0 ? offs[0].At.ToString("yyyy-MM-dd") : null,
        };
    }

    /// <summary>
    /// 전체 기록 탭의 전체 기간 통계 (서킷·차량 하나):
    /// days = 날짜별 최고와 빠른 5랩 평균 (정상 랩), potential = 이론 최고까지, offtrack = 트랙 이탈 위치.
    /// </summary>
    private static readonly object OverallLock = new();
    private static (string Key, string Json)? _overall;

    public static string Overall(LapStore store, string track, string car)
    {
        var now = DateTime.Now;
        var laps = store.Laps(track, car, includeInvalid: true);
        var offs = store.OffTracks(track, car);
        var aborts = store.Aborts(track, car);
        // 랩이 늘거나 지워지면 다시 계산 ("오늘"·"어제" 표시가 바뀌도록 날짜도 넣는다)
        string key = $"{store.Path}|{track}|{car}|{laps.Count}|{(laps.Count > 0 ? laps.Max(l => l.Id) : 0)}|{offs.Count}|{aborts.Count}|{(aborts.Count > 0 ? aborts[^1].Id : 0)}|{now:yyyy-MM-dd}";
        lock (OverallLock) if (_overall is { } c && c.Key == key) return c.Json;
        var clean = laps.Where(l => l.IsClean).ToList();
        var days = clean.GroupBy(l => l.RecordedAt.Date).OrderBy(g => g.Key).Select(g =>
        {
            var top = g.Select(l => l.LapTimeMs).Order().Take(5).ToList();
            return new { date = g.Key.ToString("yyyy-MM-dd"), label = g.Key.ToString("M/d"), best = top[0], top5 = (int)Math.Round(top.Average()), topN = top.Count, laps = g.Count() };
        }).ToList();
        var traced = Traced(store, track, car);
        (LapRow, LapTrace)? map = traced.Count > 0 ? traced.MinBy(x => x.Row.LapTimeMs) : null;
        var json = J(new
        {
            days, potential = PotentialJson(traced, now),
            offtrack = OffJson(store, map, offs, laps.Count(l => !l.IsValid), track, now, aborts, [.. traced.Select(x => x.Trace)]),
            cleanLaps = clean.Count,
        });
        lock (OverallLock) _overall = (key, json);
        return json;
    }

    /// <summary>
    /// 하루 탭 (서킷·차량 하나, 하루): 달력에 찍을 달린 날들, 그날 랩과 통계, 직전에 달린 날,
    /// 그날 랩들만으로 본 이론 최고까지 · 코너별 꾸준함 · 트랙 이탈 위치.
    /// 날짜를 안 주면 오늘, 오늘 달린 랩이 없으면 마지막으로 달린 날.
    /// </summary>
    public static string Day(LapStore store, string track, string car, string? date = null)
    {
        var now = DateTime.Now;
        var laps = store.Laps(track, car, includeInvalid: true);
        var allAborts = store.Aborts(track, car);
        // 달린 날: 완주한 랩이 없고 다시 시작한 랩만 있는 날도 넣는다
        var byDay = laps.ToLookup(l => l.RecordedAt.Date);
        var abDay = allAborts.ToLookup(a => a.RecordedAt.Date);
        var days = byDay.Select(g => g.Key).Union(abDay.Select(g => g.Key)).OrderBy(d => d).ToList();
        var dates = days.Select(d => new
        {
            date = d.ToString("yyyy-MM-dd"), laps = byDay[d].Count(l => !l.IsPit), clean = byDay[d].Count(l => l.IsClean), aborts = abDay[d].Count(),
        }).ToList();
        DateTime pick; bool noToday = false;
        if (DateTime.TryParse(date, out var dp)) pick = dp.Date;
        else if (days.Count == 0 || days[^1] == now.Date) pick = now.Date;
        else { pick = days[^1]; noToday = true; }

        var dayAll = laps.Where(l => l.RecordedAt.Date == pick).ToList();
        var dayRun = dayAll.Where(l => !l.IsPit).ToList();
        var dayClean = dayAll.Where(l => l.IsClean).Select(l => l.LapTimeMs).Order().ToList();
        var prevLaps = laps.Where(l => l.IsClean && l.RecordedAt.Date < pick).ToList();
        object? prev = null;
        if (prevLaps.Count > 0)
        {
            var pd = prevLaps.Max(l => l.RecordedAt).Date;
            var pt = prevLaps.Where(l => l.RecordedAt.Date == pd).Select(l => l.LapTimeMs).Order().ToList();
            prev = new { date = pd.ToString("yyyy-MM-dd"), best = pt[0], top5 = (int)Math.Round(pt.Take(5).Average()), topN = Math.Min(5, pt.Count) };
        }

        // 주행 기록은 그날 랩만 읽는다 (랩이 많이 쌓여도 날짜 하나 보는 데 오래 걸리지 않게)
        var tracedRows = store.LapsWithTrace(track, car).Where(l => l.IsClean).ToList();
        var dayTraced = tracedRows.Where(l => l.RecordedAt.Date == pick)
            .Select(l => (Row: l, Trace: store.LoadTrace(l.Id))).Where(x => x.Trace != null).Select(x => (x.Row, Trace: x.Trace!)).ToList();
        var spread = dayTraced.Count >= 3
            ? Coach.Consistency(dayTraced.OrderBy(x => x.Row.LapTimeMs).Select(x => x.Trace).ToList(), dayTraced.MinBy(x => x.Row.LapTimeMs).Trace) : [];
        // 지도 모양은 그날 가장 빠른 랩, 그날 주행 기록이 없으면 전체 가장 빠른 랩
        (LapRow, LapTrace)? map = dayTraced.Count > 0 ? dayTraced.MinBy(x => x.Row.LapTimeMs) : null;
        if (map == null && tracedRows.Count > 0)
        {
            var b = tracedRows.MinBy(l => l.LapTimeMs)!;
            if (store.LoadTrace(b.Id) is LapTrace bt) map = (b, bt);
        }
        var offs = store.OffTracks(track, car).Where(o => o.At.Date == pick).ToList();
        var aborts = allAborts.Where(a => a.RecordedAt.Date == pick).ToList();
        var cond = store.Conditions(dayAll.Select(l => l.Id));
        // 무효 까닭을 견줄 유효 랩: 그날까지의 최근 30랩 (그날 유효 랩이 몇 개 없어도 비교할 수 있게)
        List<LapTrace> usual = offs.Count == 0 && !aborts.Any(a => a.Off != null) ? [] : [.. tracedRows.Where(l => l.RecordedAt.Date <= pick).Take(30)
            .Select(l => dayTraced.FirstOrDefault(x => x.Row.Id == l.Id).Trace ?? store.LoadTrace(l.Id)).OfType<LapTrace>()];
        return J(new
        {
            dates, noToday,
            day = new
            {
                date = pick.ToString("yyyy-MM-dd"), today = pick == now.Date, all = dayRun.Count, clean = dayRun.Count(l => l.IsValid),
                best = dayClean.Count > 0 ? dayClean[0] : (int?)null,
                top5 = dayClean.Count > 0 ? (int)Math.Round(dayClean.Take(5).Average()) : (int?)null, topN = Math.Min(5, dayClean.Count),
                laps = dayAll.Select(l => Lap(l, now, cond.GetValueOrDefault(l.Id))),
            },
            prev,
            potential = PotentialJson(dayTraced, now),
            spreadLaps = dayTraced.Count,
            spread = spread.Select(c => new
            {
                n = c.Corner, left = c.Left, laps = c.Laps, best = R(c.BestMs, 0), mean = R(c.MeanMs, 0), sd = R(c.SdMs, 0),
                brakeSd = c.BrakeSdM is double b ? R(b, 1) : (double?)null, minSd = R(c.MinSpeedSd, 1),
            }),
            offtrack = OffJson(store, map, offs, dayAll.Count(l => !l.IsValid), track, now, aborts, usual),
            // 다시 시작한 랩 (랩 시간 없음): 세션 표에 "기록 없음"으로 끼워 보여 준다
            aborts = aborts.Select(a => AbortJson(a)),
            // 완주한 랩 없이 다시 시작한 랩만 있는 세션에도 메모를 쓸 수 있다
            notes = store.Notes(dayAll.Select(l => l.SessionId).Concat(aborts.Select(a => (long?)a.SessionId)).OfType<long>()).ToDictionary(k => k.Key.ToString(), k => k.Value),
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
        // 코너는 가장 빠른 유효 랩으로 찾는다: 트랙을 벗어난 랩으로 찾으면 개수와 번호가 달라진다
        var best = store.BestLapWithTrace(la.Track, la.Car);
        var shape = best == null ? null : store.LoadTrace(best.Id);
        var corners = Corners.Detect(shape != null && shape.Points == ta.Points ? shape : ta);
        var diffs = CornerCompare.Compare(ta, tb, corners);
        var info = Format.Circuit(la.Track);
        bool aSlow = la.LapTimeMs > lb.LapTimeMs;
        var lost = aId == bId || la.LapTimeMs == lb.LapTimeMs ? []
            : aSlow ? Coach.WhereLost(ta, tb, diffs) : Coach.WhereLost(tb, ta, CornerCompare.Compare(tb, ta, corners));
        var cond = store.Conditions([aId, bId]);
        object Trace(LapTrace t) => new
        {
            time = t.Time.Select(v => (int)Math.Round(v)), x = t.X.Select(v => R(v, 1)), z = t.Z.Select(v => R(v, 1)),
            speed = t.Speed.Select(v => R(v, 1)), gas = t.Gas.Select(v => R(v, 2)), brake = t.Brake.Select(v => R(v, 2)), lapMs = t.LapTimeMs,
        };
        return J(new
        {
            ok = true, a = Lap(la, now, cond.GetValueOrDefault(aId)), b = Lap(lb, now, cond.GetValueOrDefault(bId)), ta = Trace(ta), tb = Trace(tb),
            dom = new { mini = dom.MiniSectors, aFaster = dom.AFaster, delta = dom.DeltaMs.Select(v => R(v, 1)), shareA = dom.ShareA, bounds = dom.Boundaries, lapDiff = dom.LapDiffMs },
            sectorIdx = idx,
            corners = corners.Select(c => new { n = c.Number, start = c.Start, end = c.End, apex = c.Apex, left = c.Left, angle = R(c.AngleDeg, 1) }),
            cornerDiffs = diffs.Select(d => new
            {
                n = d.Corner.Number, left = d.Corner.Left, minA = R(d.MinSpeedA, 1), minB = R(d.MinSpeedB, 1),
                deltaMs = R(d.DeltaMs, 1), brakeLaterM = d.BrakeLaterM is double m ? R(m, 1) : (double?)null,
            }),
            summary = new
            {
                slow = aSlow ? "A" : "B",
                items = lost.Select(i => new { n = i.Corner, left = i.Left, ms = R(i.LostMs, 0), reasons = i.Reasons }),
            },
            lengthM = R(Corners.LengthM(ta), 1),
            circuit = new { id = la.Track, name = Format.Track(la.Track), official = info?.Official ?? "", country = info?.Country ?? "" },
        });
    }
}
