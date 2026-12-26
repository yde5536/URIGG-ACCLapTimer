using System.Globalization;
using System.Text;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// 원래 아세토코르사(AC1) 지원을 맞춰 보기 위한 진단 기록.
/// AC1은 랩 유효 여부를 직접 알려 주지 않아 바퀴 이탈 수로 추정하는데, 게임 판정과 맞는지는 실제 주행 값을 봐야 안다.
/// 주행 중 0.1초마다, 그리고 랩 수·랩 시간·섹터·피트·바퀴 이탈 수가 바뀌는 순간마다 한 줄씩
/// 기록 폴더의 "ac-진단-날짜.csv"에 남긴다. 하루 파일이 30MB를 넘으면 더 쓰지 않고, 7일이 지난 파일은 지운다.
/// </summary>
public sealed class AcDiagnostics(string dir)
{
    public const long MaxBytes = 30L * 1024 * 1024;
    private readonly StringBuilder _buf = new();
    private double _lastRow = -1, _lastFlush;
    private (int, int, int, bool, bool, int, string, string)? _lastKey;
    private int _lastTime;

    private const string Header = "time,status,session,completedLaps,iCurrentTime,iLastTime,iBestTime,sector,lastSectorTime,inPit,inPitLane,tyresOut,validNow,lapValid,position,x,z,kmh,track,car,sectorCount";

    public void Add(AccSnapshot s, bool lapValid, double now)
    {
        var key = (s.CompletedLaps, s.SectorIndex, s.TyresOut, s.InPit, s.InPitLane, s.LastTimeMs, s.Track, s.Car);
        // 랩 시간이 되돌아간 순간(차고로 돌아가기 등)도 놓치지 않게
        bool jump = s.CurrentTimeMs < _lastTime - 500;
        _lastTime = s.CurrentTimeMs;
        if (now - _lastRow < 0.1 && key == _lastKey && !jump) return;
        _lastRow = now; _lastKey = key;
        var c = CultureInfo.InvariantCulture;
        _buf.Append(DateTime.Now.ToString("HH:mm:ss.fff", c)).Append(',')
            .Append(s.Status).Append(',').Append(s.Session).Append(',').Append(s.CompletedLaps).Append(',')
            .Append(s.CurrentTimeMs).Append(',').Append(s.LastTimeMs).Append(',').Append(s.BestTimeMs).Append(',')
            .Append(s.SectorIndex).Append(',').Append(s.LastSectorMs).Append(',')
            .Append(s.InPit ? 1 : 0).Append(',').Append(s.InPitLane ? 1 : 0).Append(',').Append(s.TyresOut).Append(',')
            .Append(s.IsValidLap ? 1 : 0).Append(',').Append(lapValid ? 1 : 0).Append(',')
            .Append(s.Position.ToString("0.00000", c)).Append(',').Append(s.X.ToString("0.0", c)).Append(',').Append(s.Z.ToString("0.0", c)).Append(',')
            .Append(s.SpeedKmh.ToString("0.0", c)).Append(',').Append(s.Track).Append(',').Append(s.Car).Append(',').Append(s.SectorCount)
            .Append("\r\n");
        if (now - _lastFlush >= 1) Flush(now);
    }

    private void Flush(double now)
    {
        _lastFlush = now;
        if (_buf.Length == 0) return;
        try
        {
            var file = Path.Combine(dir, $"ac-진단-{DateTime.Now:yyyy-MM-dd}.csv");
            var info = new FileInfo(file);
            if (info.Exists && info.Length > MaxBytes) { _buf.Clear(); return; }
            if (!info.Exists)
                foreach (var old in Directory.GetFiles(dir, "ac-진단-????-??-??.csv"))
                    if (File.GetLastWriteTime(old) < DateTime.Now.AddDays(-7)) File.Delete(old);
            if (!info.Exists) _buf.Insert(0, Header + "\r\n");
            File.AppendAllText(file, _buf.ToString(), Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _buf.Clear();
    }
}
