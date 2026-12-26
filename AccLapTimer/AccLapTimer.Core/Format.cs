namespace AccLapTimer.Core;

public static class Format
{
    /// <summary>랩 상태 글: 유효, 무효 (트랙 이탈), 피트 랩 등.</summary>
    public static string LapStatus(LapRow l) =>
        !l.IsValid ? (l.IsPit ? "무효 · 피트" : "무효 (트랙 이탈)") : l.IsPit ? (l.LapNumber <= 1 ? "피트 아웃 랩" : "피트 랩") : "유효";

    /// <summary>밀리초를 m:ss.mmm (1분 미만은 ss.mmm) 형식으로.</summary>
    public static string Lap(double? ms)
    {
        if (ms == null) return "—";
        long v = (long)Math.Round(ms.Value);
        string sign = v < 0 ? "−" : "";
        v = Math.Abs(v);
        long m = v / 60000, s = v % 60000 / 1000, milli = v % 1000;
        return m > 0 ? $"{sign}{m}:{s:00}.{milli:000}" : $"{sign}{s}.{milli:000}";
    }

    /// <summary>
    /// 언제인지 알아보기 쉽게: "오늘 오후 3:20", "어제 오전 9:05", "3일 전 (목) 오후 8:10", "11월 2일 오후 2:00", 다른 해면 "2025년 11월 2일 …".
    /// </summary>
    public static string When(DateTime t, DateTime now)
    {
        int h = t.Hour % 12 == 0 ? 12 : t.Hour % 12;
        string time = $"{(t.Hour < 12 ? "오전" : "오후")} {h}:{t.Minute:00}";
        int days = (now.Date - t.Date).Days;
        string day = days switch
        {
            0 => "오늘",
            1 => "어제",
            >= 2 and < 7 => $"{days}일 전 ({"일월화수목금토"[(int)t.DayOfWeek]})",
            _ when t.Year == now.Year => $"{t.Month}월 {t.Day}일",
            _ => $"{t.Year}년 {t.Month}월 {t.Day}일",
        };
        return $"{day} {time}";
    }

    /// <summary>"2:03.500" · "1:02:03.5" · "123.456" → ms.</summary>
    public static int? ParseLap(string s)
    {
        var parts = s.Replace(',', '.').Split(':');
        if (parts.Length > 3 || !double.TryParse(parts[^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sec) || sec < 0) return null;
        double total = sec;
        for (int i = parts.Length - 2, mul = 60; i >= 0; i--, mul *= 60)
        {
            if (!int.TryParse(parts[i], out int v) || v < 0) return null;
            total += v * mul;
        }
        return (int)Math.Round(total * 1000);
    }

    /// <summary>차이 표시: +0.079 / −0.214.</summary>
    public static string Delta(double ms) => (ms < 0 ? "−" : "+") + (Math.Abs(ms) / 1000).ToString("0.000");

    /// <summary>
    /// ACC 내부 서킷 이름을 보기 좋게. 모르는 이름은 첫 글자만 대문자로.
    /// AC1 서킷(ac:…)은 게임 폴더에서 읽어 둔 이름, 없으면 폴더 이름을 다듬어서.
    /// </summary>
    public static string Track(string id) => id.StartsWith(Shm.AcLayout.Prefix)
        ? ContentNames.Get(id) ?? Pretty(id[Shm.AcLayout.Prefix.Length..].Replace('/', ' '))
        : AccTrack(id);

    /// <summary>폴더 이름 다듬기: ks_ 떼고, _를 띄어쓰기로, 첫 글자 대문자.</summary>
    public static string Pretty(string id)
    {
        if (id.StartsWith("ks_")) id = id[3..];
        id = id.Replace('_', ' ').Trim();
        return id.Length > 0 ? char.ToUpper(id[0]) + id[1..] : id;
    }

    private static string AccTrack(string id) => id switch
    {
        "monza" => "Monza", "spa" => "Spa-Francorchamps", "nurburgring" => "Nürburgring", "nurburgring_24h" => "Nürburgring 24h",
        "silverstone" => "Silverstone", "brands_hatch" => "Brands Hatch", "barcelona" => "Barcelona", "hungaroring" => "Hungaroring",
        "misano" => "Misano", "paul_ricard" => "Paul Ricard", "zandvoort" => "Zandvoort", "zolder" => "Zolder",
        "imola" => "Imola", "kyalami" => "Kyalami", "laguna_seca" => "Laguna Seca", "mount_panorama" => "Mount Panorama",
        "suzuka" => "Suzuka", "oulton_park" => "Oulton Park", "donington" => "Donington", "snetterton" => "Snetterton",
        "cota" => "COTA", "indianapolis" => "Indianapolis", "watkins_glen" => "Watkins Glen", "valencia" => "Valencia",
        "red_bull_ring" => "Red Bull Ring", "nordschleife" => "Nordschleife",
        _ => id.Length > 0 ? char.ToUpper(id[0]) + id[1..].Replace('_', ' ') : id,
    };

    /// <summary>서킷 정식 명칭과 나라 (트랙 지도 머리글용). 모르는 서킷은 null.</summary>
    public static (string Official, string Country)? Circuit(string id) => id switch
    {
        "monza" => ("Autodromo Nazionale Monza", "이탈리아"),
        "spa" => ("Circuit de Spa-Francorchamps", "벨기에"),
        "nurburgring" => ("Nürburgring GP-Strecke", "독일"),
        "nurburgring_24h" => ("Nürburgring 24h (GP-Strecke + Nordschleife)", "독일"),
        "nordschleife" => ("Nürburgring Nordschleife", "독일"),
        "silverstone" => ("Silverstone Circuit", "영국"),
        "brands_hatch" => ("Brands Hatch Circuit", "영국"),
        "oulton_park" => ("Oulton Park Circuit", "영국"),
        "donington" => ("Donington Park", "영국"),
        "snetterton" => ("Snetterton Circuit", "영국"),
        "barcelona" => ("Circuit de Barcelona-Catalunya", "스페인"),
        "valencia" => ("Circuit Ricardo Tormo", "스페인"),
        "hungaroring" => ("Hungaroring", "헝가리"),
        "misano" => ("Misano World Circuit Marco Simoncelli", "이탈리아"),
        "imola" => ("Autodromo Internazionale Enzo e Dino Ferrari", "이탈리아"),
        "paul_ricard" => ("Circuit Paul Ricard", "프랑스"),
        "zandvoort" => ("Circuit Zandvoort", "네덜란드"),
        "zolder" => ("Circuit Zolder", "벨기에"),
        "kyalami" => ("Kyalami Grand Prix Circuit", "남아프리카공화국"),
        "laguna_seca" => ("WeatherTech Raceway Laguna Seca", "미국"),
        "cota" => ("Circuit of the Americas", "미국"),
        "indianapolis" => ("Indianapolis Motor Speedway", "미국"),
        "watkins_glen" => ("Watkins Glen International", "미국"),
        "mount_panorama" => ("Mount Panorama Circuit", "호주"),
        "suzuka" => ("Suzuka International Racing Course", "일본"),
        "red_bull_ring" => ("Red Bull Ring", "오스트리아"),
        _ => null,
    };

    public static string Session(string s) => s switch
    {
        "PRACTICE" => "연습", "QUALIFY" => "예선", "RACE" => "레이스", "HOTLAP" => "핫랩", "TIME_ATTACK" => "타임어택",
        "HOTSTINT" => "핫스틴트", "HOTLAP_SUPERPOLE" => "슈퍼폴", _ => s,
    };

    public static string Tyre(string t) => t switch { "dry_compound" => "드라이", "wet_compound" => "웻", "" => "—", _ => t };
}
