namespace AccLapTimer.Core;

/// <summary>코너 하나. Apex는 그 코너에서 가장 느렸던 지점(주행 기록 칸 번호).</summary>
public sealed record Corner(int Number, int Start, int End, int Apex, bool Left, double AngleDeg);

/// <summary>
/// 주행 기록의 좌표에서 코너를 찾아 출발선부터 번호를 붙인다.
/// 서킷마다 코너 표를 넣는 대신 달린 선의 휘어짐으로 찾으므로 어느 서킷에서나 동작한다.
/// 방향이 바뀌는 곳을 나누므로 시케인은 두 코너가 된다 (공식 번호 매기는 방식과 같다).
/// 몬차 실제 주행 기록으로 맞춘 값: 공식 코너 1~11과 정확히 일치.
/// </summary>
public static class Corners
{
    private const double MinRadiusM = 700;     // 이보다 완만한 곡선은 직선으로 본다
    private const double MinAngleDeg = 15;     // 이보다 적게 꺾이는 곳(킹크)은 코너로 치지 않는다
    private const double SwingAngleDeg = 25;   // 가속하며 지나는 휨은 이만큼 꺾여야 코너로 친다
    private const double SmoothM = 17;         // 휘어짐을 앞뒤 이 거리만큼 평균 (선의 잔떨림 제거)
    private const double MergeGapM = 30;       // 같은 방향 곡선 사이가 이보다 짧으면 한 코너

    public static List<Corner> Detect(LapTrace t)
    {
        int n = t.Points;
        var list = new List<Corner>();
        if (n < 20) return list;
        float[] x = t.X, z = t.Z;

        double length = 0;
        for (int i = 1; i < n; i++) length += Math.Sqrt(Sq(x[i] - x[i - 1]) + Sq(z[i] - z[i - 1]));
        if (length < 100) return list;              // 좌표가 없는 기록
        double step = length / n;

        // 진행 방향(앞뒤 2칸 차이로)과 1m당 방향 변화(곡률)
        var heading = new double[n];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 2), b = Math.Min(n - 1, i + 2);
            heading[i] = Math.Atan2(z[b] - z[a], x[b] - x[a]);
        }
        var curv = new double[n];
        for (int i = 1; i < n - 1; i++)
        {
            double dh = Wrap(heading[i + 1] - heading[i - 1]);
            double ds = Math.Sqrt(Sq(x[i + 1] - x[i - 1]) + Sq(z[i + 1] - z[i - 1]));
            curv[i] = ds > 1e-6 ? dh / ds : 0;
        }
        int win = Math.Max(1, (int)Math.Round(SmoothM / step));
        var sm = new double[n];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - win), b = Math.Min(n - 1, i + win);
            double s = 0;
            for (int k = a; k <= b; k++) s += curv[k];
            sm[i] = s / (b - a + 1);
        }

        // 기준보다 많이 휘는 구간을 방향별로 묶는다
        double thr = 1 / MinRadiusM;
        var runs = new List<(int A, int B, int Sign)>();
        for (int i = 0; i < n;)
        {
            if (Math.Abs(sm[i]) <= thr) { i++; continue; }
            int sign = Math.Sign(sm[i]), j = i;
            while (j < n && sm[j] * sign > thr) j++;
            if (runs.Count > 0 && runs[^1].Sign == sign && (i - runs[^1].B) * step < MergeGapM)
                runs[^1] = (runs[^1].A, j - 1, sign);
            else runs.Add((i, j - 1, sign));
            i = j;
        }

        foreach (var (a, b, sign) in runs)
        {
            double angle = 0;
            for (int k = a; k <= b; k++) angle += sm[k];
            angle = Math.Abs(angle * step) * 180 / Math.PI;
            if (angle < MinAngleDeg) continue;
            int apex = a;
            for (int k = a; k <= b; k++) if (t.Speed[k] < t.Speed[apex]) apex = k;
            // 들어갈 때 가장 느리고 계속 빨라지는 완만한 휨은 코너가 아니라, 앞 코너를 나와 라인을 되돌리는 움직임이다.
            // (몬차 첫 시케인 뒤가 랩마다 15~22도라 3번 코너로 잡혔다 안 잡혔다 해서 코너가 11개와 12개를 오갔다)
            if (angle < SwingAngleDeg && apex - a <= (b - a) * 0.1) continue;
            // 게임 좌표는 왼손 좌표계라 수학적으로 + 회전(반시계)이 실제로는 오른쪽 코너다
            list.Add(new Corner(list.Count + 1, a, b, apex, Left: sign < 0, angle));
        }
        return list;
    }

    /// <summary>주행 기록 좌표로 잰 한 바퀴 길이(m). 좌표가 없으면 0.</summary>
    public static double LengthM(LapTrace t)
    {
        double length = 0;
        for (int i = 1; i < t.Points; i++) length += Math.Sqrt(Sq(t.X[i] - t.X[i - 1]) + Sq(t.Z[i] - t.Z[i - 1]));
        return length;
    }

    private static double Sq(double v) => v * v;
    private static double Wrap(double a) => Math.IEEERemainder(a, 2 * Math.PI);
}
