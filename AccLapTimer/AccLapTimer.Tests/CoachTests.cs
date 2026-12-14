using System.Text.Json;
using AccLapTimer.Core;
using AccLapTimer.Core.Shm;

namespace AccLapTimer.Tests;

/// <summary>핫랩 분석: 잃은 곳과 까닭, 코너별 꾸준함, 코너별로 줄일 수 있는 시간, 트랙 이탈 위치.</summary>
public class CoachTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "acc-coach-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        LapStore.ReleaseFiles();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static LapTrace Rect(float kmh, double brakeM) => AnalysisV06Tests.Rect(kmh, brakeM);

    [Fact]
    public void WhereLost_ExplainsEarlyBrakeAndLowCornerSpeed()
    {
        var slow = Rect(80, 60);     // 20m 일찍 브레이크, 코너 10km/h 느림
        var fast = Rect(90, 40);
        var corners = Corners.Detect(fast);

        var lost = Coach.WhereLost(slow, fast, CornerCompare.Compare(slow, fast, corners));

        Assert.Equal(3, lost.Count);                                  // 많이 잃은 세 곳만
        Assert.True(lost[0].LostMs >= lost[1].LostMs && lost[1].LostMs >= lost[2].LostMs);
        Assert.All(lost, l =>
        {
            Assert.True(l.LostMs > 0);
            Assert.Contains(l.Reasons, r => r.StartsWith("브레이크") && r.Contains("일찍"));
            Assert.Contains("최저 속도 10 km/h 낮음", l.Reasons);
        });
        // 빠른 랩 쪽에서 보면 잃은 곳이 없다
        Assert.Empty(Coach.WhereLost(fast, slow, CornerCompare.Compare(fast, slow, corners)));
    }

    [Fact]
    public void Consistency_MeasuresSpreadPerCorner()
    {
        var laps = new[] { Rect(90, 40), Rect(85, 40), Rect(80, 40) };

        var spread = Coach.Consistency(laps, laps[0]);

        Assert.Equal(4, spread.Count);
        Assert.All(spread, s =>
        {
            Assert.Equal(3, s.Laps);
            Assert.True(s.SdMs > 0);
            Assert.True(s.MeanMs > s.BestMs);
            Assert.InRange(s.MinSpeedSd, 4.5f, 5.5f);                // 90 · 85 · 80 → 표준편차 5
            Assert.InRange(s.BrakeSdM!.Value, 0, 3);                // 브레이크 시점은 같다
        });
        Assert.Empty(Coach.Consistency([laps[0]], laps[0]));
    }

    [Fact]
    public void Potential_ComparesBestLapWithBestOfEachCorner()
    {
        var best = Rect(85, 40);
        var other = Rect(90, 40);    // 코너마다 더 빠르다

        var gains = Coach.Potential(best, [(1, best), (2, other)]);

        Assert.Equal(4, gains.Count);
        Assert.All(gains, g => { Assert.True(g.GainMs > 0); Assert.Equal(2, g.FromLapId); });
        Assert.All(Coach.Potential(other, [(2, other), (1, best)]), g => Assert.Equal(0, g.GainMs));
    }

    [Fact]
    public void Tracker_RemembersWhereLapBecameInvalid()
    {
        var t = new LapTracker();
        double now = 0;
        void Feed(int laps, int ms, int last, int sector, int lsec, bool valid, float pos) =>
            t.Update(new Sample(AccLayout.StatusLive, "PRACTICE", laps, ms, last, sector, lsec, false, valid, "monza", "car", "p", 3, pos, pos * 1000, 7, 200, 1, 0), now += 0.05);
        Feed(0, 0, AccLayout.InvalidTime, 0, 0, true, 0);
        var records = new List<LapRecord>();
        for (int ms = 0; ms < 108000; ms += 500)
        {
            int sector = ms < 35000 ? 0 : ms < 75000 ? 1 : 2, lsec = sector == 0 ? 0 : sector == 1 ? 35000 : 40000;
            records.AddRange(t.Update(new Sample(AccLayout.StatusLive, "PRACTICE", 0, ms, AccLayout.InvalidTime, sector, lsec, false, ms < 54000,
                "monza", "car", "p", 3, ms / 108000f, ms / 108f, 7, 200, 1, 0), now += 0.05));
        }
        records.AddRange(t.Update(new Sample(AccLayout.StatusLive, "PRACTICE", 1, 50, 108000, 0, 33000, false, true, "monza", "car", "p", 3, 0.0005f, 0, 7, 200, 1, 0), now += 0.05));

        var r = Assert.Single(records);
        Assert.False(r.IsValid);
        Assert.NotNull(r.OffTrack);
        Assert.InRange(r.OffTrack!.Position, 0.49f, 0.51f);         // 절반 지점(54초)에서 무효
        Assert.InRange(r.OffTrack.X, 490, 510);
        Assert.Equal(7, r.OffTrack.Z);
    }

    [Fact]
    public void Store_KeepsOffTrackOnlyForInvalidLaps_AndScreensUseIt()
    {
        var store = new LapStore(Path.Combine(_dir, "laps.db"));
        var now = DateTime.Now;
        long sid = store.CreateSession(now, "monza", "car", "PRACTICE");
        var fast = Rect(90, 40);
        store.InsertLap(new LapRecord(now.AddMinutes(-3), "monza", "car", "PRACTICE", "p", 1, fast.LapTimeMs, null, true, false, fast, 1), sid, true);
        store.InsertLap(new LapRecord(now.AddMinutes(-2), "monza", "car", "PRACTICE", "p", 2, 120000, null, false, false, null, 1, new OffTrack(0.3f, 10, 20)), sid, false);
        store.InsertLap(new LapRecord(now.AddMinutes(-1), "monza", "car", "PRACTICE", "p", 3, 121000, null, true, false, null, 1, new OffTrack(0.4f, 1, 2)), sid, false);
        var slow = Rect(80, 60);
        store.InsertLap(new LapRecord(now, "monza", "car", "PRACTICE", "p", 4, slow.LapTimeMs, null, true, false, slow, 1), sid, true);

        var off = Assert.Single(store.OffTracks("monza", "car"));
        Assert.Equal(0.3f, off.Off.Position, 3);

        // 주행 탭: 방금 랩(랩 4)이 개인 최고(랩 1)보다 어디서 왜 느렸는지
        using var drive = JsonDocument.Parse(WebData.Drive(store, "monza", "car", sid));
        var fb = drive.RootElement.GetProperty("feedback");
        Assert.Equal(4, fb.GetProperty("lap").GetInt32());
        Assert.False(fb.GetProperty("newPb").GetBoolean());
        Assert.Equal(3, fb.GetProperty("items").GetArrayLength());
        Assert.True(fb.GetProperty("items")[0].GetProperty("reasons").GetArrayLength() > 0);

        // 분석 탭: 날짜별 기록, 코너별로 줄일 수 있는 시간, 트랙 이탈 위치
        using var an = JsonDocument.Parse(WebData.Overall(store, "monza", "car"));
        Assert.Equal(1, an.RootElement.GetProperty("days").GetArrayLength());
        Assert.Equal(4, an.RootElement.GetProperty("potential").GetProperty("items").GetArrayLength());
        Assert.Equal(1, an.RootElement.GetProperty("offtrack").GetProperty("points").GetArrayLength());

        // 하루 탭: 날짜를 안 주면 오늘(오늘 달린 랩이 있으니), 그날 이탈 위치와 이론 최고까지
        using var day = JsonDocument.Parse(WebData.Day(store, "monza", "car"));
        var dr = day.RootElement;
        Assert.False(dr.GetProperty("noToday").GetBoolean());
        Assert.True(dr.GetProperty("day").GetProperty("today").GetBoolean());
        Assert.Equal(1, dr.GetProperty("dates").GetArrayLength());
        Assert.Equal(1, dr.GetProperty("offtrack").GetProperty("points").GetArrayLength());
        Assert.Equal(4, dr.GetProperty("potential").GetProperty("items").GetArrayLength());
        // 다른 날을 고르면 그날 것만 (아무것도 없음)
        using var other = JsonDocument.Parse(WebData.Day(store, "monza", "car", "2000-01-01"));
        Assert.Equal(0, other.RootElement.GetProperty("day").GetProperty("all").GetInt32());
        Assert.Equal(0, other.RootElement.GetProperty("offtrack").GetProperty("points").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, other.RootElement.GetProperty("potential").ValueKind);

        // 비교 탭: 느린 랩(B = 랩 4)이 잃은 곳
        var ids = store.LapsWithTrace("monza", "car").OrderBy(l => l.LapNumber).Select(l => l.Id).ToList();
        using var cmp = JsonDocument.Parse(WebData.Compare(store, ids[0], ids[1]));
        Assert.Equal("B", cmp.RootElement.GetProperty("summary").GetProperty("slow").GetString());
        Assert.Equal(3, cmp.RootElement.GetProperty("summary").GetProperty("items").GetArrayLength());

        // 세션 탭: 정상 랩 주행 기록이 2개뿐이라 꾸준함은 비어 있다
        using var ses = JsonDocument.Parse(WebData.SessionDetail(store, sid));
        Assert.Equal(0, ses.RootElement.GetProperty("spread").GetArrayLength());
    }
}
