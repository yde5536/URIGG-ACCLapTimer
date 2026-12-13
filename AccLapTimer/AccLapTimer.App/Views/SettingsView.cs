using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
            Option(_widget, "타이밍 위젯", "게임 위에 띄우는 중계 화면 스타일 타이밍: 순위·이름·타이어, 현재 랩 시간, 목표 기록(세션 최고), 섹터 색 보라(세션 최고)·초록(직전 랩보다 빠름)·노랑(느림). 게임은 창 모드(테두리 없음)여야 위에 보입니다."),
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

        Content = Stack(db, opts.With(M(0, 16, 0, 0)), update.With(M(0, 16, 0, 0)), info.With(M(0, 16, 0, 0)));
        MaxWidth = 820;
        HorizontalAlignment = HorizontalAlignment.Center;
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
