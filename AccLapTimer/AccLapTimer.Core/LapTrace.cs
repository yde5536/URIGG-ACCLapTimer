using System.Buffers.Binary;

namespace AccLapTimer.Core;

/// <summary>주행 중 한 번 읽은 위치·속도 (원본 샘플).</summary>
public readonly record struct TraceSample(float Position, int TimeMs, float X, float Z, float Speed, float Gas, float Brake);

/// <summary>
/// 한 랩의 주행 기록을 "트랙 위치 기준 같은 간격의 점"으로 다시 맞춘 것.
///
/// 원본 샘플은 시간 간격(폴링 주기)으로 찍혀 랩마다 점의 위치가 다르다. 두 랩을 비교하려면
/// 같은 지점끼리 맞대야 하므로, 진행률(normalizedCarPosition) 0~1을 Points개로 나눈 지점마다
/// 그 지점을 지난 시각·좌표·속도를 보간해서 저장한다. 랩마다 크기가 같아(약 24KB) 저장도 단순하다.
/// </summary>
public sealed class LapTrace
{
    public const int DefaultPoints = 1000;
    private const int Fields = 6; // 시간, x, z, 속도, 스로틀, 브레이크

    public int Points { get; }
    public float[] Time { get; }   // 그 지점을 지난 시각(ms, 랩 시작 기준)
    public float[] X { get; }
    public float[] Z { get; }
    public float[] Speed { get; }
    public float[] Gas { get; }
    public float[] Brake { get; }
    public int LapTimeMs { get; }

    /// <summary>실제로 달린 칸 수. 완주한 랩은 Points와 같고, 다시 시작한 랩은 그 앞까지만 (뒤 칸은 마지막 값, 페달은 0).</summary>
    public int Covered { get; }

    private LapTrace(int points, int lapTimeMs, int covered)
    {
        Points = points; LapTimeMs = lapTimeMs; Covered = covered;
        Time = new float[points]; X = new float[points]; Z = new float[points];
        Speed = new float[points]; Gas = new float[points]; Brake = new float[points];
    }

    /// <summary>위치 p(0~1)를 지난 시각(ms). 실시간 델타(개인 최고 대비) 계산에 쓴다.</summary>
    public float TimeAt(float p)
    {
        if (p <= 0) return 0;
        if (p >= 1) return LapTimeMs;
        float f = p * Points;
        int i = (int)f;
        float next = i + 1 < Points ? Time[i + 1] : LapTimeMs;
        return Time[i] + (next - Time[i]) * (f - i);
    }

    /// <summary>
    /// 원본 샘플로 LapTrace를 만든다. 샘플이 너무 적거나 이상하면 null (그 랩은 비교에서 빠진다).
    /// </summary>
    public static LapTrace? Build(IReadOnlyList<TraceSample> raw, int lapTimeMs, int points = DefaultPoints)
    {
        if (raw.Count < 50 || lapTimeMs <= 0) return null;

        // 결승선 근처에서는 진행률이 0.99 → 0.0으로 넘어가는데, 게임 값이 한두 프레임 늦게 바뀔 수 있다.
        // 랩 앞부분에 남은 0.9대 값과, 랩 끝에 먼저 0으로 넘어간 값을 버린다.
        var list = raw
            .Where(s => !(s.Position > 0.5f && s.TimeMs < lapTimeMs * 0.25))
            .Where(s => !(s.Position < 0.5f && s.TimeMs > lapTimeMs * 0.75))
            .Where(s => s.Position is >= 0 and <= 1 && s.TimeMs >= 0 && s.TimeMs <= lapTimeMs)
            .OrderBy(s => s.TimeMs)
            .ToList();

        // 위치와 시간이 함께 늘어나는 점만 남긴다 (되감기·튐 제거).
        // 앞 점보다 큰 것만 차례로 남기면, 게임이 한 번 엉뚱하게 앞선 위치(예: 0.25 → 0.88)를 보내는 순간
        // 그 뒤 실제 점들이 모두 버려져 기록이 망가진다 (몬차 핫랩 첫 랩에서 실제로 생김).
        // 그래서 가장 많은 점이 남는 증가 순서(최장 증가 부분열)를 고른다: 튄 점 하나만 빠진다.
        var clean = LongestIncreasing(list);
        if (clean.Count < 50) return null;
        // 트랙의 대부분을 덮어야 비교할 의미가 있다
        if (clean[0].Position > 0.05f || clean[^1].Position < 0.95f) return null;

        return Resample(clean, lapTimeMs, points, points);
    }

    /// <summary>
    /// 완주하지 않고 다시 시작한 랩의 주행 기록: 출발선부터 다시 시작하기 직전까지. 샘플이 적거나 출발 부분이 없으면 null.
    /// LapTimeMs에는 그때까지 흐른 시간이 들어간다.
    /// </summary>
    public static LapTrace? BuildPartial(IReadOnlyList<TraceSample> raw, int reachedMs, int points = DefaultPoints)
    {
        // 출발 직후 남은 0.9대 값은 버린다 (10초 만에 트랙 절반을 갈 수는 없다)
        var clean = LongestIncreasing(raw
            .Where(s => s.Position is >= 0 and <= 1 && s.TimeMs >= 0 && s.TimeMs <= reachedMs && !(s.Position > 0.5f && s.TimeMs < 10000))
            .OrderBy(s => s.TimeMs).ToList());
        // 차고로 돌아가면 시간보다 위치가 먼저 출발 자리(트랙 뒤쪽)로 튈 수 있다. 그런 순간 이동부터는 이 랩의 주행이 아니다
        int cut = 1;
        while (cut < clean.Count && !(clean[cut].Position - clean[cut - 1].Position is var d && d > 0.01f && d * MinLapMs > clean[cut].TimeMs - clean[cut - 1].TimeMs)) cut++;
        if (cut < clean.Count) clean.RemoveRange(cut, clean.Count - cut);
        if (clean.Count < 50 || clean[0].Position > 0.05f) return null;
        return Resample(clean, reachedMs, points, Math.Min(points, (int)(clean[^1].Position * points) + 1));
    }

    private const float MinLapMs = 30000;   // 어떤 서킷도 이보다 빨리 한 바퀴를 돌 수 없다 (순간 이동 판정)

    private static LapTrace? Resample(List<TraceSample> clean, int lapTimeMs, int points, int covered)
    {
        var t = new LapTrace(points, lapTimeMs, covered);
        int j = 0;
        for (int i = 0; i < covered; i++)
        {
            float p = (float)i / points;
            while (j < clean.Count - 2 && clean[j + 1].Position < p) j++;
            var a = clean[j];
            var b = clean[Math.Min(j + 1, clean.Count - 1)];
            float span = b.Position - a.Position;
            float k = span > 0 ? Math.Clamp((p - a.Position) / span, 0, 1) : 0;
            // 첫 점 앞(위치 0 ~ 첫 샘플)은 시간 0에서 첫 샘플까지 선형으로 잇는다
            if (p < clean[0].Position)
            {
                float k0 = clean[0].Position > 0 ? p / clean[0].Position : 0;
                t.Time[i] = clean[0].TimeMs * k0;
                (t.X[i], t.Z[i], t.Speed[i], t.Gas[i], t.Brake[i]) = (clean[0].X, clean[0].Z, clean[0].Speed, clean[0].Gas, clean[0].Brake);
                continue;
            }
            // 마지막 샘플 뒤(~ 결승선)는 마지막 샘플에서 (위치 1, 랩타임)까지 선형으로 잇는다
            var last = clean[^1];
            if (p > last.Position)
            {
                float k1 = last.Position < 1 ? (p - last.Position) / (1 - last.Position) : 0;
                t.Time[i] = last.TimeMs + (lapTimeMs - last.TimeMs) * k1;
                (t.X[i], t.Z[i], t.Speed[i], t.Gas[i], t.Brake[i]) = (last.X, last.Z, last.Speed, last.Gas, last.Brake);
                continue;
            }
            t.Time[i] = a.TimeMs + (b.TimeMs - a.TimeMs) * k;
            t.X[i] = a.X + (b.X - a.X) * k;
            t.Z[i] = a.Z + (b.Z - a.Z) * k;
            t.Speed[i] = a.Speed + (b.Speed - a.Speed) * k;
            t.Gas[i] = a.Gas + (b.Gas - a.Gas) * k;
            t.Brake[i] = a.Brake + (b.Brake - a.Brake) * k;
        }
        t.HoldAfterCovered();
        return t.LooksBroken ? null : t;
    }

    /// <summary>달리지 않은 뒤 칸을 채운다: 위치·속도는 마지막 값, 페달은 0 (밟은 것으로 잘못 읽히지 않게).</summary>
    private void HoldAfterCovered()
    {
        for (int i = Covered; i < Points; i++)
            (Time[i], X[i], Z[i], Speed[i]) = (LapTimeMs, X[Covered - 1], Z[Covered - 1], Speed[Covered - 1]);
    }

    /// <summary>시간순 샘플에서 위치·시간이 모두 늘어나는 가장 긴 부분열.</summary>
    private static List<TraceSample> LongestIncreasing(List<TraceSample> list)
    {
        // 같은 시각의 중복 샘플은 첫 것만
        var xs = new List<TraceSample>(list.Count);
        foreach (var s in list) if (xs.Count == 0 || s.TimeMs > xs[^1].TimeMs) xs.Add(s);
        int n = xs.Count;
        var tailIdx = new List<int>();          // 길이 k+1인 증가열의 마지막 점 (위치가 가장 작은 것)
        var prev = new int[n];
        for (int i = 0; i < n; i++)
        {
            float p = xs[i].Position;
            int lo = 0, hi = tailIdx.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (xs[tailIdx[mid]].Position < p) lo = mid + 1; else hi = mid; }
            prev[i] = lo > 0 ? tailIdx[lo - 1] : -1;
            if (lo == tailIdx.Count) tailIdx.Add(i); else tailIdx[lo] = i;
        }
        var result = new List<TraceSample>(tailIdx.Count);
        for (int i = tailIdx.Count > 0 ? tailIdx[^1] : -1; i >= 0; i = prev[i]) result.Add(xs[i]);
        result.Reverse();
        return result;
    }

    /// <summary>
    /// 망가진 기록인지: 이웃한 칸 10개 이상(트랙의 1%)을 사실상 시간 0으로 지나간 구간이 있으면.
    /// 실제 차는 그렇게 빠를 수 없으므로 위치 값이 튀어 중간 점들이 빠진 것이다.
    /// 이런 기록을 기준으로 쓰면 델타가 1초에 1초씩 커지고, 이론 최고가 너무 빠르게 나온다.
    /// </summary>
    public bool LooksBroken
    {
        get
        {
            int run = 0;
            for (int i = 1; i < Covered; i++)
            {
                run = Time[i] - Time[i - 1] < 5 ? run + 1 : 0;
                if (run >= 10) return true;
            }
            return false;
        }
    }

    /// <summary>DB 저장용 바이트 (float 6개 × 달린 칸 수, 리틀 엔디언).</summary>
    public byte[] Serialize()
    {
        var bytes = new byte[Covered * Fields * 4 + 4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, LapTimeMs);
        var arrays = new[] { Time, X, Z, Speed, Gas, Brake };
        int off = 4;
        foreach (var arr in arrays)
            foreach (var v in arr.AsSpan(0, Covered)) { BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(off), v); off += 4; }
        return bytes;
    }

    public static LapTrace Deserialize(byte[] bytes, int points, int? covered = null)
    {
        var t = new LapTrace(points, BinaryPrimitives.ReadInt32LittleEndian(bytes), covered ?? points);
        var arrays = new[] { t.Time, t.X, t.Z, t.Speed, t.Gas, t.Brake };
        int off = 4;
        foreach (var arr in arrays)
            for (int i = 0; i < t.Covered; i++) { arr[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(off)); off += 4; }
        t.HoldAfterCovered();
        return t;
    }
}
