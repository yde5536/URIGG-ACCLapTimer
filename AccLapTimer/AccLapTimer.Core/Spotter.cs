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

    public Side Left { get; private set; }
    public Side Right { get; private set; }

    public void Reset() { _from = null; _dir = null; Left = Right = Side.Clear; }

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

    /// <summary>켜질 때는 바로, 꺼질 때는 잠깐 기다렸다가.</summary>
    private static Side Settle(Side was, Side now, ref double until, double t)
    {
        if (now >= was) { if (now != Side.Clear) until = t + HoldSec; return now; }
        return t < until ? was : now;
    }
}
