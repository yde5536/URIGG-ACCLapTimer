namespace AccLapTimer.Core;

/// <summary>
/// 코너 하나에서 두 랩 비교. 시간 차이는 음수면 랩 A가 빠름.
/// BrakeLaterM: 양수면 랩 A가 그만큼 늦게 브레이크를 밟음 (둘 중 하나라도 안 밟았으면 null).
/// </summary>
public sealed record CornerDiff(Corner Corner, int From, int To, float MinSpeedA, float MinSpeedB, float DeltaMs, double? BrakeLaterM);

public static class CornerCompare
{
    private const double EntryM = 150;     // 코너가 휘기 시작하기 전 이만큼은 그 코너(제동 구간)로 친다
    private const double ExitM = 80;       // 코너가 끝난 뒤 이만큼은 그 코너(탈출 가속)로 친다
    internal const float BrakeOn = 0.2f;

    /// <summary>
    /// 코너마다 두 랩의 최저 속도·브레이크 시작 지점·걸린 시간을 비교한다.
    /// 구간은 코너 앞 제동 구간부터 탈출까지이며, 이웃 코너와는 가운데에서 나눠 겹치지 않게 한다.
    /// </summary>
    public static List<CornerDiff> Compare(LapTrace a, LapTrace b, IReadOnlyList<Corner> corners)
    {
        var list = new List<CornerDiff>();
        int n = a.Points;
        double step = Corners.LengthM(a) / n;
        if (step <= 0 || b.Points != n) return list;
        int entry = (int)Math.Round(EntryM / step), exit = (int)Math.Round(ExitM / step);
        float T(LapTrace t, int i) => i >= n ? t.LapTimeMs : t.Time[i];

        for (int c = 0; c < corners.Count; c++)
        {
            var k = corners[c];
            int lo = c > 0 ? (corners[c - 1].End + k.Start) / 2 : 0;
            int hi = c + 1 < corners.Count ? (k.End + corners[c + 1].Start) / 2 : n;
            int from = Math.Max(lo, k.Start - entry), to = Math.Min(hi, k.End + exit);
            if (to <= from) continue;

            float minA = float.MaxValue, minB = float.MaxValue;
            for (int i = k.Start; i <= k.End; i++) { minA = Math.Min(minA, a.Speed[i]); minB = Math.Min(minB, b.Speed[i]); }
            float delta = (T(a, to) - T(a, from)) - (T(b, to) - T(b, from));

            double? ba = BrakeStart(a, from, k.Apex), bb = BrakeStart(b, from, k.Apex);
            double? later = ba is double x && bb is double y ? (x - y) * step : null;
            list.Add(new CornerDiff(k, from, to, minA, minB, delta, later));
        }
        return list;
    }

    /// <summary>
    /// 구간 안에서 처음 브레이크를 밟은 위치 (칸 번호, 칸 사이는 보간한 소수). 밟지 않았으면 null.
    /// 칸 간격이 몇 m라 그대로 쓰면 차이가 칸 단위(약 6m)로만 나와서 보간한다.
    /// </summary>
    internal static double? BrakeStart(LapTrace t, int from, int apex)
    {
        for (int i = from; i <= apex && i < t.Points; i++)
        {
            if (t.Brake[i] < BrakeOn) continue;
            if (i == from || t.Brake[i] <= t.Brake[i - 1]) return i;
            return i - 1 + (BrakeOn - t.Brake[i - 1]) / (t.Brake[i] - t.Brake[i - 1]);
        }
        return null;
    }
}
