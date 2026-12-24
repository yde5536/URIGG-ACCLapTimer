using AccLapTimer.Core;

namespace AccLapTimer.Tests;

public class UpdateFilesTests
{
    [Fact]
    public void Old_PicksOnlyInstalledOrOlderInstallers()
    {
        string[] all =
        [
            @"C:\t\AccLapTimer_1.9.2_x64-setup.exe", @"C:\t\AccLapTimer_1.17.1_x64-setup.exe", @"C:\t\AccLapTimer_1.18.0_x64-setup.exe",
            @"C:\t\AccLapTimer_1.18.1_x64-setup.exe", @"C:\t\AccLapTimer_2.0.0_x64-setup.exe",      // 아직 설치하지 않은 새 버전
            @"C:\t\laps.db", @"C:\t\AccLapTimer_1.0.0_x64-setup.exe.bak", @"C:\t\Other_1.0.0_x64-setup.exe", @"C:\t\AccLapTimer_..._x64-setup.exe",
        ];
        Assert.Equal(all[..3], UpdateFiles.Old(all, new Version(1, 18, 0)));
    }
}
