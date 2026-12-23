using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>옆 차 상태: 없음, 뒤에서 옆으로 붙는 중, 나란히 있음.</summary>
public enum Side { Clear, Near, Beside }

/// <summary>
/// 옆 차 알림: 게임이 주는 모든 차의 좌표로 왼쪽·오른쪽에 차가 있는지 알아낸다.
/// 내 차가 향하는 쪽은 조금 전 위치에서 지금 위치로 움직인 방향으로 구한다.
/// 좌표축은 트랙 지도와 같다 (X = 오른쪽, Z = 아래쪽): 실제 게임에서 지도 좌우를 확인한 방향이다.
/// </summary>
public sealed class Spotter
{
    // 차 가운데끼리의 거리(m). GT3 차는 길이 약 4.6m, 폭 약 2m.
    public const double BesideBack = 4.8, BesideFront = 4.2;   // 앞뒤로 겹쳐 있음
    public const double NearBack = 10;                          // 뒤에서 다가오는 중
    public const double MinSide = 1.2, MaxSide = 6;             // 이보다 가까우면 앞뒤 차, 멀면 다른 길
    public const double MaxHeight = 3;                          // 위아래로 겹친 길(스즈카 다리)의 차는 뺀다
    private const double Slack = 0.6;                           // 켜진 뒤에는 조금 더 멀어져야 꺼진다 (깜빡임 방지)
    private const double MinMove = 2.5, MinKmh = 40;
    private const double HoldSec = 0.25;

    private (double X, double Z)? _from;
    private (double X, double Z)? _dir;
    private double _untilL, _untilR;
    private readonly Dictionary<int, (double X, double Z, double At, double Kmh)> _seen = [];

    public const double ExitBack = 100, ExitSide = 40, ExitFaster = 15;   // 피트 출구에서 살피는 거리(m)와 속도 차이(km/h)

    /// <summary>뒤 100m 안에 나보다 빠르게 오는 차가 있는지 (피트에서 나갈 때 쓴다).</summary>
    public bool FastBehind { get; private set; }

    public Side Left { get; private set; }
    public Side Right { get; private set; }

    public void Reset() { _from = null; _dir = null; _seen.Clear(); FastBehind = false; Left = Right = Side.Clear; }

    /// <param name="onlyBeside">출발 직후처럼 차가 몰려 있을 때: 나란히 있는 차만 알린다.</param>
    public void Update(CarSpot[] cars, float x, float y, float z, float kmh, bool active, bool onlyBeside, double now)
    {
        if (_from is not var (fx, fz)) _from = (x, z);
        else
        {
            double mx = x - fx, mz = z - fz, len = Math.Sqrt(mx * mx + mz * mz);
            if (len > 60) { Reset(); _from = (x, z); }           // 순간 이동 (차고로 돌아감)
            else if (len >= MinMove) { _dir = (mx / len, mz / len); _from = (x, z); }
        }
        Behind(cars, x, y, z, kmh, now);
        if (!active || kmh < MinKmh || _dir is not var (dx, dz)) { Left = Right = Side.Clear; return; }

        Side l = Side.Clear, r = Side.Clear;
        foreach (var c in cars)
        {
            double ox = c.X - x, oz = c.Z - z;
            if (Math.Abs(c.Y - y) > MaxHeight) continue;
            double ahead = ox * dx + oz * dz;                    // + = 내 앞
            double side = -ox * dz + oz * dx;                    // + = 내 오른쪽
            var was = side > 0 ? Right : Left;
            double k = was == Side.Clear ? 0 : Slack;
            double s = Math.Abs(side);
            if (s < MinSide - k / 2 || s > MaxSide + k) continue;
            double kb = was == Side.Beside ? Slack : 0;
            var v = ahead >= -(BesideBack + kb) && ahead <= BesideFront + kb ? Side.Beside
                  : !onlyBeside && ahead < 0 && ahead >= -(NearBack + k) ? Side.Near : Side.Clear;
            if (side > 0) { if (v > r) r = v; }
            else if (v > l) l = v;
        }
        Left = Settle(Left, l, ref _untilL, now);
        Right = Settle(Right, r, ref _untilR, now);
    }

    private void Behind(CarSpot[] cars, double x, double y, double z, double kmh, double now)
    {
        bool found = false;
        foreach (var c in cars)
        {
            // 게임은 다른 차의 속도를 주지 않아 0.2초마다 움직인 거리로 구한다
            if (!_seen.TryGetValue(c.Id, out var o)) _seen[c.Id] = o = (c.X, c.Z, now, 0);
            else if (now - o.At >= 0.2)
            {
                double v = Math.Sqrt((c.X - o.X) * (c.X - o.X) + (c.Z - o.Z) * (c.Z - o.Z)) / (now - o.At) * 3.6;
                _seen[c.Id] = o = (c.X, c.Z, now, v < 450 ? v : 0);
            }
            if (_dir is not var (dx, dz) || Math.Abs(c.Y - y) > MaxHeight * 2) continue;
            double ahead = (c.X - x) * dx + (c.Z - z) * dz, side = -(c.X - x) * dz + (c.Z - z) * dx;
            if (ahead < 0 && ahead > -ExitBack && Math.Abs(side) < ExitSide && o.Kmh > kmh + ExitFaster) found = true;
        }
        FastBehind = found;
    }

    /// <summary>켜질 때는 바로, 꺼질 때는 잠깐 기다렸다가.</summary>
    private static Side Settle(Side was, Side now, ref double until, double t)
    {
        if (now >= was) { if (now != Side.Clear) until = t + HoldSec; return now; }
        return t < until ? was : now;
    }
}
