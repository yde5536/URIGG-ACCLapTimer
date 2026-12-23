using System.Diagnostics;
using System.IO.Ports;
using AccLapTimer.Core;
using Microsoft.Win32;

namespace AccLapTimer.App;

/// <summary>
/// LED 패널: 그림을 1초에 30번 만들어 USB로 보낸다. 설정 화면의 미리보기도 같은 그림을 본다.
/// 설정이 꺼져 있고 미리보기도 닫혀 있으면 아무 일도 하지 않는다.
/// </summary>
public sealed class LedService : IDisposable
{
    private const int FrameMs = 33;
    private const double KeepAliveSec = 0.5;          // 그림이 그대로여도 이만큼마다 보낸다 (보드는 2초 동안 안 오면 끈다)
    private const double RetrySec = 3;

    private readonly AppSettings _set;
    private readonly Func<bool, LedInput> _input;
    private readonly Func<bool> _previewing;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly LedPanel _panel = new();
    private volatile LedImage _image = new();
    private volatile string _link = "";
    private volatile bool _linked;
    private volatile DemoRun? _demo;
    private volatile LedOptions _opt;
    private DemoRun? _idle;

    private sealed record DemoRun(string Name, double From, LedPanel Panel);

    /// <param name="input">지금 값 (인자 = 쉬는 동안 시계를 보일지)</param>
    /// <param name="previewing">설정 화면에서 미리보기를 보고 있는지</param>
    public LedService(AppSettings set, Func<bool, LedInput> input, Func<bool> previewing)
    {
        (_set, _input, _previewing) = (set, input, previewing);
        _opt = set.LedOptions();
        _thread = new Thread(Run) { IsBackground = true, Name = "LED 패널" };
        _thread.Start();
    }

    /// <summary>끈 알림이나 직접 그린 그림이 바뀌었을 때.</summary>
    public void Reload() => _opt = _set.LedOptions();

    /// <summary>미리보기를 몇 초 동안 보여 준다 (연결된 패널에도). "dir" = 방향 확인, 빈 글자 = 그만.</summary>
    public void Demo(string name) =>
        _demo = name == "dir" || LedDemo.Names.Contains(name) ? new DemoRun(name, _clock.Elapsed.TotalSeconds, new LedPanel()) : null;

    public string PreviewJson()
    {
        var img = _image;
        return DashJson.S(new { rgb = Convert.ToHexString(img.Rgb), label = img.Label, demo = _demo?.Name ?? "", link = _set.LedEnabled ? _link : "", linked = _linked });
    }

    private void Run()
    {
        SerialPort? port = null;
        byte[]? sent = null;
        double sentAt = 0, tryAt = 0;
        while (!_cts.IsCancellationRequested)
        {
            double now = _clock.Elapsed.TotalSeconds;
            try
            {
                bool on = _set.LedEnabled;
                if (on || _previewing()) _image = Draw(now);

                if (!on && port != null) { Close(ref port, dark: true); _link = ""; }
                if (on && port == null && now >= tryAt)
                {
                    port = Find();
                    sent = null;
                    tryAt = _clock.Elapsed.TotalSeconds + RetrySec;
                }
                if (port != null)
                {
                    var rgb = LedWire.Map(_image, _set.LedRotate, _set.LedZigzag, _set.LedBrightness);
                    if (sent == null || now - sentAt > KeepAliveSec || !rgb.AsSpan().SequenceEqual(sent))
                    {
                        var p = LedWire.Packet(rgb);
                        port.Write(p, 0, p.Length);
                        (sent, sentAt) = (rgb, now);
                    }
                }
            }
            catch (Exception ex)
            {
                // USB를 뽑으면 여기로 온다: 닫고 다시 찾는다
                Debug.WriteLine(ex);
                Close(ref port, dark: false);
                _link = "연결이 끊겼습니다. 다시 찾는 중";
                tryAt = now + RetrySec;
            }
            _cts.Token.WaitHandle.WaitOne(FrameMs);
        }
        Close(ref port, dark: true);
    }

    private LedImage Draw(double now)
    {
        if (_demo is { } d)
        {
            double t = now - d.From;
            if (d.Name == "dir") { if (t < 30) return LedPanel.Orientation(); }
            else if (t < LedDemo.Seconds) return d.Panel.Next(DemoInput(d.Name, t), t);
            _demo = null;
        }
        var i = _input(_set.LedClock) with { Opt = _opt };
        var img = _panel.Next(i, now);
        if (!_set.LedIdleDemo || i.State.State is GameState.Live or GameState.Pause) { _idle = null; return img; }
        // 쉬는 동안 시연을 차례로 되풀이
        if (_idle == null || now - _idle.From >= LedDemo.Seconds)
            _idle = new DemoRun(LedDemo.Names[_idle == null ? 0 : (Array.IndexOf(LedDemo.Names, _idle.Name) + 1) % LedDemo.Names.Length], now, new LedPanel());
        return _idle.Panel.Next(DemoInput(_idle.Name, now - _idle.From), now - _idle.From);
    }

    // 버튼을 눌러 볼 때는 꺼 둔 알림도 보여 준다
    private LedInput DemoInput(string name, double t) =>
        LedDemo.Input(name, t, DateTime.Now) with { Opt = _opt with { Off = LedOptions.Default.Off } };

    /// <summary>
    /// 보드 찾기: ESP32-C3의 USB(제조사 번호 303A) 포트만 열어 보고, 물었을 때 이름을 대는 것을 쓴다.
    /// 다른 시리얼 기기(3D 프린터 등)는 열기만 해도 재시작될 수 있어 건드리지 않는다.
    /// </summary>
    private SerialPort? Find()
    {
        var names = EspPorts();
        if (names.Count == 0) { _link = "LED 보드를 찾지 못했습니다. USB를 꽂아 주세요."; return null; }
        string problem = "보드는 찾았지만 LED 프로그램이 들어 있지 않습니다.";
        foreach (var name in names)
        {
            SerialPort? p = null;
            try
            {
                // DTR·RTS를 켜면 보드가 재시작하거나 프로그램 넣기 상태로 들어갈 수 있어 끈 채로 연다
                p = new SerialPort(name, 115200) { DtrEnable = false, RtsEnable = false, ReadTimeout = 300, WriteTimeout = 500 };
                p.Open();
                for (int i = 0; i < 6 && !_cts.IsCancellationRequested; i++)
                {
                    p.Write("?");
                    Thread.Sleep(150);
                    if (!p.ReadExisting().Contains("URIGG-LED")) continue;
                    _link = $"연결됨 ({name})";
                    _linked = true;
                    return p;
                }
            }
            catch (UnauthorizedAccessException) { problem = $"{name}을(를) 다른 프로그램이 쓰고 있습니다. Arduino IDE의 시리얼 모니터를 닫아 주세요."; }
            catch (Exception ex) { Debug.WriteLine(ex); }
            try { p?.Dispose(); } catch (Exception) { }
        }
        _link = problem;
        return null;
    }

    private static List<string> EspPorts()
    {
        var have = SerialPort.GetPortNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
        foreach (var id in usb?.GetSubKeyNames() ?? [])
        {
            if (!id.StartsWith("VID_303A", StringComparison.OrdinalIgnoreCase)) continue;
            using var dev = usb!.OpenSubKey(id);
            foreach (var inst in dev?.GetSubKeyNames() ?? [])
            {
                using var par = dev!.OpenSubKey(inst + @"\Device Parameters");
                if (par?.GetValue("PortName") is string n && have.Contains(n) && !found.Contains(n)) found.Add(n);
            }
        }
        return found;
    }

    private void Close(ref SerialPort? port, bool dark)
    {
        _linked = false;
        if (port == null) return;
        try
        {
            if (dark) { var p = LedWire.Packet(new byte[192]); port.Write(p, 0, p.Length); Thread.Sleep(30); }
        }
        catch (Exception) { }
        try { port.Dispose(); } catch (Exception) { }
        port = null;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _thread.Join(1500);
    }
}
