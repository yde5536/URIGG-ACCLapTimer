using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace AccLapTimer.App;

/// <summary>
/// 화면·장치 창: 게임 위에 띄우는 것(위젯·간격표·순위표), LED 패널, 휴대폰·태블릿 연결을 다룬다.
/// 내용은 앱 화면(웹)의 화면·장치 탭이고, 다른 기기에서는 그 탭이 앱 화면 안에 열린다.
/// </summary>
public partial class DevicesWindow : Window
{
    public DevicesWindow(AppSettings set, CoreWebView2Environment env, string origin, string url)
    {
        InitializeComponent();
        if (set.DevicesWindow is { Length: 4 } r)
        {
            Width = Math.Max(MinWidth, Math.Min(r[2], SystemParameters.VirtualScreenWidth));
            Height = Math.Max(MinHeight, Math.Min(r[3], SystemParameters.VirtualScreenHeight));
            // 떼어 낸 모니터에 있던 자리면 가운데에 연다
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (screen.Contains(new Point(r[0] + 100, r[1] + 20)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                (Left, Top) = (r[0], r[1]);
            }
        }
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            Root.Margin = max ? new Thickness(7) : new Thickness(0);      // 메인 창과 같은 까닭
            MaxIcon.Text = max ? "\uE923" : "\uE922";
        };
        Closing += (_, _) =>
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            set.DevicesWindow = [b.Left, b.Top, b.Width, b.Height];
            View.Dispose();                                               // 화면이 바로 끊겨 LED 미리보기 계산도 멈춘다
        };
        Loaded += async (_, _) =>
        {
            try { await MainWindow.SetupView(View, env, origin); View.Source = new Uri(url); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException) { }   // 뜨기 전에 닫았을 때
        };
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
