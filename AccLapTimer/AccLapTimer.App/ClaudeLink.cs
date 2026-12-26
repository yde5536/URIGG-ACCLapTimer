using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AccLapTimer.App;

/// <summary>
/// PC용 Claude 앱의 설정 파일(claude_desktop_config.json)에 랩노트를 더하고 뺀다. 다른 내용은 그대로 둔다.
///
/// Claude 앱은 랩노트를 켜 둔 동안 계속 실행한다. 설치한 실행 파일을 그대로 쓰게 하면 그 파일이 잠겨 업데이트가 막히므로,
/// 따로 복사해 둔 것을 쓰게 하고, 랩노트가 켜질 때 새 버전으로 바꿔 놓는다.
/// </summary>
public static class ClaudeLink
{
    private const string Name = "urigg-lapnote", File_ = "claude_desktop_config.json";
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // 시험 모드에서는 실제 Claude 앱 설정을 건드리지 않는다
    private static readonly string? TestDir = Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA");
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string CopyDir => Path.Combine(TestDir ?? Path.Combine(Local, "AccLapTimer"), "Claude");
    private static string CopyPath => Path.Combine(CopyDir, "LapNoteClaude.exe");

    /// <summary>
    /// Claude 앱이 설정을 두는 폴더들 (있는 것만). 스토어판은 버전에 따라 Claude-Data 아래나 앱 꾸러미 안에 두고,
    /// 옮겨 간 폴더에는 .user-data-left 표시를 남긴다. 설치 파일판은 %APPDATA%\Claude.
    /// </summary>
    public static List<string> Folders()
    {
        if (TestDir != null) return Directory.Exists(Path.Combine(TestDir, "ClaudeApp")) ? [Path.Combine(TestDir, "ClaudeApp")] : [];
        static IEnumerable<string> Sub(string dir, string pattern) { try { return Directory.Exists(dir) ? Directory.GetDirectories(dir, pattern) : []; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; } }
        var all = Sub(Path.Combine(Local, "Claude-Data"), "*")
            .Concat(Sub(Path.Combine(Local, "Packages"), "Claude_*").Select(p => Path.Combine(p, "LocalCache", "Roaming", "Claude")))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));
        return [.. all.Where(d => Directory.Exists(d) && Directory.GetFiles(d, ".user-data-left*").Length == 0)];
    }

    private static JsonObject Read(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0) return [];
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException();
    }

    public static bool Linked
    {
        get
        {
            foreach (var d in Folders())
                try { if (Read(Path.Combine(d, File_))["mcpServers"]?[Name] != null) return true; }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
            return false;
        }
    }

    /// <summary>연결한다. 안 되면 까닭을 돌려준다.</summary>
    public static string? Link()
    {
        var dirs = Folders();
        if (dirs.Count == 0) return "이 PC에서 Claude 앱을 찾지 못했습니다. 앱을 설치하고 한 번 로그인한 뒤 다시 눌러 주세요.";
        string exe;
        try { exe = Prepare(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"연결 프로그램을 준비하지 못했습니다. {ex.Message}"; }
        return Edit(dirs, o =>
        {
            if (o["mcpServers"] is not JsonObject s) o["mcpServers"] = s = [];
            s[Name] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray(ClaudeHost.Arg) };
        });
    }

    public static string? Unlink() => Edit(Folders(), o =>
    {
        if (o["mcpServers"] is not JsonObject s) return;
        s.Remove(Name);
        if (s.Count == 0) o.Remove("mcpServers");
    });

    private static string? Edit(List<string> dirs, Action<JsonObject> change)
    {
        foreach (var d in dirs)
        {
            string path = Path.Combine(d, File_), tmp = path + ".lapnote-tmp";
            try
            {
                var o = Read(path);
                string before = o.ToJsonString();
                change(o);
                if (o.ToJsonString() == before) continue;
                if (File.Exists(path)) File.Copy(path, path + ".lapnote-backup", true);
                File.WriteAllText(tmp, o.ToJsonString(Pretty));     // 쓰다 꺼져도 원래 파일이 남게, 다 쓴 다음 바꿔치기한다
                File.Move(tmp, path, true);
            }
            catch (JsonException) { return "Claude 앱의 설정 파일을 읽을 수 없어 그대로 두었습니다."; }       // 모르는 내용을 덮어쓰지 않는다
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"Claude 앱의 설정을 바꾸지 못했습니다. {ex.Message}"; }
        }
        return null;
    }

    /// <summary>실행 파일 하나로 된 설치본인지. 개발 중 실행은 dll이 따로 있어 복사해 쓸 수 없다.</summary>
#pragma warning disable IL3000
    private static bool SingleFile => typeof(ClaudeLink).Assembly.Location.Length == 0;
#pragma warning restore IL3000

    private static string Prepare()
    {
        string me = Environment.ProcessPath!;
        if (!SingleFile) return me;
        if (!Same(me)) try { Copy(me); } catch (IOException) when (File.Exists(CopyPath)) { }     // 쓰는 중이면 예전 것으로 잇고 Refresh가 바꾼다
        return CopyPath;
    }

    private static bool Same(string me) => File.Exists(CopyPath) && new FileInfo(CopyPath).Length == new FileInfo(me).Length
        && FileVersionInfo.GetVersionInfo(CopyPath).FileVersion == FileVersionInfo.GetVersionInfo(me).FileVersion;

    private static void Copy(string me)
    {
        Directory.CreateDirectory(CopyDir);
        string tmp = CopyPath + ".new";
        File.Copy(me, tmp, true);
        File.Move(tmp, CopyPath, true);
    }

    /// <summary>
    /// 랩노트가 켜질 때: 연결해 둔 복사본이 예전 버전이면 새 것으로 바꾼다.
    /// Claude 앱이 쓰는 중이면 그 프로그램이 끝나기를 기다린다. 그동안에는 예전 버전이 그대로 답한다.
    /// </summary>
    public static async Task Refresh()
    {
        try
        {
            if (!SingleFile || !File.Exists(CopyPath) || !Linked) return;
            string me = Environment.ProcessPath!;
            for (int i = 0; i < 2000 && !Same(me); i++)
            {
                try { Copy(me); return; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                await Task.WhenAll(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(CopyPath)).Select(async p =>
                { using (p) try { await p.WaitForExitAsync(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } }));
                await Task.Delay(i < 5 ? 200 : 30000);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
