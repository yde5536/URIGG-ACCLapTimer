namespace AccLapTimer.Core.Shm;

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
    public const int PhysicsSize = 32;
    public const int GraphicsSize = 1412;
    public const int StaticSize = 404;

    public static class Physics
    {
        public const int PacketId = 0;   // 갱신될 때마다 증가 → 게임이 살아 있는지 판단
        public const int Gas = 4;
        public const int Brake = 8;
        public const int SpeedKmh = 28;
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
    }

    public static class Static
    {
        public const int CarModel = 68;       // wchar[33]
        public const int Track = 134;         // wchar[33]
        public const int PlayerName = 200;    // wchar[33]
        public const int PlayerSurname = 266; // wchar[33]
        public const int SectorCount = 400;
        public const int StringChars = 33;
    }

    public const int StatusOff = 0, StatusReplay = 1, StatusLive = 2, StatusPause = 3;

    /// <summary>랩 기록이 없을 때 ACC가 넣는 값(int 최댓값). 랩타임으로 저장하면 안 된다.</summary>
    public const int InvalidTime = int.MaxValue;

    public static string SessionName(int session) => session switch
    {
        0 => "PRACTICE", 1 => "QUALIFY", 2 => "RACE", 3 => "HOTLAP", 4 => "TIME_ATTACK",
        5 => "DRIFT", 6 => "DRAG", 7 => "HOTSTINT", 8 => "HOTLAP_SUPERPOLE", _ => "UNKNOWN",
    };
}
