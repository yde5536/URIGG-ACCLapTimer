using AccLapTimer.Core.Shm;

namespace AccLapTimer.Core;

/// <summary>
/// LED 미리보기: 게임 없이 상황을 흉내 낸 값을 만든다. 그림은 실제와 같은 LedPanel이 그리므로 게임에서와 똑같이 움직인다.
/// </summary>
public static class LedDemo
{
    public const double Seconds = 7;
    public static readonly string[] Names = ["left", "right", "both", "yellow", "yellowcar", "yellowsector", "blue", "white", "green", "red", "checkered", "black", "orange", "penalty",
        "shift", "sector", "invalid", "pit", "pitspeed", "pitexit", "damage", "fuel", "clock"];

    public static LedInput Input(string name, double t, DateTime clock)
    {
        const float speed = 50;                                    // m/s (180 km/h), +X 쪽으로 달린다
        float x = (float)(1000 + t * speed);
        int rpm = 6000, gear = 5, flag = 0, sector = 1;
        bool valid = true, pit = false, red = false, lane = false;
        int sectors = 0;
        float[] damage = [0, 0, 0, 0];
        float fuel = 40;
        var cars = new List<CarSpot>();
        // 뒤에서 다가와 나란히 달리다 앞으로 빠진다. +X로 달리면 왼쪽 = −Z
        void Car(int side, double late = 0)
        {
            double u = Math.Clamp(t - late, 0, Seconds);
            double ahead = u < 2.5 ? -14 + u * 5 : u < 5.5 ? -1.5 + (u - 2.5) * 0.6 : 0.3 + (u - 5.5) * 7;
            cars.Add(new CarSpot((float)(x + ahead), 0, side * 3f));
        }
        switch (name)
        {
            case "left": Car(-1); break;
            case "right": Car(1); break;
            case "both": Car(-1); Car(1, 0.8); break;
            case "yellow": flag = t < 6 ? 2 : 7; break;
            case "yellowcar": flag = 2; Car(-1); break;
            case "yellowsector": sectors = t < 3.5 ? 2 : 5; break;
            case "blue": flag = 1; break;
            case "white": flag = 4; break;
            case "green": flag = t % 3 < 2.6 ? 7 : 0; break;
            case "red": red = true; break;
            case "black": flag = 3; break;
            case "orange": flag = 8; break;
            case "penalty": flag = 6; break;
            case "pitspeed": lane = true; break;
            case "pitexit":
                lane = t < 0.7;
                cars.Add(new CarSpot((float)(1000 + t * speed - 90 + t * 11), 0, -12, 9));
                break;
            case "damage":
                for (int k = 0; k < 4; k++) damage[k] = t > 0.4 + k * 1.6 ? 40 : 0;     // 앞 → 뒤 → 왼쪽 → 오른쪽
                break;
            case "checkered": flag = 5; break;
            case "invalid": valid = t < 1; break;
            case "shift":
                gear = 3 + (int)(t / 1.7) % 4;
                rpm = (int)(5600 + 2400 * (t % 1.7 / 1.7));
                break;
            case "sector": sector = t < 1 ? 0 : t < 4 ? 1 : 2; break;
            case "pit": pit = true; break;
            case "fuel": fuel = 3; break;
        }
        var state = name == "clock" ? new LiveState(GameState.Menu)
            : new LiveState(GameState.Live, "monza", "", "RACE", LapNumber: 5, CurrentMs: 30000 + (int)(t * 1000), LapValid: valid);
        var tele = new AccTelemetry(gear + 1, rpm, 8000, fuel, 120, 3, fuel / 3, [27, 27, 27, 27], [85, 85, 85, 85], [400, 400, 400, 400], 57,
            3, 2, 3, 1, pit, 22, 30, 2, 0, flag, speed * 3.6f, 600000, 0, 0, 0, 0, 20, x, 0, 0, [.. cars], lane, sectors, red, damage);
        var tv = new TimingView(true, 5, state.CurrentMs, true, valid, null, new int?[3], [Pace.Green, Pace.Yellow, Pace.None], sector,
            new Pace[TimingBoard.Minis], Pace.None, "");
        return new LedInput(state, name == "clock" ? null : tele, tv, clock, true);
    }
}
