using System.ComponentModel;
using System.IO;
using AccLapTimer.Core;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AccLapTimer.App;

/// <summary>
/// Claude 앱이 실행하는 창 없는 랩노트 (MCP 서버). 표준 입출력으로 묻고 답한다.
/// 기록 파일은 읽기 전용으로만 열고, 접속 키 같은 설정은 어떤 답에도 넣지 않는다. 랩노트가 꺼져 있어도 된다.
/// </summary>
public static class ClaudeHost
{
    public const string Arg = "--claude";

    private static string Text(string name)
    {
        using var s = typeof(ClaudeHost).Assembly.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private static readonly Lazy<WikiBook> Wiki = new(() => new WikiBook(Text("Web.wiki-tracks.js"), Text("Web.wiki-cars.js")));

    public static int Run()
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "urigg-lapnote", Title = "URIGG 랩노트", Version = Updater.Current.ToString() },
            ServerInstructions = Intro(),
            ToolCollection = Tools(),
        };
        // 표준 출력은 답하는 데만 쓴다. 다른 글이 섞이면 Claude 앱이 읽지 못한다.
        var server = McpServer.Create(new StdioServerTransport(options), options);
        try { server.RunAsync().GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
        return 0;
    }

    private static string Intro()
    {
        string note = AppSettings.Load().ClaudeNote.Trim();
        return Text("Claude.intro.md").Trim() + (note.Length > 0 ? "\n\n사용자가 적어 둔 정보:\n" + note : "");
    }

    /// <summary>기록을 읽어 답한다. 잘못된 요청은 까닭을 글로 돌려줘 클로드가 고쳐 물을 수 있게 한다.</summary>
    private static CallToolResult Ask(Func<ClaudeTools, string> f)
    {
        // 설정을 매번 읽는다: 앱에서 기록 파일을 옮겨도 바로 따라간다
        try
        {
            var store = LapStore.OpenReadOnly(AppSettings.Load().DbPath);
            try { ContentNames.Load(store); }     // AC1 차·서킷 이름
            catch (Microsoft.Data.Sqlite.SqliteException) { }     // 1.22.0 전에 만든 기록 파일에는 아직 이름표가 없다
            return Reply(f(new ClaudeTools(store, Wiki.Value)));
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException) { return Reply(ex is FileNotFoundException ? "아직 기록이 없습니다. 랩노트를 켜고 ACC에서 달리면 생깁니다." : ex.Message, true); }
        catch (Exception ex) { return Reply($"기록을 읽지 못했습니다. 랩노트를 한 번 켠 뒤 다시 해 보세요. ({ex.Message})", true); }
    }

    private static CallToolResult Reply(string text, bool error = false) => new() { Content = [new TextContentBlock { Text = text }], IsError = error };

    private const string TrackHelp = "서킷 이름 (한국어, 영어, 일부만도 됨). 비우면 가장 최근에 달린 서킷";
    private const string CarHelp = "차 이름 (한국어, 게임 이름, 일부만도 됨). 비우면 그 서킷에서 가장 최근에 탄 차";

    private static McpServerPrimitiveCollection<McpServerTool> Tools()
    {
        var list = new McpServerPrimitiveCollection<McpServerTool>();
        void Add(string name, string title, string about, Delegate d) => list.Add(McpServerTool.Create(d, new McpServerToolCreateOptions
        { Name = name, Title = title, Description = about, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false }));

        Add("about_lapnote", "랩노트 설명", "랩노트 앱의 기능, 쓰는 법, 용어와 계산 방법, 버전과 최근에 바뀐 점. 앱에 대해 묻거나 결과의 용어를 설명할 때 쓴다.",
            ([Description("기능, 사용법, 용어, 버전 중 하나. 비우면 전부")] string? topic = null) => Reply(About(topic)));
        Add("list_combos", "달린 서킷과 차", "기록이 있는 서킷·차량 조합 전부: 랩 수, 최고, 목표 랩타임, 마지막으로 달린 때 (최근 순). 지금 시각도 준다.",
            () => Ask(t => t.Combos()));
        Add("list_sessions", "세션 목록", "세션 목록 (최근 순): 언제, 연습·예선·레이스, 랩 수, 최고, 메모. 날짜나 서킷으로 거를 수 있다.",
            ([Description("서킷. 비우면 전부")] string? track = null, [Description("차. 비우면 전부")] string? car = null,
             [Description("이 날부터 (2026-01-31)")] string? from = null, [Description("이 날까지")] string? to = null, [Description("최대 몇 개 (1~100)")] int limit = 20) =>
                Ask(t => t.Sessions(track, car, from, to, limit)));
        Add("list_laps", "랩 목록", "한 서킷·차량(또는 세션 하나)의 랩: 랩타임, 섹터, 상태, 달린 조건(온도·타이어·연료·공기압), 랩 번호(id). 최고와 평균도 준다. 최근 랩부터 limit개를 오래된 순으로.",
            ([Description(TrackHelp)] string? track = null, [Description(CarHelp)] string? car = null, [Description("세션 번호 (list_sessions의 sessionId)")] long? sessionId = null,
             [Description("이 날부터 (2026-01-31)")] string? from = null, [Description("이 날까지")] string? to = null,
             [Description("무효 랩과 피트 랩도 넣을지")] bool includeInvalid = false, [Description("최대 몇 랩 (1~150)")] int limit = 40) =>
                Ask(t => t.Laps(track, car, sessionId, from, to, includeInvalid, limit)));
        Add("get_day", "하루 돌아보기", "하루 달린 것 전부: 랩, 최고와 빠른 5랩 평균, 지난번 달린 날과 비교(prev), 코너별로 줄일 수 있는 시간(potential), 코너별 꾸준함(spread), 무효가 된 코너와 까닭(offtrack), 메모.",
            ([Description(TrackHelp)] string? track = null, [Description(CarHelp)] string? car = null, [Description("날짜 (2026-01-31). 비우면 오늘, 오늘 기록이 없으면 마지막으로 달린 날")] string? date = null) =>
                Ask(t => t.Day(track, car, date)));
        Add("analyze", "전체 분석", "한 서킷·차량의 전체 기간 분석: 날짜별 최고와 빠른 5랩 평균(days), 이론 최고와 코너별로 줄일 수 있는 시간(potential), 무효가 자주 나는 코너와 까닭(offtrack), 목표.",
            ([Description(TrackHelp)] string? track = null, [Description(CarHelp)] string? car = null) => Ask(t => t.Analyze(track, car)));
        Add("compare_laps", "두 랩 비교", "두 랩을 코너별로 비교: 시간 차이, 최저 속도, 브레이크 시점, 가장 많이 잃은 코너와 이유, 두 랩의 조건. 같은 서킷이면 다른 차끼리도 된다.",
            ([Description("랩 A의 id. 비우면 가장 최근 랩")] long? lapA = null, [Description("랩 B의 id. 비우면 같은 서킷·차량의 개인 최고")] long? lapB = null,
             [Description("lapA를 비웠을 때 서킷")] string? track = null, [Description("lapA를 비웠을 때 차")] string? car = null) => Ask(t => t.Compare(lapA, lapB, track, car)));
        Add("lap_corners", "랩의 코너별 주행", "랩 하나의 코너마다 진입·최저·탈출 속도, 브레이크를 밟은 거리와 세기, 풀 스로틀 시점, 걸린 시간. corner를 주면 그 코너의 속도·스로틀·브레이크를 약 12m 간격으로도 준다(points의 m은 코너 꼭짓점까지의 거리, 음수가 그 앞).",
            ([Description("랩 id. 비우면 개인 최고 랩")] long? lapId = null, [Description("코너 번호 하나만 자세히")] int? corner = null,
             [Description("lapId를 비웠을 때 서킷")] string? track = null, [Description("lapId를 비웠을 때 차")] string? car = null) => Ask(t => t.LapCornersOf(lapId, corner, track, car)));
        Add("get_week", "한 주 요약", "한 주(월~일) 연습 요약: 날마다 랩 수와 시간, 서킷·차량별 최고와 개인 최고를 새로 쓴 횟수, 전 주와 비교.",
            ([Description("몇 주 전 (0 = 이번 주)")] int weeksAgo = 0) => Ask(t => t.Week(weeksAgo)));
        Add("compare_cars", "차별 기록", "한 서킷에서 타 본 차들의 최고, 섹터, 빠른 5랩 평균, 랩 수를 빠른 순으로.",
            ([Description(TrackHelp)] string? track = null) => Ask(t => t.Cars(track)));
        Add("fuel_plan", "레이스 연료 계산", "레이스 시간으로 출발할 때 넣을 연료를 계산한다. 랩타임과 랩당 연료는 최근 기록에서 채우고, 직접 줄 수도 있다.",
            ([Description("레이스 시간 (분)")] double minutes, [Description(TrackHelp)] string? track = null, [Description(CarHelp)] string? car = null,
             [Description("랩타임 (예: 1:48.5)")] string? lapTime = null, [Description("랩당 연료 (L)")] double? perLap = null, [Description("여유 랩 (0~3)")] int spareLaps = 1) =>
                Ask(t => t.Fuel(track, car, minutes, lapTime, perLap, spareLaps)));
        Add("track_guide", "서킷 도감", "랩노트 도감의 서킷 소개와 코너 이름, 코너별 공략. 달린 적 없는 서킷도 된다.",
            ([Description("서킷 이름. 비우면 가장 최근에 달린 서킷")] string? track = null) => Ask(t => t.TrackGuide(track)));
        return list;
    }

    public static string About(string? topic)
    {
        var parts = Text("Claude.guide.md").ReplaceLineEndings("\n").Split("\n# ").Select(p => p.TrimStart('#', ' ').Trim())
            .Append($"버전\n지금 버전: {Updater.Current}\n\n최근에 바뀐 점:\n{WikiBook.Changes(Text("Web.changelog.js"))}").ToList();
        var pick = string.IsNullOrWhiteSpace(topic) ? parts : parts.Where(p => p.StartsWith(topic.Trim())).ToList();
        return Text("Claude.intro.md").Split('\n')[0].Trim() + "\n\n" + string.Join("\n\n", (pick.Count > 0 ? pick : parts).Select(p => "# " + p));
    }
}
