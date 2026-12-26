namespace AccLapTimer.Core;

/// <summary>랩 하나의 코너별 주행: 브레이크를 어디서 얼마나 밟고, 얼마나 느려졌다가, 어디서 풀 스로틀을 밟았는지.</summary>
public sealed record CornerDrive(int Corner, bool Left, double EntrySpeed, double MinSpeed, double ExitSpeed,
    double? BrakeBeforeApexM, int MaxBrakePct, double? FullThrottleAfterApexM, double TimeMs);

/// <summary>코너 구간 안의 한 점. M = 가장 느린 지점까지 남은 거리 (음수면 그 앞, 양수면 지난 뒤).</summary>
public sealed record CornerPoint(double M, double Speed, int Throttle, int Brake);

public static class LapCorners
{
    /// <summary>shape = 코너를 찾을 랩 (보통 가장 빠른 유효 랩: 다른 화면과 코너 번호를 맞추려고).</summary>
    public static List<CornerDrive> Of(LapTrace t, LapTrace shape)
    {
        double step = Corners.LengthM(t) / t.Points;
        return CornerCompare.Compare(t, t, Corners.Detect(shape)).Select(r =>
        {
            int to = Math.Min(t.Points - 1, r.To), k = r.Corner.Start;
            for (int i = r.Corner.Start; i <= r.Corner.End; i++) if (t.Speed[i] < t.Speed[k]) k = i;     // 이 랩에서 가장 느렸던 지점
            double entry = 0, brake = 0;
            for (int i = r.From; i <= k; i++) { entry = Math.Max(entry, t.Speed[i]); brake = Math.Max(brake, t.Brake[i]); }
            double? full = null;
            for (int i = k; i <= to && full == null; i++) if (t.Gas[i] >= 0.95f) full = (i - k) * step;
            float end = r.To >= t.Points ? t.LapTimeMs : t.Time[r.To];
            return new CornerDrive(r.Corner.Number, r.Corner.Left, Math.Round(entry, 1), Math.Round(t.Speed[k], 1), Math.Round(t.Speed[to], 1),
                CornerCompare.BrakeStart(t, r.From, k) is double b ? Math.Round((k - b) * step) : null, (int)Math.Round(brake * 100),
                full is double f ? Math.Round(f) : null, Math.Round(end - t.Time[r.From]));
        }).ToList();
    }

    /// <summary>코너 하나를 약 everyM미터 간격의 점으로. 없는 코너 번호면 빈 목록.</summary>
    public static List<CornerPoint> Points(LapTrace t, LapTrace shape, int corner, double everyM = 12)
    {
        double step = Corners.LengthM(t) / t.Points;
        var r = CornerCompare.Compare(t, t, Corners.Detect(shape)).FirstOrDefault(x => x.Corner.Number == corner);
        if (r == null) return [];
        int skip = Math.Max(1, (int)Math.Round(everyM / step)), k = r.Corner.Apex;
        var list = new List<CornerPoint>();
        for (int i = r.From; i < Math.Min(t.Points, r.To); i += skip)
            list.Add(new(Math.Round((i - k) * step), Math.Round(t.Speed[i], 1), (int)Math.Round(t.Gas[i] * 100), (int)Math.Round(t.Brake[i] * 100)));
        return list;
    }
}
