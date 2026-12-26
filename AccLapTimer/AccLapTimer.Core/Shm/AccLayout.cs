namespace AccLapTimer.Core.Shm;

/// <summary>어느 게임의 공유 메모리인지. 두 게임은 매핑 이름이 같아서 실행 중인 프로그램으로 구분한다.</summary>
public enum Game { Acc, Ac }

/// <summary>
/// 원래 아세토코르사(AC1)의 공유 메모리에서 ACC와 위치가 다른 필드.
/// AC1 문서(SharedFileOut.h, #pragma pack(4))의 구조체를 계산한 값이고, 게임에 설치된 앱의 구조 정의(sim_info.py)와도 일치한다.
/// 앞부분(상태·세션·랩 수·랩 시간·섹터·피트·진행률)과 물리·정적 페이지의 앞부분은 ACC와 같다.
/// ACC는 AC1 구조 뒤에 필드를 덧붙이면서 진행률(248) 뒤를 바꿨다: AC1은 내 차 좌표 하나뿐이고 유효 랩 값이 없다.
/// </summary>
public static class AcLayout
{
    /// <summary>AC1 서킷·차량 id 앞에 붙인다. 같은 이름의 ACC 서킷(몬차 등) 기록과 섞이지 않게.</summary>
    public const string Prefix = "ac:";

    public static class Physics
    {
        public const int NumberOfTyresOut = 244;   // 트랙 밖으로 나간 바퀴 수 (0~4)
    }

    public static class Graphics
    {
        public const int NumberOfLaps = 172;       // 랩 수로 정한 레이스의 전체 랩 (시간으로 정하면 0)
        public const int CarCoordinates = 252;     // float[3] 내 차 (x, y, z)
        public const int Flag = 268;
        public const int IsInPitLane = 276;
        public const int Size = 288;               // 여기까지만 쓴다 (버전마다 뒤에 필드가 붙는다)
    }

    public static class Static
    {
        public const int TrackConfiguration = 524; // wchar 문자열 (레이아웃: gp, national 등. 없으면 빈 값)
    }

    /// <summary>
    /// AC1은 랩이 유효한지 알려 주지 않는다. 바퀴가 이 수보다 많이 트랙 밖으로 나가면 무효로 본다
    /// (게임 기본 규칙: 두 바퀴까지는 허용).
    /// </summary>
    public const int TyresOutAllowed = 2;
}

/// <summary>
/// ACC 공유 메모리 안에서 필요한 필드의 위치(바이트 오프셋).
///
/// Kunos 공식 문서(v1.8)의 C 구조체(#pragma pack(4), wchar_t = 2바이트)를 그대로 계산한 값이고,
/// 파이썬 버전에서 실제로 켜진 ACC의 값을 읽어 맞는지 확인했다(시간 문자열과 ms 값, 타이어 이름 등이 일치).
/// 구조체 전체를 옮겨 적지 않고 오프셋만 두는 이유: 필요한 필드만 읽으면 되고,
/// 뒤쪽 필드가 게임 버전마다 바뀌어도 영향을 받지 않기 때문이다.
/// 가짜 ACC(FakeAcc)도 같은 표를 써서 값을 쓰므로, 읽는 쪽과 쓰는 쪽이 어긋날 일이 없다.
/// </summary>
public static class AccLayout
{
    // 매핑 이름. ACC_SHM_SUFFIX 환경 변수는 테스트용: 실제 게임과 겹치지 않는 이름으로 가짜 ACC를 돌릴 때 쓴다.
    private static readonly string Suffix = Environment.GetEnvironmentVariable("ACC_SHM_SUFFIX") ?? "";
    public static readonly string PhysicsName = @"Local\acpmf_physics" + Suffix;
    public static readonly string GraphicsName = @"Local\acpmf_graphics" + Suffix;
    public static readonly string StaticName = @"Local\acpmf_static" + Suffix;

    // 각 페이지에서 읽을 범위(이 바이트 수만큼만 복사한다)
    public const int PhysicsSize = 592;     // currentMaxRpm(588)까지 (휴대폰 대시보드용 값 포함)
    public const int GraphicsSize = 1588;   // gapBehind(1584)까지
    public const int StaticSize = 592;     // AC1의 trackConfiguration(524, wchar[33])까지. ACC 정적 페이지는 이보다 크다.

    public static class Physics
    {
        public const int PacketId = 0;   // 갱신될 때마다 증가 → 게임이 살아 있는지 판단
        public const int Gas = 4;
        public const int Brake = 8;
        public const int SpeedKmh = 28;
        // 아래는 휴대폰 대시보드용
        public const int Fuel = 12;                 // 남은 연료(L)
        public const int Gear = 16;                 // 0 = 후진, 1 = 중립, 2 = 1단 …
        public const int Rpm = 20;
        public const int WheelsPressure = 88;       // float[4] psi (FL FR RL RR)
        public const int TyreCoreTemp = 152;        // float[4] °C
        public const int CarDamage = 224;           // float[5] 앞·뒤·왼쪽·오른쪽·합계
        public const int PitLimiterOn = 248;
        public const int AirTemp = 288;
        public const int RoadTemp = 292;
        public const int BrakeTemp = 348;           // float[4] °C
        public const int BrakeBias = 564;           // 0~1, 차마다 게임 화면 값과 차이가 있다 (BrakeBiasOffset)
        public const int CurrentMaxRpm = 588;
    }

    public static class Graphics
    {
        public const int PacketId = 0;
        public const int Status = 4;              // 0 OFF, 1 REPLAY, 2 LIVE, 3 PAUSE
        public const int Session = 8;             // 세션 종류
        public const int CompletedLaps = 132;     // 늘어나는 순간 = 랩 완주
        public const int RacePosition = 136;      // 순위 (타이밍 위젯 표시용)
        public const int ICurrentTime = 140;      // 현재 랩 진행 시간(ms)
        public const int ILastTime = 144;         // 직전 랩 시간(ms)
        public const int IBestTime = 148;
        public const int IsInPit = 160;
        public const int CurrentSectorIndex = 164;
        public const int LastSectorTime = 168;
        public const int TyreCompound = 176;      // wchar[33]
        public const int NormalizedCarPosition = 248; // 트랙상 진행률 0~1 (도미넌스·델타 계산용)
        public const int ActiveCars = 252;
        public const int CarCoordinates = 256;    // float[60][3] (x, y, z)
        public const int CarId = 976;             // int[60]
        public const int PlayerCarId = 1216;
        public const int IsInPitLane = 1236;
        public const int IsValidLap = 1408;
        public const int MaxCars = 60;
        // 아래는 휴대폰 대시보드용
        public const int SessionTimeLeft = 152;   // float ms
        public const int Flag = 1224;             // FlagName 참고
        public const int Tc = 1268;
        public const int TcCut = 1272;
        public const int EngineMap = 1276;        // 0부터 (게임 화면은 +1)
        public const int Abs = 1280;
        public const int FuelXLap = 1284;         // 랩당 연료(L)
        public const int IDeltaLapTime = 1360;    // 게임이 계산한 델타(ms)
        public const int IEstimatedLapTime = 1396;
        public const int FuelEstimatedLaps = 1412;
        public const int GlobalYellow1 = 1504;    // int[3] 섹터 1·2·3에 노란 깃발
        public const int GlobalRed = 1528;
        public const int TrackGripStatus = 1556;  // GripName 참고
        public const int RainIntensity = 1560;
    }

    public static class Static
    {
        public const int CarModel = 68;       // wchar[33]
        public const int Track = 134;         // wchar[33]
        public const int PlayerName = 200;    // wchar[33]
        public const int PlayerSurname = 266; // wchar[33]
        public const int SectorCount = 400;
        public const int StringChars = 33;
        public const int NumCars = 64;
        public const int MaxRpm = 412;
        public const int MaxFuel = 416;
    }

    /// <summary>깃발 (graphics.flag).</summary>
    public static string FlagName(int f) => f switch
    {
        1 => "blue", 2 => "yellow", 3 => "black", 4 => "white", 5 => "checkered", 6 => "penalty", 7 => "green", 8 => "orange", _ => "",
    };

    /// <summary>노면 상태 (graphics.trackGripStatus).</summary>
    public static string GripName(int g) => g switch
    {
        0 => "그린", 1 => "빠름", 2 => "최적", 3 => "미끄러움", 4 => "약간 젖음", 5 => "젖음", 6 => "침수", _ => "",
    };

    /// <summary>
    /// 브레이크 밸런스: 공유 메모리 값(0~1)×100에 차마다 다른 값을 더해야 게임 화면의 숫자가 된다.
    /// (커뮤니티에서 정리한 표. 모르는 차는 0을 더한다.)
    /// </summary>
    public static double BrakeBiasOffset(string car) => car switch
    {
        "porsche_991_gt3_r" or "porsche_991ii_gt3_r" or "porsche_992_gt3_r" => -21,
        "ferrari_488_gt3" or "ferrari_488_gt3_evo" or "mclaren_650s_gt3" or "mclaren_720s_gt3" or "mclaren_720s_gt3_evo" or "bmw_m2_cs_racing" => -17,
        "bmw_m6_gt3" or "nissan_gt_r_gt3_2017" or "nissan_gt_r_gt3_2018" or "alpine_a110_gt4" or "audi_r8_gt4" or "maserati_mc_gt4" => -15,
        "audi_r8_lms" or "audi_r8_lms_evo" or "audi_r8_lms_evo_ii" or "honda_nsx_gt3" or "honda_nsx_gt3_evo" or "lamborghini_gallardo_rex"
            or "lamborghini_huracan_gt3" or "lamborghini_huracan_gt3_evo" or "lamborghini_huracan_gt3_evo2" or "lamborghini_huracan_st"
            or "lamborghini_huracan_st_evo2" or "lexus_rc_f_gt3" or "mercedes_amg_gt3" or "mercedes_amg_gt3_evo" or "bmw_m4_gt3" => -14,
        "ferrari_488_challenge_evo" => -13,
        "amr_v12_vantage_gt3" or "amr_v8_vantage_gt3" or "bentley_continental_gt3_2016" or "bentley_continental_gt3_2018" or "jaguar_g3" => -7,
        "porsche_991ii_gt3_cup" or "porsche_992_gt3_cup" or "ferrari_296_gt3" => -5,
        "amr_v8_vantage_gt4" or "ktm_xbow_gt4" or "mercedes_amg_gt4" or "porsche_718_cayman_gt4_mr" => -20,
        "bmw_m4_gt4" => -22,
        "chevrolet_camaro_gt4r" or "ginetta_g55_gt4" => -18,
        "mclaren_570s_gt4" => -9,
        _ => 0,
    };

    public const int StatusOff = 0, StatusReplay = 1, StatusLive = 2, StatusPause = 3;

    /// <summary>랩 기록이 없을 때 ACC가 넣는 값(int 최댓값). 랩타임으로 저장하면 안 된다.</summary>
    public const int InvalidTime = int.MaxValue;

    public static string SessionName(int session) => session switch
    {
        0 => "PRACTICE", 1 => "QUALIFY", 2 => "RACE", 3 => "HOTLAP", 4 => "TIME_ATTACK",
        5 => "DRIFT", 6 => "DRAG", 7 => "HOTSTINT", 8 => "HOTLAP_SUPERPOLE", _ => "UNKNOWN",
    };
}
