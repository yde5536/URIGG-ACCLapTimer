using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 원래 아세토코르사(AC1) 차·서킷의 보이는 이름.
/// AC1은 공유 메모리에 폴더 이름(ks_porsche_911_gt3_r_2016 등)만 알려 주므로, 게임 폴더의
/// content/cars/차/ui/ui_car.json, content/tracks/서킷/ui/(레이아웃/)ui_track.json 의 "name"을 읽는다.
/// 모드 차·서킷도 같은 파일을 갖고 있어서 그대로 된다. 한 번 읽은 이름은 DB에 남겨 게임이 꺼져 있어도 보이게 한다.
/// </summary>
public static partial class ContentNames
{
    private static readonly ConcurrentDictionary<string, string> Names = new();

    /// <summary>저장해 둔 이름을 불러온다 (프로그램 시작, DB를 바꿀 때).</summary>
    public static void Load(LapStore store)
    {
        Names.Clear();
        foreach (var (id, name) in store.ContentNames()) Names[id] = name;
    }

    public static string? Get(string id) => Names.TryGetValue(id, out var n) ? n : null;

    public static IReadOnlyDictionary<string, string> All => Names;

    /// <summary>시험용·직접 지정.</summary>
    public static void Set(string id, string name) => Names[id] = name;

    /// <summary>
    /// 처음 보는 AC1 차·서킷이면 게임 폴더에서 이름을 읽어 저장한다. 바뀐 게 있으면 true.
    /// trackId = "ac:서킷" 또는 "ac:서킷/레이아웃", carId = "ac:차".
    /// </summary>
    public static bool Learn(LapStore store, string? acRoot, string trackId, string carId)
    {
        if (acRoot == null) return false;
        bool changed = false;
        if (trackId.StartsWith(AcLayout.Prefix) && !Names.ContainsKey(trackId))
        {
            var parts = trackId[AcLayout.Prefix.Length..].Split('/', 2);
            var dir = Path.Combine(acRoot, "content", "tracks", parts[0], "ui");
            var file = parts.Length > 1 ? Path.Combine(dir, parts[1], "ui_track.json") : Path.Combine(dir, "ui_track.json");
            if (ReadName(file) is { } n) { Names[trackId] = n; store.SetContentName(trackId, n); changed = true; }
        }
        if (carId.StartsWith(AcLayout.Prefix) && !Names.ContainsKey(carId))
        {
            var file = Path.Combine(acRoot, "content", "cars", carId[AcLayout.Prefix.Length..], "ui", "ui_car.json");
            if (ReadName(file) is { } n) { Names[carId] = n; store.SetContentName(carId, n); changed = true; }
        }
        return changed;
    }

    /// <summary>
    /// ui_*.json의 "name". 모드 파일은 JSON 규칙을 어긴 것(끝 쉼표, 따옴표 안 줄바꿈 등)이 흔해서,
    /// 정식으로 못 읽으면 "name": "…" 부분만 찾아 읽는다.
    /// </summary>
    public static string? ReadName(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var text = File.ReadAllText(file);
            try
            {
                using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (doc.RootElement.TryGetProperty("name", out var v) && v.ValueKind == JsonValueKind.String) return Clean(v.GetString());
            }
            catch (JsonException) { }
            var m = NameRx().Match(text);
            return m.Success ? Clean(m.Groups[1].Value) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string? Clean(string? s)
    {
        s = s?.Trim();
        return string.IsNullOrEmpty(s) ? null : s.Length > 80 ? s[..80] : s;
    }

    [GeneratedRegex("\"name\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex NameRx();
}
