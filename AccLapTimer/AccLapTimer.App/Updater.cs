using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using AccLapTimer.Core;

namespace AccLapTimer.App;

/// <summary>GitHub 릴리스에 올라온 새 버전.</summary>
public sealed record UpdateInfo(Version Version, string AssetName, string AssetUrl, string? Sha256, long Size);

/// <summary>
/// 업데이트: GitHub Releases의 최신 버전을 확인하고, 설치 파일을 받아 조용히 설치한다.
/// 설치 파일은 GitHub가 알려 주는 SHA-256과 맞는지 확인한 뒤에만 실행한다 (받는 도중 깨지거나 바뀐 파일을 막으려고).
/// 주행 중에는 설치하지 않는다: 설치하면 프로그램이 닫혀 기록이 끊기기 때문.
/// </summary>
public sealed class Updater
{
    private const string LatestApi = "https://api.github.com/repos/yde5536/URIGG-ACCLapTimer/releases/latest";
    // 순서 주의: 정적 필드는 위에서부터 초기화된다. Http가 Current를 쓰므로 Current가 먼저 와야 한다.
    public static Version Current { get; } = Normalize(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));
    private static readonly HttpClient Http = CreateClient();

    public UpdateInfo? Available { get; private set; }
    public string Status { get; private set; } = "";
    public bool Busy { get; private set; }

    /// <summary>상태가 바뀌었을 때 (화면 스레드에서 호출하려면 받는 쪽에서 Dispatcher 사용).</summary>
    public event Action? Changed;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        // GitHub API는 User-Agent가 없으면 거절한다. 개인 정보 없이 프로그램 이름만 보낸다.
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"AccLapTimer/{Current}");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private void Set(string status, bool? busy = null)
    {
        Status = status;
        if (busy != null) Busy = busy.Value;
        Changed?.Invoke();
    }

    /// <summary>최신 버전을 확인한다. 새 버전이 있으면 Available에 담는다.</summary>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        if (Busy) return Available;
        Set("업데이트 확인 중…", true);
        try
        {
            using var res = await Http.GetAsync(LatestApi, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) { Set("올라온 버전이 없습니다.", false); return null; }
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) throw new InvalidDataException($"버전 형식을 알 수 없습니다: {tag}");
            latest = Normalize(latest);

            if (latest <= Current)
            {
                Available = null;
                Set($"최신 버전입니다 ({DateTime.Now:HH:mm} 확인)", false);
                return null;
            }
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (UpdateFiles.VersionOf(name) == null) continue;
                string? sha = a.TryGetProperty("digest", out var d) && d.GetString() is string ds && ds.StartsWith("sha256:")
                    ? ds["sha256:".Length..] : null;
                Available = new UpdateInfo(latest, name, a.GetProperty("browser_download_url").GetString()!, sha, a.GetProperty("size").GetInt64());
                Set($"새 버전 {latest}이 있습니다.", false);
                return Available;
            }
            Set($"새 버전 {latest}에 설치 파일이 없습니다.", false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Set($"확인하지 못했습니다: {Short(ex)}", false);
            return null;
        }
    }

    private static string DownloadDir => Path.Combine(Path.GetTempPath(), "AccLapTimer-update");

    /// <summary>이미 설치한 버전의 설치 파일을 지운다 (하나에 60MB가 넘어 쌓이면 몇 GB가 된다). 못 지운 것은 다음에 켤 때 다시 한다.</summary>
    public static void DeleteOldInstallers()
    {
        try
        {
            if (!Directory.Exists(DownloadDir)) return;
            foreach (var path in UpdateFiles.Old(Directory.GetFiles(DownloadDir), Current))
                try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>설치 파일을 받아 검증한 뒤 경로를 돌려준다.</summary>
    public async Task<string?> DownloadAsync(CancellationToken ct = default)
    {
        if (Available is not UpdateInfo u || Busy) return null;
        Set("새 버전 받는 중… 0%", true);
        try
        {
            var dir = DownloadDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, u.AssetName);
            using (var res = await Http.GetAsync(u.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? u.Size;
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(path);
                var buf = new byte[81920];
                long done = 0; int lastPct = -1, n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    if (pct != lastPct) { lastPct = pct; Set($"새 버전 받는 중… {pct}%"); }
                }
            }
            if (u.Sha256 != null)
            {
                await using var f = File.OpenRead(path);
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
                if (!string.Equals(hash, u.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(path);
                    throw new InvalidDataException("받은 파일이 올라온 파일과 다릅니다 (SHA-256 불일치).");
                }
            }
            Set("설치 준비 완료", false);
            return path;
        }
        catch (Exception ex)
        {
            Set($"받지 못했습니다: {Short(ex)}", false);
            return null;
        }
    }

    /// <summary>
    /// 받은 설치 파일을 조용히 실행하고 프로그램을 닫는다.
    /// 설치 프로그램이 끝나면 새 버전을 다시 띄운다 (installer\AccLapTimer.iss의 [Run] 참고).
    /// </summary>
    public static void InstallAndExit(string installerPath)
    {
        // 시험 모드(ACC_LAPTIMER_DATA)에서는 실제 설치본을 덮어쓰지 않도록 받기·검증까지만 한다
        if (Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA") != null)
        {
            System.Windows.MessageBox.Show($"시험 모드: 설치 파일을 받아 검증했습니다.\n{installerPath}", "업데이트");
            return;
        }
        Process.Start(new ProcessStartInfo(installerPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();
    }

    private static string Short(Exception ex) => ex is TaskCanceledException ? "시간 초과" : ex.Message;
}
