using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AccLapTimer.Core;

/// <summary>
/// 도감 자료(wiki-tracks.js, wiki-cars.js)와 패치노트(changelog.js)를 C#에서 읽는다.
/// 화면과 같은 파일을 읽으므로 이름과 설명이 따로 놀지 않는다. 클로드 연결에서 쓴다.
/// </summary>
public sealed partial class WikiBook
{
    private readonly Dictionary<string, JsonObject> _tracks = [];
    private readonly Dictionary<string, string> _cars = [];
    private readonly JsonNode? _ac;      // AC1 기본 서킷의 이름표

    [GeneratedRegex(@"^WIKI\.(\w+) = (\{.*\});?\s*$", RegexOptions.Multiline)] private static partial Regex TrackLine();
    [GeneratedRegex(@"^const AC_TRACKS = (\{.*\});\s*$", RegexOptions.Multiline)] private static partial Regex AcLine();
    [GeneratedRegex(@"^(\w+): \{\r?\n\s*ko: '((?:[^'\\]|\\.)*)'", RegexOptions.Multiline)] private static partial Regex CarHead();
    [GeneratedRegex(@"\bver: \[(.*?)\]\]", RegexOptions.Singleline)] private static partial Regex CarVer();
    [GeneratedRegex(@"\['([^']*)', '([^']*)'")] private static partial Regex Pair();
    [GeneratedRegex(@"^\d+번 코너$")] private static partial Regex Unnamed();

    public WikiBook(string tracksJs, string carsJs)
    {
        foreach (Match m in TrackLine().Matches(tracksJs))
            if (JsonNode.Parse(m.Groups[2].Value) is JsonObject o) _tracks[m.Groups[1].Value] = o;
        if (AcLine().Match(tracksJs) is { Success: true } a) _ac = JsonNode.Parse(a.Groups[1].Value);
        var heads = CarHead().Matches(carsJs);
        for (int i = 0; i < heads.Count; i++)
        {
            string id = heads[i].Groups[1].Value, ko = heads[i].Groups[2].Value.Replace("\\'", "'");
            string body = carsJs[heads[i].Index..(i + 1 < heads.Count ? heads[i + 1].Index : carsJs.Length)];
            _cars[id] = ko;
            if (CarVer().Match(body) is { Success: true } v)
                foreach (Match p in Pair().Matches(v.Groups[1].Value + "]"))
                    _cars[p.Groups[1].Value] = p.Groups[2].Length > 0 ? $"{ko} · {p.Groups[2].Value}" : ko;
        }
    }

    public int TrackCount => _tracks.Count;
    public int CarCount => _cars.Count;
    public string Track(string id) => IsAc(id) ? AcTrack(id[Shm.AcLayout.Prefix.Length..], id) : _tracks.TryGetValue(id, out var t) ? t["ko"]!.GetValue<string>() : Format.Track(id);
    public string Car(string id) => IsAc(id) ? ContentNames.Get(id) ?? Format.Pretty(id[Shm.AcLayout.Prefix.Length..]) : _cars.GetValueOrDefault(id, id);
    private static bool IsAc(string id) => id.StartsWith(Shm.AcLayout.Prefix);

    /// <summary>AC1 서킷 이름 (base.js의 trackKo와 같은 규칙).</summary>
    private string AcTrack(string path, string id)
    {
        var p = path.Split('/', 2);
        if (_ac?["names"]?[p[0]]?.GetValue<string>() is not { } ko) return Format.Track(id) + " (AC1)";
        string lay = p.Length > 1 ? _ac["layouts"]?[p[1]]?.GetValue<string>() ?? Format.Pretty(p[1]) : "";
        return $"{ko}{(lay.Length > 0 ? " · " + lay : "")} (AC1)";
    }
    public JsonObject? TrackDoc(string id) => _tracks.GetValueOrDefault(id);
    public IEnumerable<string> TrackIds => _tracks.Keys;

    /// <summary>
    /// 앱이 찾은 코너(번호, 한 바퀴 중 위치, 좌우)에 도감의 코너 이름을 붙인다. 화면(base.js의 cornerNames)과 같은 규칙:
    /// 위치가 한 바퀴의 2.5% 안이고 방향이 같은 것을 가까운 것부터 하나씩 짝짓고, 이름 없이 번호로만 부르는 코너는 뺀다.
    /// </summary>
    public Dictionary<int, string> CornerNames(string track, IEnumerable<(int N, double F, bool Left)> corners)
    {
        var names = new Dictionary<int, string>();
        if (IsAc(track)) track = _ac?["wiki"]?[track[Shm.AcLayout.Prefix.Length..]]?.GetValue<string>() ?? "";
        if (!_tracks.TryGetValue(track, out var t)) return names;
        var book = t["corners"]!.AsArray().Select(k => (N: k!["n"]!.GetValue<int>(), F: k["apex"]!.GetValue<double>() / 1000, Left: k["left"]!.GetValue<bool>(), Name: k["name"]!.GetValue<string>())).ToList();
        var pairs = from c in corners from k in book where k.Left == c.Left
                    let g = Math.Abs(k.F - c.F) let d = Math.Min(g, 1 - g) where d <= 0.025 orderby d select (c, k);
        var usedC = new HashSet<int>(); var usedK = new HashSet<int>();
        foreach (var (c, k) in pairs)
        {
            if (usedC.Contains(c.N) || usedK.Contains(k.N)) continue;
            usedC.Add(c.N); usedK.Add(k.N);
            if (!Unnamed().IsMatch(k.Name)) names[c.N] = k.Name;
        }
        return names;
    }

    /// <summary>패치노트 맨 위 몇 버전을 글로.</summary>
    public static string Changes(string changelogJs, int versions = 5)
    {
        var sb = new System.Text.StringBuilder();
        int n = 0;
        foreach (var raw in changelogJs.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("['") && line.EndsWith("["))
            {
                if (++n > versions) break;
                var p = Pair().Match(line);
                sb.Append($"\n{p.Groups[1].Value} ({p.Groups[2].Value})\n");
            }
            else if (n > 0 && line.StartsWith('\'')) sb.Append("- ").Append(line.TrimEnd(',').Trim('\'').Replace("\\'", "'")).Append('\n');
        }
        return sb.ToString().Trim();
    }
}
