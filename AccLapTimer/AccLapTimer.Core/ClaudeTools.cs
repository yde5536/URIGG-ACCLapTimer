using System.Text.Json.Nodes;

namespace AccLapTimer.Core;

/// <summary>
/// 클로드가 기록을 물어볼 때의 답. 계산은 앱 화면과 같은 것(WebData)을 쓰고, 지도 좌표처럼 글로 답하는 데 필요 없는 것만 뺀다.
/// 읽기만 한다: 여기에는 기록을 바꾸는 기능을 넣지 않는다.
/// </summary>
public sealed class ClaudeTools(LapStore store, WikiBook wiki)
{
    private const string Units = "랩타임과 섹터는 분:초.밀리초, 시간 차이(ms·gain·sd·deltaMs 등)는 밀리초, 속도는 km/h, 거리는 m";
    private const int MaxLaps = 150;

    // ---- 서킷·차량 고르기 ----

    private static string Key(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static List<string> Match(IEnumerable<string> ids, string? q, params Func<string, string>[] names)
    {
        var all = ids.Distinct().ToList();
        if (string.IsNullOrWhiteSpace(q)) return all;
        string k = Key(q);
        var exact = all.Where(id => id == q || names.Append(x => x).Any(f => Key(f(id)) == k)).ToList();
        return exact.Count > 0 ? exact : k.Length < 2 ? [] : all.Where(id => names.Append(x => x).Any(f => Key(f(id)).Contains(k))).ToList();
    }

    /// <summary>이름(한국어·영어·게임 이름, 일부만도 됨)으로 달린 적 있는 서킷·차량을 찾는다. 비우면 가장 최근에 달린 것.</summary>
    public (string Track, string Car) Pick(string? track, string? car)
    {
        var combos = store.Combos();
        if (combos.Count == 0) throw new ArgumentException("아직 기록이 없습니다.");
        var t = Match(combos.Select(c => c.Track), track, wiki.Track, Format.Track);
        if (t.Count == 0) throw new ArgumentException($"'{track}'에서 달린 기록이 없습니다. 기록이 있는 서킷: {string.Join(", ", combos.Select(c => wiki.Track(c.Track)).Distinct())}");
        if (t.Count > 1 && !string.IsNullOrWhiteSpace(track)) throw new ArgumentException($"어느 서킷인지 골라 주세요: {string.Join(", ", t.Select(wiki.Track))}");
        var cars = combos.Where(c => t.Contains(c.Track)).ToList();
        var m = Match(cars.Select(c => c.Car), car, wiki.Car);
        if (m.Count == 0) throw new ArgumentException($"'{car}' 기록이 없습니다. 기록이 있는 차: {string.Join(", ", cars.Select(c => wiki.Car(c.Car)).Distinct())}");
        if (m.Count > 1 && !string.IsNullOrWhiteSpace(car)) throw new ArgumentException($"어느 차인지 골라 주세요: {string.Join(", ", m.Select(wiki.Car))}");
        return cars.First(c => m.Contains(c.Car));     // 최근에 달린 것부터 들어 있다
    }

    private static DateTime? Date(string? s) => string.IsNullOrWhiteSpace(s) ? null
        : DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d.Date : throw new ArgumentException($"날짜는 2026-01-31처럼 적어 주세요: {s}");

    // ---- JSON 다듬기 ----

    private static readonly HashSet<string> LapKeys = ["ms", "best", "mean", "top5", "ideal", "target", "bestClean", "before", "pb", "s", "bestSectors", "sectors"];
    private static readonly HashSet<string> CornerParts = ["items", "spread", "cornerDiffs"];     // 이 안의 시간은 코너 구간 시간이라 ms 그대로

    /// <summary>랩타임(ms)을 "1:48.123"으로 바꾼다. 클로드가 직접 나누다 틀리지 않게.</summary>
    private static JsonNode? Readable(JsonNode? n, string key = "", bool corner = false)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var (k, v) in o.ToList())
                {
                    var r = Readable(v, k, corner || CornerParts.Contains(k));
                    if (!ReferenceEquals(r, v)) o[k] = r;
                }
                return o;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++) { var r = Readable(a[i], key, corner); if (!ReferenceEquals(r, a[i])) a[i] = r; }
                return a;
            case JsonValue val when !corner && LapKeys.Contains(key) && val.TryGetValue(out double d) && d >= 5000: return Format.Lap(d);
            default: return n;
        }
    }

    private static void Drop(JsonNode? n, params string[] keys) { if (n is JsonObject o) foreach (var k in keys) o.Remove(k); }

    private static JsonObject LapNode(JsonNode n)
    {
        var o = n.AsObject();
        Drop(o, "car", "at", "when", "clean", "valid", "pit", "sessionId");      // status에 유효·무효·피트가 글로 들어 있다
        if (o["cond"] is null) o.Remove("cond");
        return o;
    }

    private JsonObject Out(JsonObject o, string track, string? car)
    {
        var r = new JsonObject { ["track"] = wiki.Track(track) };
        if (car != null) r["car"] = wiki.Car(car);
        foreach (var (k, v) in o.ToList()) { o.Remove(k); if (!r.ContainsKey(k)) r[k] = v; }
        Readable(r);
        r["units"] = Units;
        return r;
    }

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    /// <summary>코너 번호가 있는 항목들에 도감 이름을 붙인다.</summary>
    private void Name(string track, JsonArray? corners, int points, params JsonNode?[] lists)
    {
        if (corners == null) return;
        var names = wiki.CornerNames(track, corners.Select(c => (c!["n"]!.GetValue<int>(), c["apex"]!.GetValue<double>() / points, c["left"]!.GetValue<bool>())));
        foreach (var item in lists.OfType<JsonArray>().SelectMany(l => l).OfType<JsonObject>())
        {
            if (item["n"] is JsonValue v && v.TryGetValue(out int n)) { if (names.TryGetValue(n, out var s)) item["name"] = s; }
            else if (item["ns"] is JsonArray ns && ns.Select(x => names.GetValueOrDefault(x!.GetValue<int>())).OfType<string>().ToList() is { Count: > 0 } many)
                item["names"] = new JsonArray([.. many.Select(x => (JsonNode)x)]);
        }
    }

    /// <summary>무효 분석에서 지도 좌표를 빼고 횟수와 까닭만 남긴다.</summary>
    private void TidyOff(JsonObject o, string track, params JsonNode?[] also)
    {
        if (o["offtrack"] is not JsonObject off) return;
        int n = off["ta"]?["x"]?.AsArray().Count ?? 1000;
        Name(track, off["corners"]?.AsArray(), n, [off["why"], .. also]);
        Drop(off, "ta", "sectorIdx", "corners", "points", "circuit", "lengthM");
    }

    // ---- 답 ----

    public string Combos()
    {
        var targets = store.Targets().ToDictionary(t => (t.Track, t.Car), t => t.Ms);
        var list = store.ComboStats().OrderByDescending(x => x.LastAt).Select(x => (JsonNode)new JsonObject
        {
            ["track"] = wiki.Track(x.Track), ["car"] = wiki.Car(x.Car), ["laps"] = x.Laps, ["best"] = x.BestMs is int b ? Format.Lap(b) : null,
            ["target"] = targets.TryGetValue((x.Track, x.Car), out int g) ? Format.Lap(g) : null, ["last"] = x.LastAt.ToString("yyyy-MM-dd HH:mm"),
        });
        return DashJson.S(new JsonObject { ["now"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["combos"] = new JsonArray([.. list]) });
    }

    public string Sessions(string? track, string? car, string? from, string? to, int limit)
    {
        string? t = string.IsNullOrWhiteSpace(track) ? null : Pick(track, null).Track;
        string? c = string.IsNullOrWhiteSpace(car) ? null : Pick(track, car).Car;
        DateTime? a = Date(from), b = Date(to)?.AddDays(1);
        var all = store.Sessions(t, c).Where(s => (a == null || s.StartedAt >= a) && (b == null || s.StartedAt < b)).ToList();
        var shown = all.Take(Math.Clamp(limit, 1, 100)).ToList();
        var notes = store.Notes(shown.Select(s => s.Id));
        return DashJson.S(new JsonObject
        {
            ["found"] = all.Count, ["shown"] = shown.Count,
            ["sessions"] = new JsonArray([.. shown.Select(s => (JsonNode)new JsonObject
            {
                ["sessionId"] = s.Id, ["started"] = s.StartedAt.ToString("yyyy-MM-dd HH:mm"), ["type"] = Format.Session(s.SessionType), ["track"] = wiki.Track(s.Track), ["car"] = wiki.Car(s.Car),
                ["laps"] = s.Laps, ["validLaps"] = s.ValidLaps, ["best"] = s.BestMs is int m ? Format.Lap(m) : null, ["mean"] = s.MeanMs is double v ? Format.Lap(v) : null,
                ["note"] = notes.GetValueOrDefault(s.Id),
            })]),
        });
    }

    public string Laps(string? track, string? car, long? sessionId, string? from, string? to, bool includeInvalid, int limit)
    {
        string t, c;
        if (sessionId is long sid)
        {
            var s = store.Sessions(null, null).FirstOrDefault(x => x.Id == sid) ?? throw new ArgumentException($"세션 {sid}이(가) 없습니다.");
            (t, c) = (s.Track, s.Car);
        }
        else (t, c) = Pick(track, car);
        DateTime? a = Date(from), b = Date(to)?.AddDays(1);
        var all = store.Laps(t, c, includeInvalid: true)
            .Where(l => (sessionId == null || l.SessionId == sessionId) && (a == null || l.RecordedAt >= a) && (b == null || l.RecordedAt < b)).ToList();
        var pool = all.Where(l => includeInvalid || l.IsClean).ToList();
        var shown = pool.TakeLast(Math.Clamp(limit, 1, MaxLaps)).ToList();
        var cond = store.Conditions(shown.Select(l => l.Id));
        var st = Stats.Summarize(all);
        var fast = all.Where(l => l.IsClean).OrderBy(l => l.LapTimeMs).ToList();
        var o = Parse(DashJson.S(new
        {
            validLaps = st.CleanCount, totalLaps = all.Count, best = st.BestMs, bestLapId = fast.FirstOrDefault()?.Id, mean = st.MeanMs, sd = st.StdevMs is double d ? Math.Round(d) : (double?)null, bestSectors = st.BestSectors,
            target = store.Target(t, c), shown = shown.Count, matched = pool.Count,
            laps = shown.Select(l => WebData.Lap(l, DateTime.Now, cond.GetValueOrDefault(l.Id))),
        }));
        foreach (var l in o["laps"]!.AsArray()) LapNode(l!);
        return DashJson.S(Out(o, t, c));
    }

    public string Day(string? track, string? car, string? date)
    {
        var (t, c) = Pick(track, car);
        var o = Parse(WebData.Day(store, t, c, Date(date)?.ToString("yyyy-MM-dd")));
        o["drivenDates"] = new JsonArray([.. o["dates"]!.AsArray().TakeLast(30).Select(d => (JsonNode)$"{d!["date"]} ({d["laps"]}랩)")]);
        Drop(o, "dates", "noToday");
        TidyOff(o, t, o["potential"]?["items"], o["spread"]);
        var laps = o["day"]!["laps"]!.AsArray();
        while (laps.Count > MaxLaps) laps.RemoveAt(0);
        foreach (var l in laps) LapNode(l!);
        foreach (var x in o["aborts"]!.AsArray()) Drop(x, "at", "sessionId");
        o["notes"] = new JsonArray([.. o["notes"]!.AsObject().Select(k => (JsonNode)k.Value!.GetValue<string>())]);
        return DashJson.S(Out(o, t, c));
    }

    public string Analyze(string? track, string? car)
    {
        var (t, c) = Pick(track, car);
        var o = Parse(WebData.Overall(store, t, c));
        TidyOff(o, t, o["potential"]?["items"]);
        foreach (var d in o["days"]!.AsArray()) Drop(d, "label");
        while (o["days"]!.AsArray().Count > 60) o["days"]!.AsArray().RemoveAt(0);
        o["target"] = store.Target(t, c);
        return DashJson.S(Out(o, t, c));
    }

    private LapRow Traced(long id)
    {
        var l = store.Lap(id) ?? throw new ArgumentException($"랩 {id}이(가) 없습니다.");
        return l.HasTrace ? l : throw new ArgumentException($"랩 {id}에는 주행 기록(속도·페달)이 없어 코너를 볼 수 없습니다.");
    }

    /// <summary>a를 비우면 가장 최근 랩, b를 비우면 같은 서킷·차량의 개인 최고.</summary>
    public string Compare(long? a, long? b, string? track, string? car)
    {
        LapRow la;
        if (a is long ai) la = Traced(ai);
        else
        {
            var (t, c) = Pick(track, car);
            la = store.LapsWithTrace(t, c).FirstOrDefault(l => !l.IsPit && l.Id != b) ?? throw new ArgumentException("비교할 주행 기록이 없습니다.");
        }
        var lb = b is long bi ? Traced(bi)
            : store.LapsWithTrace(la.Track, la.Car).Where(l => l.IsClean && l.Id != la.Id).MinBy(l => l.LapTimeMs) ?? throw new ArgumentException("비교할 다른 유효 랩이 없습니다.");
        if (la.Track != lb.Track) throw new ArgumentException("같은 서킷에서 달린 랩끼리만 비교할 수 있습니다.");
        var o = Parse(WebData.Compare(store, la.Id, lb.Id));
        if (o["ok"]?.GetValue<bool>() != true) throw new ArgumentException("두 랩을 비교할 수 없습니다.");
        Name(la.Track, o["corners"]?.AsArray(), o["ta"]!["x"]!.AsArray().Count, o["cornerDiffs"], o["summary"]?["items"]);
        o["lapDiffMs"] = la.LapTimeMs - lb.LapTimeMs;
        Drop(o, "ok", "ta", "tb", "dom", "sectorIdx", "corners", "circuit");
        foreach (var (k, l) in new[] { ("a", la), ("b", lb) }) { LapNode(o[k]!)["car"] = wiki.Car(l.Car); }
        o["reading"] = "deltaMs와 lapDiffMs는 음수면 A가 빠름. brakeLaterM은 양수면 A가 그만큼 늦게 브레이크를 밟음. summary는 느린 쪽(slow)이 시간을 가장 많이 잃은 코너와 이유";
        return DashJson.S(Out(o, la.Track, null));
    }

    public string LapCornersOf(long? lapId, int? corner, string? track, string? car)
    {
        LapRow l;
        if (lapId is long id) l = Traced(id);
        else { var (t, c) = Pick(track, car); l = store.BestLapWithTrace(t, c) ?? throw new ArgumentException("주행 기록이 있는 유효 랩이 없습니다."); }
        var trace = store.LoadTrace(l.Id)!;
        var best = store.BestLapWithTrace(l.Track, l.Car);
        var shape = best == null ? trace : store.LoadTrace(best.Id) is { } s && s.Points == trace.Points ? s : trace;
        var o = new JsonObject { ["lap"] = LapNode(JsonNode.Parse(DashJson.S(WebData.Lap(l, DateTime.Now, store.Conditions([l.Id]).GetValueOrDefault(l.Id))))!) };
        var found = Corners.Detect(shape);
        var list = JsonNode.Parse(DashJson.S(LapCorners.Of(trace, shape).Where(c => corner == null || c.Corner == corner)
            .Select(c => new { n = c.Corner, left = c.Left, c.EntrySpeed, c.MinSpeed, c.ExitSpeed, c.BrakeBeforeApexM, c.MaxBrakePct, c.FullThrottleAfterApexM, c.TimeMs })))!.AsArray();
        if (list.Count == 0) throw new ArgumentException($"{corner}번 코너가 없습니다. 이 서킷에서 찾은 코너는 {found.Count}개입니다.");
        Name(l.Track, JsonNode.Parse(DashJson.S(found.Select(c => new { n = c.Number, apex = c.Apex, left = c.Left })))!.AsArray(), shape.Points, list);
        o["corners"] = list;
        if (corner is int k)
            o["points"] = JsonNode.Parse(DashJson.S(LapCorners.Points(trace, shape, k)));
        return DashJson.S(Out(o, l.Track, l.Car));
    }

    public string Week(int back)
    {
        var o = Parse(WebData.Week(store, Math.Clamp(back, 0, 520)));
        foreach (var c in o["combos"]!.AsArray())
        {
            c!["track"] = c["trackName"] is null ? null : wiki.Track(c["track"]!.GetValue<string>());
            c["car"] = wiki.Car(c["car"]!.GetValue<string>());
            Drop(c, "trackName");
        }
        Drop(o, "current", "back");
        Readable(o);
        o["reading"] = "before는 그 주 전까지의 개인 최고, pbs는 그 주에 개인 최고를 새로 쓴 횟수, prev는 그 전 주의 합계";
        return DashJson.S(o);
    }

    public string Cars(string? track)
    {
        string t = Pick(track, null).Track;
        var o = Parse(WebData.TrackCars(store, t));
        foreach (var c in o["cars"]!.AsArray()) { c!["car"] = wiki.Car(c["car"]!.GetValue<string>()); Drop(c, "bestWhen", "lastWhen"); }
        Drop(o, "name");
        return DashJson.S(Out(o, t, null));
    }

    public string Fuel(string? track, string? car, double minutes, string? lapTime, double? perLap, int spare)
    {
        if (minutes is not (> 0 and <= 1440)) throw new ArgumentException("레이스 시간은 1분에서 1440분 사이로 적어 주세요.");
        var (t, c) = Pick(track, car);
        var (per, ms) = store.FuelBase(t, c);
        if (perLap is double p) per = (float)p;
        if (!string.IsNullOrWhiteSpace(lapTime)) ms = Format.ParseLap(lapTime) ?? throw new ArgumentException("랩타임은 2:03.500처럼 적어 주세요.");
        if (per is not float f || ms is not int m) throw new ArgumentException("이 서킷·차량으로 달린 랩의 연료나 랩타임 기록이 없습니다. 랩타임(lapTime)과 랩당 연료(perLap)를 알려 주세요.");
        spare = Math.Clamp(spare, 0, 3);
        var plan = FuelPlan.Build(0, f, m, minutes * 60000, 0, spare) ?? throw new ArgumentException("이 값으로는 계산할 수 없습니다.");
        return DashJson.S(new JsonObject
        {
            ["track"] = wiki.Track(t), ["car"] = wiki.Car(c), ["minutes"] = minutes, ["lapTime"] = Format.Lap(m), ["perLapL"] = Math.Round(f, 2), ["raceLaps"] = plan.Laps, ["spareLaps"] = spare,
            ["needL"] = Math.Round(plan.Need, 1), ["fillL"] = plan.Add, ["reading"] = "fillL이 여유 랩까지 더해 출발할 때 넣을 연료. 포메이션 랩에 쓰는 연료는 들어 있지 않다",
        });
    }

    /// <summary>도감의 서킷 설명과 코너 공략. 달린 적 없는 서킷도 된다.</summary>
    public string TrackGuide(string? track)
    {
        string id = string.IsNullOrWhiteSpace(track) ? Pick(null, null).Track : Match(wiki.TrackIds, track, wiki.Track, Format.Track) switch
        {
            [var one] => one, [] => throw new ArgumentException($"도감에 없는 서킷입니다: {track}"), var many => throw new ArgumentException($"어느 서킷인지 골라 주세요: {string.Join(", ", many.Select(wiki.Track))}"),
        };
        var d = wiki.TrackDoc(id) ?? throw new ArgumentException("도감에 없는 서킷입니다.");
        return DashJson.S(new JsonObject
        {
            ["track"] = wiki.Track(id), ["official"] = d["official"]?.DeepClone(), ["km"] = d["km"]?.DeepClone(), ["summary"] = d["one"]?.DeepClone(), ["intro"] = d["intro"]?.DeepClone(),
            ["corners"] = new JsonArray([.. d["corners"]!.AsArray().Select(k => (JsonNode)new JsonObject { ["n"] = k!["n"]!.DeepClone(), ["name"] = k["name"]?.DeepClone(), ["direction"] = k["left"]!.GetValue<bool>() ? "왼쪽" : "오른쪽", ["tip"] = k["tip"]?.DeepClone() })]),
            ["reading"] = "코너 번호는 도감 번호다. 주행 기록에서 앱이 찾은 코너 번호와 다를 수 있으니 이름으로 맞춰 본다",
        });
    }
}
