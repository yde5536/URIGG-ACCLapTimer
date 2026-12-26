namespace AccLapTimer.App;

/// <summary>
/// 시작점. 보통은 창을 띄우고, Claude 앱이 --claude로 실행하면 창 없이 기록을 읽어 답하기만 한다.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(ClaudeHost.Arg)) return ClaudeHost.Run();
        // 제거할 때 설치 프로그램이 부른다: Claude 앱에 남은 연결을 지운다
        if (args.Contains("--claude-unlink")) { try { ClaudeLink.Unlink(); } catch (Exception) { } return 0; }
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
