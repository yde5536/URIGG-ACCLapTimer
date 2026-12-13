using AccLapTimer.Core;

namespace AccLapTimer.Tests;

public class CornerTests
{
    /// <summary>
    /// 둘레를 따라 일정 간격으로 찍은 점으로 주행 기록을 만든다.
    /// 코너에서는 속도를 낮춰 Apex(가장 느린 곳)가 코너 안에 오게 한다.
    /// </summary>
    private static LapTrace Track(List<(float X, float Z, bool Corner)> path)
    {
        var raw = new List<TraceSample>();
        for (int i = 0; i < path.Count; i++)
        {
            float p = (float)i / (path.Count - 1);
            raw.Add(new TraceSample(p, (int)(p * 100000), path[i].X, path[i].Z, path[i].Corner ? 80 : 250, 1, 0));
        }
        return LapTrace.Build(raw, 100000)!;
    }

    [Fact]
    public void RoundedRectangle_HasFourCornersSameDirection()
    {
        // 1000m x 600m 직사각형, 모서리 반지름 60m, 반시계 방향(수학 좌표)
        var path = new List<(float, float, bool)>();
        const double r = 60, w = 1000, h = 600;
        void Line(double x0, double z0, double x1, double z1)
        {
            int n = (int)(Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) / 2);
            for (int i = 0; i < n; i++) path.Add(((float)(x0 + (x1 - x0) * i / n), (float)(z0 + (z1 - z0) * i / n), false));
        }
        void Arc(double cx, double cz, double from)
        {
            for (int i = 0; i < 48; i++)
            {
                double a = from + Math.PI / 2 * i / 48;
                path.Add(((float)(cx + r * Math.Cos(a)), (float)(cz + r * Math.Sin(a)), true));
            }
        }
        Line(r, 0, w - r, 0); Arc(w - r, r, -Math.PI / 2);
        Line(w, r, w, h - r); Arc(w - r, h - r, 0);
        Line(w - r, h, r, h); Arc(r, h - r, Math.PI / 2);
        Line(0, h - r, 0, r); Arc(r, r, Math.PI);

        var corners = Corners.Detect(Track(path));

        Assert.Equal(4, corners.Count);
        Assert.Equal([1, 2, 3, 4], corners.Select(c => c.Number));
        Assert.All(corners, c => Assert.InRange(c.AngleDeg, 75, 105));
        Assert.Single(corners.Select(c => c.Left).Distinct());       // 모두 같은 방향
    }

    [Fact]
    public void Chicane_IsTwoCorners()
    {
        // 직선 → 왼쪽으로 꺾었다가 바로 오른쪽으로 돌아오는 시케인 → 직선 (닫힌 길이 아니어도 된다)
        var path = new List<(float, float, bool)>();
        double x = 0, z = 0, heading = 0;
        void Go(double meters, double turnDegTotal, bool corner)
        {
            int n = (int)(meters / 2);
            for (int i = 0; i < n; i++)
            {
                heading += turnDegTotal / n * Math.PI / 180;
                x += 2 * Math.Cos(heading); z += 2 * Math.Sin(heading);
                path.Add(((float)x, (float)z, corner));
            }
        }
        Go(400, 0, false); Go(40, 50, true); Go(40, -50, true); Go(400, 0, false);

        var corners = Corners.Detect(Track(path));

        Assert.Equal(2, corners.Count);
        Assert.NotEqual(corners[0].Left, corners[1].Left);
    }
}
