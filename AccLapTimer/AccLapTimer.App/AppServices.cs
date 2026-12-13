using System.IO;
using System.Media;
using System.Text.Json;
using AccLapTimer.Core;
using Microsoft.Win32;

namespace AccLapTimer.App;

/// <summary>설정 (프로그램을 다시 켜도 유지되도록 %APPDATA%에 JSON으로 저장).</summary>
public sealed class AppSettings
{
    public string DbPath { get; set; } = DefaultDbPath;
    public bool SaveTraces { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public bool PbSound { get; set; } = true;
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    // 시험용: 이 환경 변수가 있으면 설정과 기록을 모두 그 폴더에 둔다 (실제 기록을 건드리지 않고 시험하려고).
    private static readonly string? TestDir = Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA");

    // 기본 DB 위치: 문서 폴더. 프로그램 폴더에 두면 업데이트나 이동 때 기록을 잃기 쉽다.
    public static string DefaultDbPath => TestDir != null ? Path.Combine(TestDir, "laps.db") : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ACC 랩타임 기록기", "laps.db");

    private static string FilePath => TestDir != null ? Path.Combine(TestDir, "settings.json") : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AccLapTimer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception) { /* 설정 파일이 깨졌으면 기본값으로 시작한다 */ }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>화면들이 함께 쓰는 것: 설정, 저장소, 기록기. DB 위치를 바꾸면 저장소와 기록기를 새로 만든다.</summary>
public sealed class AppServices : IDisposable
{
    public AppSettings Settings { get; } = AppSettings.Load();
    public LapStore Store { get; private set; } = null!;
    public Recorder Recorder { get; private set; } = null!;

    /// <summary>랩이 저장됐을 때 (화면 스레드에서 호출된다).</summary>
    public event Action<LapSaved>? LapSaved;

    /// <summary>DB가 바뀌었거나 세션이 지워졌을 때 화면들이 다시 읽도록.</summary>
    public event Action? DataChanged;

    private readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Application.Current.Dispatcher;

    public AppServices() => OpenStore(Settings.DbPath);

    private void OpenStore(string path)
    {
        Store = new LapStore(path);
        Recorder = new Recorder(Store) { SaveTraces = Settings.SaveTraces };
        Recorder.LapSaved += e => _ui.BeginInvoke(() =>
        {
            if (e.IsPersonalBest && Settings.PbSound) Sound.PlayChime();
            LapSaved?.Invoke(e);
        });
        Recorder.Error += ex => System.Diagnostics.Debug.WriteLine(ex);
        Recorder.Start();
    }

    /// <summary>DB 위치를 바꾼다. move가 true면 기존 파일을 새 위치로 옮긴다.</summary>
    public void ChangeDbPath(string newPath, bool move)
    {
        Recorder.Dispose();
        LapStore.ReleaseFiles();   // 열린 연결을 닫아야 파일을 옮길 수 있다
        if (move && File.Exists(Store.Path) && !File.Exists(newPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.Move(Store.Path, newPath);
        }
        Settings.DbPath = newPath;
        Settings.Save();
        OpenStore(newPath);
        DataChanged?.Invoke();
    }

    public void NotifyDataChanged() => DataChanged?.Invoke();

    public void Dispose() => Recorder.Dispose();
}

/// <summary>Windows 시작 시 자동 실행 (현재 사용자 Run 키, 관리자 권한 불필요).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "AccLapTimer";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, false);
    }
}

/// <summary>개인 최고 갱신 알림음. 소리 파일 없이 메모리에서 짧은 화음을 만들어 재생한다.</summary>
public static class Sound
{
    private static byte[]? _wav;

    public static void PlayChime()
    {
        _wav ??= MakeChime();
        try { new SoundPlayer(new MemoryStream(_wav)).Play(); }
        catch (Exception) { /* 소리 장치가 없으면 조용히 넘어간다 */ }
    }

    private static byte[] MakeChime()
    {
        const int rate = 44100;
        double[] notes = [880, 1318.5];            // A5 → E6, 두 음을 짧게
        int per = rate * 18 / 100, total = per * notes.Length + rate / 5;
        var samples = new short[total];
        for (int n = 0; n < notes.Length; n++)
            for (int i = 0; i < per + rate / 5 && n * per + i < total; i++)
            {
                double t = (double)i / rate, env = Math.Exp(-t * 7) * Math.Min(1, t * 200);
                samples[n * per + i] += (short)(Math.Sin(2 * Math.PI * notes[n] * t) * env * 9000);
            }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + total * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(total * 2);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
