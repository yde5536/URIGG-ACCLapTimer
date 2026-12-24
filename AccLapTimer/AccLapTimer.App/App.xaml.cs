using System.Windows;
using System.Windows.Threading;

namespace AccLapTimer.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    private bool _showingError;
    private string _lastError = "";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 예상하지 못한 오류로 창이 그냥 사라지지 않도록, 내용을 보여 주고 계속 실행한다.
        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true;
            // 0.1초마다 도는 화면 타이머에서 난 오류가 게임 위에 창을 끝없이 쌓지 않도록: 한 번에 하나, 같은 내용은 한 번만
            if (_showingError || ex.Exception.Message == _lastError) return;
            _showingError = true;
            _lastError = ex.Exception.Message;
            try { MessageBox.Show(ex.Exception.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { _showingError = false; }
        };
        if (!SingleInstance.Claim(() => Dispatcher.BeginInvoke(ShowMain))) { Shutdown(); return; }
        try
        {
            Services = new AppServices();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"기록 파일을 열 수 없습니다.\n{AppSettings.Load().DbPath}\n\n{ex.Message}", "URIGG 랩노트", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    /// <summary>이미 켜져 있는데 또 실행했을 때: 켜져 있던 창을 앞으로.</summary>
    private void ShowMain()
    {
        if (MainWindow is not { IsLoaded: true } w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        base.OnExit(e);
    }
}
