using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AccLapTimer.Core;
using Microsoft.Win32;
using static AccLapTimer.App.Ui;

namespace AccLapTimer.App.Views;

/// <summary>설정: 기록 파일 위치, 주행 기록 저장, 창·시작·알림 옵션, 연결 상태.</summary>
public sealed class SettingsView : UserControl, IView
{
    private readonly AppServices _svc;
    private readonly TextBlock _dbPath = T("", 13, mono: true);
    private readonly TextBlock _conn = T("", 13);
    private readonly CheckBox _traces = Switch(), _top = Switch(), _auto = Switch(), _sound = Switch(), _purple = Switch(), _autoUpdate = Switch();
    private readonly TextBlock _updateStatus = T("", 13, "Muted");
    private readonly Button _updateButton;
    private bool _loading;

    public static string Version => Updater.Current.ToString();

    private readonly Action<bool> _setWidget;
    private readonly CheckBox _widget = Switch();

    public SettingsView(AppServices svc, Action<bool> setWidget)
    {
        _svc = svc;
        _setWidget = setWidget;
        _dbPath.TextWrapping = TextWrapping.Wrap;
        _dbPath.TextTrimming = TextTrimming.None;

        var db = Panel(Stack(
            H2("기록 파일"),
            T("랩 기록이 저장되는 SQLite 파일입니다. 클라우드 폴더로 옮기면 여러 PC에서 이어 쓸 수 있습니다.", 12, "Dim").With(M(0, 4, 0, 12)),
            Inner(_dbPath),
            Stack(Orientation.Horizontal,
                Button("변경…", "Btn", (_, _) => ChangeDb()),
                Button("폴더 열기", "Btn", (_, _) => OpenFolder()).With(M(8, 0, 0, 0))).With(M(0, 12, 0, 0))));

        var opts = Panel(Stack(
            H2("기록과 화면"),
            Option(_traces, "주행 기록 저장", "랩마다 위치별 시간·속도를 함께 저장합니다 (랩당 약 24KB). 비교 탭의 트랙 도미넌스에 필요합니다."),
            Option(_top, "항상 위에 표시", "게임을 창 모드로 띄워 두고 옆에 이 창을 둘 때 편합니다."),
            Option(_widget, "타이밍 위젯", "게임 위에 띄우는 중계 화면 스타일 타이밍: 순위·이름·타이어, 현재 랩 시간, 목표 기록(세션 최고), 섹터 색 보라(세션 최고)·초록(직전 랩보다 빠름)·노랑(느림). 게임이 전체 화면이어도 위에 뜹니다 (안 보이면 게임을 창 모드(테두리 없음)로 바꿔 주세요)."),
            Option(_auto, "Windows 시작 시 자동 실행", "켜 두면 게임을 시작할 때 따로 실행하지 않아도 기록됩니다."),
            Option(_sound, "개인 최고 갱신 시 알림음", "", Button("미리 듣기", "Btn", (_, _) => Sound.PlayChime())),
            Option(_purple, "퍼플 섹터 알림음", "이번 세션에서 가장 빠른 섹터를 달리면 짧게 울립니다.", Button("미리 듣기", "Btn", (_, _) => Sound.PlayPurple()))));

        // 업데이트
        _updateButton = Button("업데이트 확인", "Btn", async (_, _) => await UpdateClicked());
        _updateStatus.TextWrapping = TextWrapping.Wrap;
        var updRow = new DockPanel { Margin = M(0, 14, 0, 0) };
        DockPanel.SetDock(_updateButton, Dock.Right);
        _updateButton.VerticalAlignment = VerticalAlignment.Center;
        updRow.Children.Add(_updateButton);
        updRow.Children.Add(Stack(T($"현재 버전 {Version}", 14), _updateStatus.With(M(0, 3, 0, 0))).With(M(0, 0, 16, 0)));
        var update = Panel(Stack(
            H2("업데이트"),
            updRow,
            Option(_autoUpdate, "자동 업데이트", "켜 두면 새 버전을 알아서 받아 설치합니다. 주행 중에는 설치하지 않고, 설치가 끝나면 프로그램이 다시 켜집니다.")));
        _svc.Updater.Changed += () => Dispatcher.BeginInvoke(ShowUpdate);
        _autoUpdate.Checked += (_, _) => Apply(); _autoUpdate.Unchecked += (_, _) => Apply();

        var info = Panel(Stack(
            H2("정보"),
            InfoRow("ACC 공유 메모리", _conn)));

        _traces.Checked += (_, _) => Apply(); _traces.Unchecked += (_, _) => Apply();
        _top.Checked += (_, _) => Apply(); _top.Unchecked += (_, _) => Apply();
        _sound.Checked += (_, _) => Apply(); _sound.Unchecked += (_, _) => Apply();
        _purple.Checked += (_, _) => Apply(); _purple.Unchecked += (_, _) => Apply();
        _widget.Checked += (_, _) => { if (!_loading) _setWidget(true); };
        _widget.Unchecked += (_, _) => { if (!_loading) _setWidget(false); };
        _auto.Checked += (_, _) => SetAuto(true); _auto.Unchecked += (_, _) => SetAuto(false);

        Content = Stack(db, opts.With(M(0, 16, 0, 0)), BuildDash().With(M(0, 16, 0, 0)), update.With(M(0, 16, 0, 0)), info.With(M(0, 16, 0, 0)));
        MaxWidth = 820;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    // ---- 휴대폰 대시보드 ----
    private readonly CheckBox _dash = Switch();
    private readonly TextBox _port = new()
    {
        Width = 80, Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = M(8, 0, 8, 0),
        FontSize = 14, MaxLength = 5,
    };
    private readonly TextBlock _dashUrl = T("", 22, mono: true, bold: true);
    private readonly TextBlock _dashMore = T("", 12, "Dim");
    private readonly TextBlock _dashClients = T("", 13, "Muted");
    private readonly TextBlock _dashError = T("", 13, "Orange");
    private readonly System.Windows.Controls.Image _qr = new() { Width = 132, Height = 132 };
    private FrameworkElement _dashBody = null!;

    private FrameworkElement BuildDash()
    {
        _port.Background = Br("InnerBg"); _port.Foreground = Br("Ink"); _port.BorderBrush = Br("InputLine"); _port.CaretBrush = Br("Ink");
        _port.FontFamily = Mono;
        _dashMore.TextWrapping = TextWrapping.Wrap;
        _dashError.TextWrapping = TextWrapping.Wrap;
        RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);

        var addr = new DockPanel();
        var qrBox = new Border { Background = Brushes.White, Padding = M(6, 6, 6, 6), CornerRadius = new CornerRadius(6), Child = _qr };
        DockPanel.SetDock(qrBox, Dock.Right);
        addr.Children.Add(qrBox);
        addr.Children.Add(Stack(
            T("휴대폰 브라우저에서 이 주소로 접속하거나 QR 코드를 찍으세요", 12, "Dim"),
            _dashUrl.With(M(0, 6, 0, 0)),
            _dashMore.With(M(0, 4, 0, 0)),
            Stack(Orientation.Horizontal,
                Button("주소 복사", "Btn", (_, _) => { try { Clipboard.SetText(_dashUrl.Text); } catch (Exception) { } }),
                Button("이 PC에서 열어 보기", "Btn", (_, _) => OpenDashHere()).With(M(8, 0, 0, 0)),
                Button("접속 키 새로 만들기", "Btn", (_, _) => NewKey()).With(M(8, 0, 0, 0))).With(M(0, 12, 0, 0)),
            _dashClients.With(M(0, 10, 0, 0))).With(M(0, 0, 16, 0)));

        var portRow = Stack(Orientation.Horizontal,
            T("포트", 14, "Muted").With(M(0, 0, 10, 0)), _port,
            Button("적용", "Btn", (_, _) => ApplyPort()).With(M(8, 0, 0, 0)));
        foreach (var c in portRow.Children.OfType<FrameworkElement>()) c.VerticalAlignment = VerticalAlignment.Center;

        var tips = T("· 휴대폰과 이 PC가 같은 와이파이(공유기)에 있어야 합니다.\n" +
                     "· 처음 켤 때 Windows 방화벽 창이 뜨면 \"개인 네트워크\"에 체크하고 \"액세스 허용\"을 누르세요. (집 와이파이가 공용 네트워크로 잡혀 있으면 공용도 체크)\n" +
                     "· 가로로 눕혀 쓰고, 좌우로 밀면 주행 화면 ↔ 트랙 화면이 바뀝니다. 화면을 한 번 누르면 꺼지지 않게 유지합니다.\n" +
                     "· 아이폰은 Safari 공유 → \"홈 화면에 추가\"로 열면 주소창 없이 전체 화면으로 볼 수 있습니다.", 12, "Dim");
        tips.TextWrapping = TextWrapping.Wrap;
        tips.LineHeight = 20;

        _dashBody = Stack(Inner(addr).With(M(0, 14, 0, 0)), portRow.With(M(0, 14, 0, 0)), tips.With(M(0, 14, 0, 0)));
        _dash.Checked += (_, _) => SetDash(true);
        _dash.Unchecked += (_, _) => SetDash(false);
        return Panel(Stack(
            H2("휴대폰 대시보드"),
            Option(_dash, "대시보드 켜기", "휴대폰·아이패드를 SimHub처럼 레이싱 대시보드로 씁니다: 변속 표시등, 기어·속도, 타이어 온도·공기압, 델타, 섹터, TC·ABS·BB, 연료, 트랙 지도."),
            _dashError.With(M(0, 8, 0, 0)),
            _dashBody));
    }

    private void SetDash(bool on)
    {
        if (_loading) return;
        _svc.Settings.DashEnabled = on;
        _svc.Settings.Save();
        _dashError.Text = _svc.SetDash(on) ?? "";
        ShowDash();
    }

    private void ApplyPort()
    {
        if (!int.TryParse(_port.Text.Trim(), out int p) || p is < 1024 or > 65535)
        {
            _dashError.Text = "포트는 1024~65535 사이 숫자로 적어 주세요.";
            return;
        }
        _svc.Settings.DashPort = p;
        _svc.Settings.Save();
        _dashError.Text = _svc.Dash.Running || _svc.Settings.DashEnabled ? _svc.SetDash(true) ?? "" : "";
        ShowDash();
    }

    private void ShowDash()
    {
        bool on = _svc.Dash.Running;
        _dashBody.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        var ips = DashServer.LanAddresses();
        string Url(string host) => $"http://{host}:{_svc.Dash.Port}/?k={_svc.Dash.Key}";
        string url = Url(ips.Count > 0 ? ips[0] : "localhost");
        _dashUrl.Text = url;
        var more = new List<string>();
        if (ips.Count == 0) more.Add("네트워크 연결을 찾지 못했습니다. 와이파이나 유선 연결을 확인하세요.");
        else if (!DashServer.IsPrivate(System.Net.IPAddress.Parse(ips[0])))
            more.Add("이 PC는 공유기 없이 인터넷에 바로 연결되어 있습니다. 휴대폰이 이 주소로 들어오려면 방화벽에서 \"공용 네트워크\"를 허용해야 하고, " +
                     "그러면 주소와 접속 키를 아는 사람은 인터넷 어디서든 볼 수 있습니다 (보기만 가능). " +
                     "더 안전한 방법: Windows 설정 → 네트워크 및 인터넷 → 모바일 핫스팟을 켜고 휴대폰을 그 와이파이에 연결한 뒤 이 화면을 다시 여세요 (주소가 192.168.137.1로 바뀝니다).");
        if (ips.Count > 1) more.Add("접속이 안 되면 다른 주소: " + string.Join(", ", ips.Skip(1).Select(Url)));
        _dashMore.Text = string.Join("\n", more);
        _dashMore.Visibility = _dashMore.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        _dashClients.Text = _svc.Dash.Clients > 0 ? $"접속한 기기 {_svc.Dash.Clients}대" : "접속한 기기 없음";
        _qr.Source = Qr(url);
    }

    private static System.Windows.Media.Imaging.BitmapImage Qr(string text)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
        var img = new System.Windows.Media.Imaging.BitmapImage();
        img.BeginInit();
        img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        img.StreamSource = new MemoryStream(png);
        img.EndInit();
        img.Freeze();
        return img;
    }

    private void NewKey()
    {
        _svc.Settings.DashKey = DashServer.NewKey();
        _svc.Settings.Save();
        _svc.Dash.Key = _svc.Settings.DashKey;   // 이미 열린 화면은 다음 재접속 때 막힌다
        ShowDash();
    }

    private void OpenDashHere()
    {
        try { Process.Start(new ProcessStartInfo($"http://localhost:{_svc.Dash.Port}/?k={_svc.Dash.Key}") { UseShellExecute = true }); }
        catch (Exception) { }
    }

    private static CheckBox Switch() => new() { Style = St("Switch"), VerticalAlignment = VerticalAlignment.Center };

    private static FrameworkElement Option(CheckBox box, string title, string desc, FrameworkElement? extra = null)
    {
        var d = new DockPanel { Margin = M(0, 16, 0, 0) };
        DockPanel.SetDock(box, Dock.Right);
        d.Children.Add(box);
        if (extra != null) { DockPanel.SetDock(extra, Dock.Right); extra.Margin = M(0, 0, 16, 0); extra.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(extra); }
        var text = Stack(T(title, 14));
        if (desc != "") { var t = T(desc, 12, "Dim").With(M(0, 3, 0, 0)); t.TextWrapping = TextWrapping.Wrap; text.Children.Add(t); }
        d.Children.Add(text.With(M(0, 0, 16, 0)));
        return d;
    }

    private static FrameworkElement InfoRow(string label, TextBlock value)
    {
        var d = new DockPanel { Margin = M(0, 14, 0, 0) };
        DockPanel.SetDock(value, Dock.Right);
        d.Children.Add(value);
        d.Children.Add(T(label, 14, "Muted"));
        return d;
    }

    public void Refresh()
    {
        _loading = true;
        _dbPath.Text = _svc.Settings.DbPath;
        _traces.IsChecked = _svc.Settings.SaveTraces;
        _top.IsChecked = _svc.Settings.AlwaysOnTop;
        _sound.IsChecked = _svc.Settings.PbSound;
        _autoUpdate.IsChecked = _svc.Settings.AutoUpdate;
        _purple.IsChecked = _svc.Settings.PurpleSound;
        _widget.IsChecked = _svc.Settings.ShowWidget;
        _dash.IsChecked = _svc.Settings.DashEnabled;
        _port.Text = _svc.Settings.DashPort.ToString();
        ShowDash();
        ShowUpdate();
        try { _auto.IsChecked = AutoStart.IsEnabled; } catch (Exception) { _auto.IsEnabled = false; }
        _loading = false;
    }

    /// <summary>연결 상태 글자 (메인 창의 타이머가 부른다).</summary>
    public void Tick(LiveState s)
    {
        _conn.Text = s.State switch
        {
            GameState.Waiting => "연결 안 됨 (ACC 대기 중)",
            GameState.Menu => "연결됨 · 메뉴",
            GameState.Replay => "연결됨 · 리플레이",
            GameState.Pause => "연결됨 · 일시정지",
            _ => "연결됨 · 주행 중",
        };
        _conn.Foreground = Br(s.State == GameState.Waiting ? "Muted" : "Green");
        if (_svc.Dash.Running) _dashClients.Text = _svc.Dash.Clients > 0 ? $"접속한 기기 {_svc.Dash.Clients}대" : "접속한 기기 없음";
    }

    private void Apply()
    {
        if (_loading) return;
        var st = _svc.Settings;
        st.SaveTraces = _traces.IsChecked == true;
        st.AlwaysOnTop = _top.IsChecked == true;
        st.PbSound = _sound.IsChecked == true;
        st.AutoUpdate = _autoUpdate.IsChecked == true;
        st.PurpleSound = _purple.IsChecked == true;
        st.Save();
        _svc.Recorder.SaveTraces = st.SaveTraces;
        if (Window.GetWindow(this) is Window w) w.Topmost = st.AlwaysOnTop;
    }

    private void ShowUpdate()
    {
        var u = _svc.Updater;
        _updateStatus.Text = u.Status != "" ? u.Status : "아직 확인하지 않았습니다.";
        _updateStatus.Foreground = Br(u.Available != null ? "Green" : "Muted");
        _updateButton.Content = u.Available != null ? $"{u.Available.Version}으로 업데이트" : "업데이트 확인";
        _updateButton.Style = St(u.Available != null ? "BtnPrimary" : "Btn");
        _updateButton.IsEnabled = !u.Busy;
    }

    private async Task UpdateClicked()
    {
        var u = _svc.Updater;
        if (u.Available == null) { await u.CheckAsync(); return; }
        if (_svc.Recorder.State.State is GameState.Live or GameState.Pause &&
            MessageBox.Show(Window.GetWindow(this)!, "지금 주행 중입니다. 업데이트하면 프로그램이 잠깐 닫혀 이번 랩 기록이 끊길 수 있습니다.\n계속할까요?",
                "업데이트", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        if (await u.DownloadAsync() is string path) Updater.InstallAndExit(path);
    }

    private void SetAuto(bool on)
    {
        if (_loading) return;
        try { AutoStart.Set(on); }
        catch (Exception ex) { MessageBox.Show($"자동 실행을 바꾸지 못했습니다.\n{ex.Message}", "설정", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void ChangeDb()
    {
        var cur = _svc.Settings.DbPath;
        var dlg = new SaveFileDialog
        {
            Title = "기록 파일 위치", Filter = "SQLite 기록 파일 (*.db)|*.db|모든 파일|*.*",
            InitialDirectory = Path.GetDirectoryName(cur), FileName = Path.GetFileName(cur), OverwritePrompt = false,
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var path = dlg.FileName;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(cur), StringComparison.OrdinalIgnoreCase)) return;

        bool move = false;
        if (File.Exists(path))
        {
            // 이미 있는 파일을 고르면 그 기록을 그대로 쓴다 (다른 PC에서 쓰던 파일 등)
            if (MessageBox.Show(Window.GetWindow(this)!, "선택한 파일의 기록을 사용합니다. 지금 파일은 그대로 남습니다.", "기록 파일 변경",
                    MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        }
        else if (File.Exists(cur))
        {
            var r = MessageBox.Show(Window.GetWindow(this)!, "지금까지의 기록을 새 위치로 옮길까요?\n\n예: 옮겨서 이어 쓰기\n아니요: 새 위치에서 빈 기록으로 시작 (지금 파일은 그대로 남음)",
                "기록 파일 변경", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return;
            move = r == MessageBoxResult.Yes;
        }
        try { _svc.ChangeDbPath(path, move); }
        catch (Exception ex) { MessageBox.Show($"기록 파일을 바꾸지 못했습니다.\n{ex.Message}", "기록 파일 변경", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Refresh();
    }

    private void OpenFolder()
    {
        var p = _svc.Settings.DbPath;
        if (File.Exists(p)) Process.Start("explorer.exe", $"/select,\"{p}\"");
        else if (Path.GetDirectoryName(p) is { } d && Directory.Exists(d)) Process.Start("explorer.exe", $"\"{d}\"");
    }
}
