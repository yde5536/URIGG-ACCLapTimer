// 아세토코르사 랠리 측정 프로그램
// 게임이 내보내는 공유 메모리(Local\acpmf_physics / graphics / static)를 읽기만 해서 파일로 남긴다.
// 게임 메모리에 쓰지 않고, 매핑이 없으면 새로 만들지도 않는다 (OpenFileMappingW는 이미 있을 때만 연다).
//
// 남기는 것 (문서\랠리 측정\날짜-시각\):
//   log.txt      — 열린 때, 페이지 크기, 실행 중인 게임 프로세스, 상태·랩 수·직전 기록이 바뀐 때, 정적 페이지 문자열
//   timeline.csv — 0.1초마다 ACC·AC1 위치로 읽은 주요 값 (사람이 보는 용)
//   raw.bin      — 0.05초마다 physics·graphics 페이지 전체 (나중에 어느 위치에 무슨 값이 있는지 찾는 용)
//   static-N.bin — static 페이지가 바뀔 때마다 전체
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace RallyProbe;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string suffix = Arg(args, "--suffix") ?? "";   // 테스트용 (가짜 ACC와 이름을 맞출 때). 실제 측정에는 쓰지 않는다.
        string root = Arg(args, "--out") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "랠리 측정");
        int maxMinutes = int.TryParse(Arg(args, "--minutes"), out var mm) ? mm : 60;
        string dir = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);

        Console.WriteLine("아세토코르사 랠리 측정 프로그램");
        Console.WriteLine("게임 메모리를 읽기만 합니다. 게임을 켜고 스테이지를 한두 번 끝까지 달려 주세요.");
        Console.WriteLine("다 됐으면 이 창에서 Enter를 누르면 저장하고 끝납니다.");
        Console.WriteLine($"저장 위치: {dir}");
        Console.WriteLine();

        using var probe = new Probe(dir, suffix);
        var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
        new Thread(() => { try { Console.ReadLine(); } catch { } stop.Set(); }) { IsBackground = true }.Start();

        var sw = Stopwatch.StartNew();
        while (!stop.IsSet && sw.Elapsed.TotalMinutes < maxMinutes && !probe.Full)
        {
            probe.Tick(sw.Elapsed.TotalSeconds);
            stop.Wait(50);
        }
        probe.Finish(sw.Elapsed.TotalSeconds, probe.Full ? "용량 한도(500MB)" : stop.IsSet ? "사용자가 끝냄" : $"{maxMinutes}분 지남");
        Console.WriteLine();
        Console.WriteLine($"끝났습니다. 저장 위치: {dir}");
        try { Process.Start("explorer.exe", $"\"{dir}\""); } catch { }
        return 0;
    }

    private static string? Arg(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
}

/// <summary>공유 메모리 페이지 하나 (읽기 전용).</summary>
internal sealed class Page : IDisposable
{
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);
    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr handle, uint access, uint offHigh, uint offLow, UIntPtr bytes);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32")]
    private static extern UIntPtr VirtualQuery(IntPtr address, out MemInfo info, UIntPtr length);
    [StructLayout(LayoutKind.Sequential)]
    private struct MemInfo { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public UIntPtr RegionSize; public uint State, Protect, Type; }

    private const uint FileMapRead = 0x0004;
    private const int MaxBytes = 65536;
    private readonly IntPtr _handle, _view;
    public readonly string Name;
    public readonly byte[] Buffer;

    private Page(string name, IntPtr handle, IntPtr view, int size) { Name = name; _handle = handle; _view = view; Buffer = new byte[size]; }

    public static Page? TryOpen(string name)
    {
        var h = OpenFileMappingW(FileMapRead, false, name);
        if (h == IntPtr.Zero) return null;
        var v = MapViewOfFile(h, FileMapRead, 0, 0, UIntPtr.Zero);
        if (v == IntPtr.Zero) { CloseHandle(h); return null; }
        VirtualQuery(v, out var mi, (UIntPtr)Marshal.SizeOf<MemInfo>());
        int size = (int)Math.Min((ulong)mi.RegionSize, MaxBytes);
        return new Page(name, h, v, Math.Max(size, 4096));
    }

    public byte[] Read() { Marshal.Copy(_view, Buffer, 0, Buffer.Length); return Buffer; }

    public void Dispose() { UnmapViewOfFile(_view); CloseHandle(_handle); }
}

internal sealed class Probe : IDisposable
{
    private const long MaxRawBytes = 500L * 1024 * 1024;
    private readonly string _dir, _suffix;
    private readonly StreamWriter _log, _csv;
    private readonly BinaryWriter _raw;
    private Page? _ph, _gr, _st;
    private double _nextTry, _nextCsv, _nextProc, _nextStatus, _lastPacketAt;
    private int _lastPhPacket = int.MinValue, _staticN;
    private byte[]? _lastStatic;
    private (int status, int session, int laps, int last, int best, int sector)? _prev;
    private long _ticks;

    public bool Full => _raw.BaseStream.Length > MaxRawBytes;

    public Probe(string dir, string suffix)
    {
        _dir = dir; _suffix = suffix;
        _log = new StreamWriter(Path.Combine(dir, "log.txt"), false, new UTF8Encoding(true)) { AutoFlush = true };
        _csv = new StreamWriter(Path.Combine(dir, "timeline.csv"), false, new UTF8Encoding(true));
        _raw = new BinaryWriter(File.Create(Path.Combine(dir, "raw.bin")));
        _raw.Write(Encoding.ASCII.GetBytes("RPROBE01"));
        _csv.WriteLine(string.Join(",",
            "t", "phPacket", "grPacket", "status", "session", "completedLaps", "position", "iCurrent", "iLast", "iBest",
            "sessionLeft", "distance", "isInPit", "sector", "lastSectorTime", "numberOfLaps",
            "strCurrent", "strLast", "strBest", "tyre", "f244", "normPos", "f252", "f256", "f260", "f264",
            "acc_inPitLane1236", "acc_valid1408", "acc_delta1360", "acc_estimated1396",
            "gas", "brake", "fuel", "gear", "rpm", "speedKmh"));
        Log($"측정 시작 {DateTime.Now:yyyy-MM-dd HH:mm:ss}, 프로그램 {Environment.ProcessPath}");
        Log($"찾는 이름: Local\\acpmf_physics{suffix}, Local\\acpmf_graphics{suffix}, Local\\acpmf_static{suffix}");
        LogProcesses();
    }

    private void Log(string s)
    {
        _log.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {s}");
    }

    private void LogProcesses()
    {
        // 게임으로 보이는 프로세스 이름과 창 제목 (어느 게임이 메모리를 내보내는지 구분용)
        var keys = new[] { "rally", "assetto", "acs", "acc", "ac2", "acr", "kunos", "supernova" };
        var found = new List<string>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                string n = p.ProcessName;
                if (keys.Any(k => n.Contains(k, StringComparison.OrdinalIgnoreCase)))
                {
                    string title = ""; try { title = p.MainWindowTitle; } catch { }
                    found.Add($"{n}.exe (PID {p.Id}){(title.Length > 0 ? $" 창: {title}" : "")}");
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
        Log("게임 후보 프로세스: " + (found.Count > 0 ? string.Join(" | ", found) : "없음"));
    }

    private void Close()
    {
        _ph?.Dispose(); _gr?.Dispose(); _st?.Dispose();
        _ph = _gr = _st = null;
    }

    public void Tick(double t)
    {
        if (t >= _nextProc) { _nextProc = t + 30; if (_ticks > 0) LogProcesses(); }
        if (_ph == null)
        {
            if (t < _nextTry) { Status(t, "게임의 공유 메모리를 기다리는 중… (게임을 켜고 스테이지에 들어가 보세요)"); return; }
            _nextTry = t + 1;
            _ph = Page.TryOpen(@"Local\acpmf_physics" + _suffix);
            _gr = Page.TryOpen(@"Local\acpmf_graphics" + _suffix);
            _st = Page.TryOpen(@"Local\acpmf_static" + _suffix);
            if (_ph == null || _gr == null || _st == null)
            {
                if (_ph != null || _gr != null || _st != null)
                    Log($"일부만 열림: physics {(_ph != null)}, graphics {(_gr != null)}, static {(_st != null)}");
                Close();
                Status(t, "게임의 공유 메모리를 기다리는 중… (게임을 켜고 스테이지에 들어가 보세요)");
                return;
            }
            Log($"공유 메모리 열림: physics {_ph.Buffer.Length}바이트, graphics {_gr.Buffer.Length}바이트, static {_st.Buffer.Length}바이트");
            LogProcesses();
            _lastPacketAt = t; _lastPhPacket = int.MinValue;
        }

        var ph = _ph.Read();
        var gr = _gr!.Read();
        var st = _st!.Read();
        _ticks++;

        int phPacket = I(ph, 0);
        if (phPacket != _lastPhPacket) { _lastPhPacket = phPacket; _lastPacketAt = t; }
        else if (t - _lastPacketAt > 10)
        {
            // 10초 동안 갱신이 없으면 게임이 꺼졌을 수 있다: 닫고 다시 찾는다 (붙잡고 있으면 옛 매핑이 남는다)
            Log("10초 동안 physics 값이 안 바뀜 → 닫고 다시 찾음");
            Close();
            return;
        }

        // 원본 기록 (0.05초마다)
        _raw.Write(t); _raw.Write(ph.Length); _raw.Write(ph); _raw.Write(gr.Length); _raw.Write(gr);

        // 정적 페이지가 바뀌면 통째로 남기고, 그 안의 글자들도 log에
        if (_lastStatic == null || !_lastStatic.AsSpan().SequenceEqual(st))
        {
            _lastStatic = (byte[])st.Clone();
            File.WriteAllBytes(Path.Combine(_dir, $"static-{++_staticN}.bin"), st);
            Log($"static 페이지 바뀜 (static-{_staticN}.bin). ACC 위치로 읽으면: 버전 '{W(st, 0, 15)}' / '{W(st, 30, 15)}', 세션 수 {I(st, 60)}, 차 수 {I(st, 64)}, "
                + $"차 '{W(st, 68, 33)}', 트랙 '{W(st, 134, 33)}', 이름 '{W(st, 200, 33)} {W(st, 266, 33)}', 섹터 수 {I(st, 400)}, 최대 RPM {I(st, 412)}, AC1 레이아웃 '{W(st, 524, 33)}'");
            Log("  static 안의 글자: " + Strings(st));
            Log("  graphics 안의 글자: " + Strings(gr));
        }

        // 상태·랩 수·기록이 바뀐 순간
        var now = (I(gr, 4), I(gr, 8), I(gr, 132), I(gr, 144), I(gr, 148), I(gr, 164));
        if (_prev is not { } p || p != now)
        {
            Log($"graphics 바뀜: 상태 {now.Item1}, 세션 {now.Item2}, completedLaps {now.Item3}, iLast {now.Item4}, iBest {now.Item5}, 섹터 {now.Item6}"
                + $" | iCurrent {I(gr, 140)}, 진행률 {F(gr, 248):0.0000}, 거리 {F(gr, 156):0.0}, 글자 '{W(gr, 12, 15)}' / '{W(gr, 42, 15)}' / '{W(gr, 72, 15)}'");
            _prev = now;
        }

        if (t >= _nextCsv)
        {
            _nextCsv = t + 0.1;
            var c = CultureInfo.InvariantCulture;
            string f(float v) => v.ToString("0.#####", c);
            _csv.WriteLine(string.Join(",",
                t.ToString("0.000", c), phPacket, I(gr, 0), I(gr, 4), I(gr, 8), I(gr, 132), I(gr, 136), I(gr, 140), I(gr, 144), I(gr, 148),
                f(F(gr, 152)), f(F(gr, 156)), I(gr, 160), I(gr, 164), I(gr, 168), I(gr, 172),
                Q(W(gr, 12, 15)), Q(W(gr, 42, 15)), Q(W(gr, 72, 15)), Q(W(gr, 176, 33)), f(F(gr, 244)), f(F(gr, 248)),
                f(F(gr, 252)), f(F(gr, 256)), f(F(gr, 260)), f(F(gr, 264)),
                gr.Length > 1240 ? I(gr, 1236) : 0, gr.Length > 1412 ? I(gr, 1408) : 0, gr.Length > 1364 ? I(gr, 1360) : 0, gr.Length > 1400 ? I(gr, 1396) : 0,
                f(F(ph, 4)), f(F(ph, 8)), f(F(ph, 12)), I(ph, 16), I(ph, 20), f(F(ph, 28))));
            if (_ticks % 50 == 0) _csv.Flush();
        }
        Status(t, $"기록 중 | 상태 {I(gr, 4)} | 랩 {I(gr, 132)} | 지금 {I(gr, 140)}ms | 직전 {I(gr, 144)}ms | 진행률 {F(gr, 248):0.000} | {F(ph, 28):0}km/h | {_raw.BaseStream.Length / 1048576}MB");
    }

    private void Status(double t, string s)
    {
        if (t < _nextStatus) return;
        _nextStatus = t + 0.5;
        string line = $"[{TimeSpan.FromSeconds(t):mm\\:ss}] {s}";
        int w = 119; try { w = Math.Max(20, Console.WindowWidth - 1); } catch { }
        Console.Write("\r" + (line.Length > w ? line[..w] : line.PadRight(w)));
    }

    public void Finish(double t, string why)
    {
        Log($"측정 끝 ({why}), {t:0}초, 읽기 {_ticks}번, raw.bin {_raw.BaseStream.Length / 1048576.0:0.0}MB");
        _csv.Flush();
    }

    public void Dispose()
    {
        Close();
        _raw.Dispose(); _csv.Dispose(); _log.Dispose();
    }

    private static int I(byte[] b, int o) => o + 4 <= b.Length ? BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o)) : 0;
    private static float F(byte[] b, int o) => o + 4 <= b.Length ? BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(o)) : 0;

    /// <summary>wchar 문자열 (UTF-16, 0에서 끝).</summary>
    private static string W(byte[] b, int o, int chars)
    {
        if (o + chars * 2 > b.Length) return "";
        var s = Encoding.Unicode.GetString(b, o, chars * 2);
        int z = s.IndexOf('\0');
        return (z >= 0 ? s[..z] : s).Trim();
    }

    private static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>페이지 안에서 UTF-16 글자가 3자 이상 이어진 곳 (위치:글자). 모르는 위치의 트랙·스테이지 이름을 찾는 용.</summary>
    private static string Strings(byte[] b)
    {
        var sb = new StringBuilder();
        for (int o = 0; o + 6 <= b.Length; o += 2)
        {
            int n = 0;
            while (o + n * 2 + 2 <= b.Length)
            {
                char ch = (char)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o + n * 2));
                if (ch is >= ' ' and <= '~' || ch is >= '가' and <= '힣') n++; else break;
            }
            if (n >= 3)
            {
                sb.Append($"[{o}] {Encoding.Unicode.GetString(b, o, n * 2)}  ");
                o += n * 2;
            }
        }
        return sb.Length > 0 ? sb.ToString() : "없음";
    }
}
