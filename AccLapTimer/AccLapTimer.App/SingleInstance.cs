using System.Runtime.InteropServices;

namespace AccLapTimer.App;

/// <summary>
/// 프로그램을 하나만 켠다. 둘이 켜져 있으면 같은 랩이 두 번 기록되고 알림음도 두 번 난다 (자동 실행된 줄 모르고 또 켰을 때).
/// 두 번째로 켠 쪽은 먼저 켜진 창을 앞으로 부르고 끝난다.
/// </summary>
internal static class SingleInstance
{
    [DllImport("user32")] private static extern bool AllowSetForegroundWindow(int pid);

    private static Mutex? _mutex;              // 프로그램이 끝날 때까지 쥐고 있어야 하므로 변수로 둔다
    private static EventWaitHandle? _show;

    /// <param name="show">다른 쪽이 창을 불렀을 때 할 일 (다른 스레드에서 호출된다)</param>
    /// <returns>계속 켜도 되는지</returns>
    public static bool Claim(Action show)
    {
        // 시험용 실행(ACC_LAPTIMER_DATA)은 시험 폴더마다 따로 센다: 실제로 쓰는 프로그램과 부딪치지 않게
        string name = @"Local\URIGG-LapNote" + (Environment.GetEnvironmentVariable("ACC_LAPTIMER_DATA") is { } dir
            ? "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dir)))[..16] : "");
        _mutex = new Mutex(false, name);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show");
        if (!Take(0))
        {
            AllowSetForegroundWindow(-1);      // 지금 앞에 있는 이쪽이 허락해야 다른 프로그램이 창을 앞으로 가져올 수 있다
            _show.Set();
            // 먼저 켜진 쪽이 막 끝나는 중(업데이트 뒤 다시 켜기 등)일 수 있으니 잠깐 기다려 본다
            if (!Take(3000)) return false;
            _show.Reset();
        }
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private static bool Take(int ms)
    {
        try { return _mutex!.WaitOne(ms); }
        catch (AbandonedMutexException) { return true; }     // 먼저 켜진 쪽이 강제로 꺼졌다: 이제 이쪽 것
    }
}
