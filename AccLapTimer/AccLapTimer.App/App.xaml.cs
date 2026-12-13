using System.Windows;
using System.Windows.Threading;

namespace AccLapTimer.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 예상하지 못한 오류로 창이 그냥 사라지지 않도록, 내용을 보여 주고 계속 실행한다.
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        try
        {
            Services = new AppServices();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"기록 파일을 열 수 없습니다.\n{ex.Message}", "ACC 랩타임 기록기", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        base.OnExit(e);
    }
}
