using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AccLapTimer.Core;

public sealed record LapRow(
    long Id, long? SessionId, DateTime RecordedAt, string Track, string Car, string SessionType,
    int LapNumber, int LapTimeMs, int? S1, int? S2, int? S3, bool IsValid, bool IsPit, bool HasTrace)
{
    /// <summary>비교·통계에 쓰는 "정상 랩": 유효하고 피트를 거치지 않은 랩.</summary>
    public bool IsClean => IsValid && !IsPit;
    public int?[] Sectors => [S1, S2, S3];
}

/// <summary>완주하지 않고 다시 시작한 랩 (랩 시간 없음). Valid = 트랙을 벗어나지 않았는지.</summary>
public sealed record AbortRow(long Id, long SessionId, DateTime RecordedAt, int LapNumber, int ReachedMs, OffTrack? Off, string SessionType, bool Valid = false);

public sealed record SessionRow(
    long Id, DateTime StartedAt, string Track, string Car, string SessionType,
    int Laps, int ValidLaps, int? BestMs, double? MeanMs, DateTime LastAt);

/// <summary>
/// SQLite 저장소. 파이썬 버전과 같은 laps 표를 그대로 쓰므로 그때 쌓인 기록도 이어서 쓸 수 있다.
/// 세션 탭을 위해 sessions 표와 laps.session_id를, 트랙 도미넌스를 위해 lap_traces 표를 더했다.
/// 연결은 호출마다 새로 연다: 기록 스레드와 화면 스레드가 동시에 써도 안전하게 하려고
/// (Microsoft.Data.Sqlite는 연결을 풀에 재사용하므로 비용은 거의 없다).
/// </summary>
public sealed class LapStore
{
    public string Path { get; }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS laps (
            id           INTEGER PRIMARY KEY AUTOINCREMENT,
            recorded_at  TEXT    NOT NULL,
            track        TEXT    NOT NULL,
            car_model    TEXT    NOT NULL,
            session_type TEXT,
            player       TEXT,
            lap_number   INTEGER,
            lap_time_ms  INTEGER NOT NULL,
            sector1_ms   INTEGER,
            sector2_ms   INTEGER,
            sector3_ms   INTEGER,
            is_valid     INTEGER NOT NULL,
            is_pit_lap   INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_laps_track_car ON laps(track, car_model);
        CREATE TABLE IF NOT EXISTS sessions (
            id           INTEGER PRIMARY KEY AUTOINCREMENT,
            started_at   TEXT NOT NULL,
            track        TEXT NOT NULL,
            car_model    TEXT NOT NULL,
            session_type TEXT
        );
        CREATE TABLE IF NOT EXISTS lap_traces (
            lap_id INTEGER PRIMARY KEY,
            points INTEGER NOT NULL,
            data   BLOB    NOT NULL
        );
        CREATE TABLE IF NOT EXISTS targets (
            track     TEXT    NOT NULL,
            car_model TEXT    NOT NULL,
            ms        INTEGER NOT NULL,
            PRIMARY KEY (track, car_model)
        );
        CREATE TABLE IF NOT EXISTS session_notes (
            session_id INTEGER PRIMARY KEY,
            note       TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS lap_aborts (
            id           INTEGER PRIMARY KEY AUTOINCREMENT,
            session_id   INTEGER NOT NULL,
            recorded_at  TEXT    NOT NULL,
            track        TEXT    NOT NULL,
            car_model    TEXT    NOT NULL,
            lap_number   INTEGER,
            reached_ms   INTEGER NOT NULL,
            pos          REAL,
            x            REAL,
            z            REAL
        );
        CREATE INDEX IF NOT EXISTS idx_aborts_track_car ON lap_aborts(track, car_model);
        CREATE TABLE IF NOT EXISTS lap_abort_traces (
            abort_id INTEGER PRIMARY KEY,
            points   INTEGER NOT NULL,
            covered  INTEGER NOT NULL,
            data     BLOB    NOT NULL
        );
        CREATE TABLE IF NOT EXISTS content_names (
            id   TEXT PRIMARY KEY,
            name TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS lap_offtrack (
            lap_id INTEGER PRIMARY KEY,
            pos    REAL NOT NULL,
            x      REAL NOT NULL,
            z      REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS lap_conditions (
            lap_id    INTEGER PRIMARY KEY,
            air       REAL,
            road      REAL,
            grip      INTEGER,
            tyre      TEXT,
            fuel      REAL,
            fuel_used REAL,
            psi_fl    REAL, psi_fr REAL, psi_rl REAL, psi_rr REAL,
            temp_fl   REAL, temp_fr REAL, temp_rl REAL, temp_rr REAL
        );
        """;

    // 무효 랩이나 피트 랩은 느리거나(피트) 비정상적으로 빠를 수 있어(코너 컷) 기록 비교에서 뺀다.
    private const string Clean = "is_valid = 1 AND is_pit_lap = 0";

    private const string LapColumns = """
        l.id, l.session_id, l.recorded_at, l.track, l.car_model, l.session_type, l.lap_number, l.lap_time_ms,
        l.sector1_ms, l.sector2_ms, l.sector3_ms, l.is_valid, l.is_pit_lap,
        EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id = l.id)
        """;

    public LapStore(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        // 아직 없는 폴더를 지정해도 실패하지 않도록 폴더를 먼저 만든다.
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        using var c = Open();
        Exec(c, Schema);
        Migrate(c);
        SetAsideBrokenTraces(c);
    }

    /// <summary>
    /// 예전 버전이 위치 값이 튄 랩에서 망가진 주행 기록을 저장한 적이 있다 (LapTrace.LooksBroken).
    /// 한 번만 훑어서 그런 기록을 lap_traces_broken 표로 옮긴다: 지우지 않고 남겨 두되 델타·비교·이론 최고에는 쓰지 않는다.
    /// </summary>
    private static void SetAsideBrokenTraces(SqliteConnection c)
    {
        long version;
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "PRAGMA user_version"; version = (long)cmd.ExecuteScalar()!; }
        if (version >= 1) return;
        var broken = new List<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT lap_id, points, data FROM lap_traces";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (LapTrace.Deserialize((byte[])r[2], r.GetInt32(1)).LooksBroken) broken.Add(r.GetInt64(0));
        }
        using var tx = c.BeginTransaction();
        Exec(c, "CREATE TABLE IF NOT EXISTS lap_traces_broken (lap_id INTEGER PRIMARY KEY, points INTEGER NOT NULL, data BLOB NOT NULL)");
        foreach (var id in broken)
        {
            Exec(c, "INSERT OR REPLACE INTO lap_traces_broken SELECT lap_id, points, data FROM lap_traces WHERE lap_id=$id", ("$id", id));
            Exec(c, "DELETE FROM lap_traces WHERE lap_id=$id", ("$id", id));
        }
        Exec(c, "PRAGMA user_version = 1");
        tx.Commit();
    }

    private readonly bool _readOnly;

    private LapStore(string path, bool readOnly) { Path = System.IO.Path.GetFullPath(path); _readOnly = readOnly; }

    /// <summary>
    /// 읽기만 하는 저장소 (클로드 연결용). 표를 만들거나 고치지 않고, 쓰려고 하면 SQLite가 거절한다.
    /// 연결을 쥐고 있지 않는다: 쥐고 있으면 앱에서 기록 파일을 다른 곳으로 옮길 수 없다.
    /// </summary>
    public static LapStore OpenReadOnly(string path) =>
        File.Exists(path) ? new LapStore(path, true) : throw new FileNotFoundException("기록 파일이 없습니다.", path);

    private SqliteConnection Open()
    {
        var c = new SqliteConnection((_readOnly
            ? new SqliteConnectionStringBuilder { DataSource = Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }
            : new SqliteConnectionStringBuilder { DataSource = Path }).ToString());
        c.Open();
        return c;
    }

    private static void Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 파이썬 버전 DB에는 session_id가 없다. 컬럼을 더하고, 세션이 없는 예전 랩은
    /// 같은 서킷·차량·세션 종류로 30분 안에 이어진 랩끼리 한 세션으로 묶는다.
    /// </summary>
    private static void Migrate(SqliteConnection c)
    {
        bool has = false;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(laps)";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (r.GetString(1) == "session_id") has = true;
        }
        if (!has)
        {
            Exec(c, "ALTER TABLE laps ADD COLUMN session_id INTEGER");
            Exec(c, "CREATE INDEX IF NOT EXISTS idx_laps_session ON laps(session_id)");
        }

        // 1.12 전에는 무효가 된 랩만 남겼다
        bool abortValid = false;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(lap_aborts)";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (r.GetString(1) == "is_valid") abortValid = true;
        }
        if (!abortValid)
        {
            Exec(c, "ALTER TABLE lap_aborts ADD COLUMN is_valid INTEGER NOT NULL DEFAULT 0");
        }

        var orphans = new List<(long id, DateTime at, string track, string car, string type)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, recorded_at, track, car_model, IFNULL(session_type,'') FROM laps WHERE session_id IS NULL ORDER BY recorded_at, id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) orphans.Add((r.GetInt64(0), ParseTime(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4)));
        }
        if (orphans.Count == 0) return;

        using var tx = c.BeginTransaction();
        long sid = 0;
        (DateTime at, string track, string car, string type)? prev = null;
        foreach (var o in orphans)
        {
            if (prev == null || prev.Value.track != o.track || prev.Value.car != o.car || prev.Value.type != o.type
                || (o.at - prev.Value.at).TotalMinutes > 30)
                sid = InsertSession(c, o.at, o.track, o.car, o.type);
            Exec(c, "UPDATE laps SET session_id=$s WHERE id=$id", ("$s", sid), ("$id", o.id));
            prev = (o.at, o.track, o.car, o.type);
        }
        tx.Commit();
    }

    private static long InsertSession(SqliteConnection c, DateTime at, string track, string car, string type)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO sessions (started_at, track, car_model, session_type) VALUES ($a,$t,$c,$s); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$a", FormatTime(at));
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$c", car);
        cmd.Parameters.AddWithValue("$s", type);
        return (long)cmd.ExecuteScalar()!;
    }

    public long CreateSession(DateTime startedAt, string track, string car, string sessionType)
    {
        using var c = Open();
        return InsertSession(c, startedAt, track, car, sessionType);
    }

    /// <summary>랩 하나를 저장한다. 랩마다 바로 커밋해서 갑자기 꺼져도 기록이 남게 한다.</summary>
    public long InsertLap(LapRecord r, long sessionId, bool saveTrace, LapConditions? cond = null)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        long id;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO laps (recorded_at, track, car_model, session_type, player, lap_number, lap_time_ms,
                                  sector1_ms, sector2_ms, sector3_ms, is_valid, is_pit_lap, session_id)
                VALUES ($at,$tr,$car,$ses,$pl,$n,$t,$s1,$s2,$s3,$v,$p,$sid); SELECT last_insert_rowid();
                """;
            int?[] s = [r.SectorsMs?.ElementAtOrDefault(0), r.SectorsMs?.ElementAtOrDefault(1), r.SectorsMs?.ElementAtOrDefault(2)];
            // ACC 서킷은 섹터가 3개라 컬럼 3개로 충분하다. 섹터 수가 다른 서킷(AC1 일부)은 섹터를 남기지 않는다.
            if (r.SectorsMs == null || r.SectorsMs.Length != 3) s = [null, null, null];
            cmd.Parameters.AddWithValue("$at", FormatTime(r.RecordedAt));
            cmd.Parameters.AddWithValue("$tr", r.Track);
            cmd.Parameters.AddWithValue("$car", r.Car);
            cmd.Parameters.AddWithValue("$ses", r.Session);
            cmd.Parameters.AddWithValue("$pl", r.Player);
            cmd.Parameters.AddWithValue("$n", r.LapNumber);
            cmd.Parameters.AddWithValue("$t", r.LapTimeMs);
            cmd.Parameters.AddWithValue("$s1", (object?)s[0] ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s2", (object?)s[1] ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s3", (object?)s[2] ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$v", r.IsValid ? 1 : 0);
            cmd.Parameters.AddWithValue("$p", r.IsPitLap ? 1 : 0);
            cmd.Parameters.AddWithValue("$sid", sessionId);
            id = (long)cmd.ExecuteScalar()!;
        }
        if (saveTrace && r.Trace != null && !r.Trace.LooksBroken)
            Exec(c, "INSERT INTO lap_traces (lap_id, points, data) VALUES ($id,$n,$d)",
                ("$id", id), ("$n", r.Trace.Points), ("$d", r.Trace.Serialize()));
        if (r.OffTrack is { } o && !r.IsValid)
            Exec(c, "INSERT INTO lap_offtrack (lap_id, pos, x, z) VALUES ($id,$p,$x,$z)",
                ("$id", id), ("$p", (double)o.Position), ("$x", (double)o.X), ("$z", (double)o.Z));
        if (cond is { } k)
        {
            object? V(float? v) => v is float f ? Math.Round((double)f, 2) : null;
            object? At(float[]? a, int i) => a == null ? null : V(a[i]);
            Exec(c, "INSERT INTO lap_conditions VALUES ($id,$air,$road,$grip,$tyre,$fuel,$used,$p0,$p1,$p2,$p3,$t0,$t1,$t2,$t3)",
                ("$id", id), ("$air", V(k.Air)), ("$road", V(k.Road)), ("$grip", k.Grip), ("$tyre", k.Tyre), ("$fuel", V(k.Fuel)), ("$used", V(k.FuelUsed)),
                ("$p0", At(k.Psi, 0)), ("$p1", At(k.Psi, 1)), ("$p2", At(k.Psi, 2)), ("$p3", At(k.Psi, 3)),
                ("$t0", At(k.TyreTemp, 0)), ("$t1", At(k.TyreTemp, 1)), ("$t2", At(k.TyreTemp, 2)), ("$t3", At(k.TyreTemp, 3)));
        }
        tx.Commit();
        return id;
    }

    /// <summary>AC1 차·서킷의 보이는 이름 (게임 폴더에서 읽어 둔 것).</summary>
    public List<(string Id, string Name)> ContentNames()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name FROM content_names";
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    }

    public void SetContentName(string id, string name)
    {
        using var c = Open();
        Exec(c, "INSERT OR REPLACE INTO content_names (id, name) VALUES ($i,$n)", ("$i", id), ("$n", name));
    }

    /// <summary>랩들의 주행 조건 (랩 id → 조건). 조건을 저장하기 전(1.13.0 전)의 랩은 빠진다.</summary>
    public Dictionary<long, LapConditions> Conditions(IEnumerable<long> lapIds)
    {
        var map = new Dictionary<long, LapConditions>();
        var ids = string.Join(",", lapIds.Distinct());
        if (ids.Length == 0) return map;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT * FROM lap_conditions WHERE lap_id IN ({ids})";
        using var r = cmd.ExecuteReader();
        float? F(int i) => r.IsDBNull(i) ? null : (float)r.GetDouble(i);
        float[]? F4(int i) => r.IsDBNull(i) ? null : [F(i)!.Value, F(i + 1)!.Value, F(i + 2)!.Value, F(i + 3)!.Value];
        while (r.Read())
            map[r.GetInt64(0)] = new LapConditions(F(1), F(2), r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? "" : r.GetString(4), F(5), F(6), F4(7), F4(11));
        return map;
    }

    /// <summary>연료 계산의 바탕: 최근 10랩의 랩당 연료와 랩타임의 가운데 값 (피트 랩은 빼고, 없으면 null).</summary>
    public (float? PerLap, int? LapMs) FuelBase(string track, string car)
    {
        List<float> Q(string sql)
        {
            var list = new List<float>();
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$t", track); cmd.Parameters.AddWithValue("$c", car); cmd.Parameters.AddWithValue("$min", FuelPlan.MinPerLap);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetFloat(0));
            return list;
        }
        var used = Q("SELECT k.fuel_used FROM laps l JOIN lap_conditions k ON k.lap_id=l.id WHERE l.track=$t AND l.car_model=$c AND l.is_pit_lap=0 AND k.fuel_used>=$min ORDER BY l.id DESC LIMIT 10");
        var ms = Q("SELECT lap_time_ms FROM laps WHERE track=$t AND car_model=$c AND is_pit_lap=0 AND is_valid=1 AND $min>0 ORDER BY id DESC LIMIT 10");
        return (used.Count > 0 ? FuelMeter.Median(used) : null, ms.Count > 0 ? (int)FuelMeter.Median(ms) : null);
    }

    /// <summary>완주하지 않고 다시 시작한 랩 하나를 남긴다 (랩 시간 없음).</summary>
    public long InsertAbort(AbortedLap a, long sessionId, bool saveTrace = true)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO lap_aborts (session_id, recorded_at, track, car_model, lap_number, reached_ms, pos, x, z, is_valid)
            VALUES ($sid,$at,$tr,$car,$n,$ms,$p,$x,$z,$v); SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$at", FormatTime(a.RecordedAt));
        cmd.Parameters.AddWithValue("$tr", a.Track);
        cmd.Parameters.AddWithValue("$car", a.Car);
        cmd.Parameters.AddWithValue("$n", a.LapNumber);
        cmd.Parameters.AddWithValue("$ms", a.ReachedMs);
        cmd.Parameters.AddWithValue("$v", a.IsValid ? 1 : 0);
        cmd.Parameters.AddWithValue("$p", a.OffTrack is { } o1 ? (object)(double)o1.Position : DBNull.Value);
        cmd.Parameters.AddWithValue("$x", a.OffTrack is { } o2 ? (object)(double)o2.X : DBNull.Value);
        cmd.Parameters.AddWithValue("$z", a.OffTrack is { } o3 ? (object)(double)o3.Z : DBNull.Value);
        long id = (long)cmd.ExecuteScalar()!;
        if (saveTrace && a.Trace is { } t)
            Exec(c, "INSERT INTO lap_abort_traces (abort_id, points, covered, data) VALUES ($id,$n,$k,$d)",
                ("$id", id), ("$n", t.Points), ("$k", t.Covered), ("$d", t.Serialize()));
        tx.Commit();
        return id;
    }

    /// <summary>다시 시작한 랩의 주행 기록 (출발선부터 다시 시작하기 직전까지). 1.14.0 전의 랩은 없다.</summary>
    public LapTrace? LoadAbortTrace(long abortId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT points, covered, data FROM lap_abort_traces WHERE abort_id=$id";
        cmd.Parameters.AddWithValue("$id", abortId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? LapTrace.Deserialize((byte[])r[2], r.GetInt32(0), r.GetInt32(1)) : null;
    }

    /// <summary>이 서킷·차량에서 완주하지 않고 다시 시작한 랩들 (오래된 것부터).</summary>
    public List<AbortRow> Aborts(string track, string car)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.id, a.session_id, a.recorded_at, a.lap_number, a.reached_ms, a.pos, a.x, a.z, IFNULL(s.session_type,''), a.is_valid
            FROM lap_aborts a LEFT JOIN sessions s ON s.id = a.session_id
            WHERE a.track=$t AND a.car_model=$c ORDER BY a.recorded_at, a.id
            """;
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$c", car);
        using var r = cmd.ExecuteReader();
        var list = new List<AbortRow>();
        while (r.Read())
            list.Add(new AbortRow(r.GetInt64(0), r.GetInt64(1), ParseTime(r.GetString(2)), r.IsDBNull(3) ? 0 : r.GetInt32(3), r.GetInt32(4),
                r.IsDBNull(5) ? null : new OffTrack((float)r.GetDouble(5), (float)r.GetDouble(6), (float)r.GetDouble(7)), r.GetString(8), r.GetInt32(9) != 0));
        return list;
    }

    /// <summary>이 서킷·차량의 개인 최고 (정상 랩 중).</summary>
    public LapRow? BestLap(string track, string car) =>
        QueryLaps($"WHERE l.track=$t AND l.car_model=$c AND {Clean} ORDER BY l.lap_time_ms, l.id LIMIT 1",
            ("$t", track), ("$c", car)).FirstOrDefault();

    /// <summary>주행 기록이 있는 개인 최고 (실시간 델타 계산용).</summary>
    public LapRow? BestLapWithTrace(string track, string car) =>
        QueryLaps($"WHERE l.track=$t AND l.car_model=$c AND {Clean} AND EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id=l.id) ORDER BY l.lap_time_ms LIMIT 1",
            ("$t", track), ("$c", car)).FirstOrDefault();

    /// <summary>이 서킷·차량에서 랩이 무효가 된 위치들 (기록된 것만, 오래된 것부터).</summary>
    public List<(long LapId, DateTime At, OffTrack Off)> OffTracks(string track, string car)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT o.lap_id, l.recorded_at, o.pos, o.x, o.z FROM lap_offtrack o JOIN laps l ON l.id = o.lap_id
            WHERE l.track=$t AND l.car_model=$c ORDER BY l.recorded_at
            """;
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$c", car);
        using var r = cmd.ExecuteReader();
        var list = new List<(long, DateTime, OffTrack)>();
        while (r.Read())
            list.Add((r.GetInt64(0), ParseTime(r.GetString(1)), new OffTrack((float)r.GetDouble(2), (float)r.GetDouble(3), (float)r.GetDouble(4))));
        return list;
    }

    /// <summary>랩 하나.</summary>
    public LapRow? Lap(long id) => QueryLaps("WHERE l.id=$id", ("$id", id)).FirstOrDefault();

    /// <summary>이 서킷에서 주행 기록이 있는 가장 빠른 랩 (차량 무관, 대시보드 지도용).</summary>
    public LapRow? BestLapWithTraceOnTrack(string track) =>
        QueryLaps($"WHERE l.track=$t AND {Clean} AND EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id=l.id) ORDER BY l.lap_time_ms LIMIT 1",
            ("$t", track)).FirstOrDefault();

    /// <summary>
    /// 미니 섹터 기준 이론 최고 (주행 기록이 있는 랩으로). 주행 기록 없는 랩이 섹터 최고를 가진 경우도 있으므로
    /// 섹터 기준 이론 최고보다 느리게 나오면 섹터 기준을 쓴다. Mini = 미니 섹터 기준으로 계산했는지.
    /// </summary>
    public (int? Ms, bool Mini) Ideal(IReadOnlyCollection<LapRow> used, int? sectorIdeal)
    {
        var traces = used.Where(l => l.HasTrace).Select(l => LoadTrace(l.Id)).OfType<LapTrace>().ToList();
        int? mini = Stats.MiniSectorIdeal(traces);
        if (mini is int m && (sectorIdeal is not int s || m <= s)) return (m, true);
        return (sectorIdeal, false);
    }

    public LapTrace? LoadTrace(long lapId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT points, data FROM lap_traces WHERE lap_id=$id";
        cmd.Parameters.AddWithValue("$id", lapId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? LapTrace.Deserialize((byte[])r[1], r.GetInt32(0)) : null;
    }

    /// <summary>기록이 있는 (서킷, 차량) 조합.</summary>
    public List<(string Track, string Car)> Combos()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        // 다시 시작한 랩만 있는 조합도 넣는다 (완주한 랩 없이 끝난 날도 하루 탭에서 볼 수 있게)
        cmd.CommandText = """
            SELECT track, car_model, MAX(m) m FROM (
                SELECT track, car_model, MAX(recorded_at) m FROM laps GROUP BY track, car_model
                UNION ALL SELECT track, car_model, MAX(recorded_at) m FROM lap_aborts GROUP BY track, car_model)
            GROUP BY track, car_model ORDER BY m DESC
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    }

    /// <summary>서킷·차량의 랩 (오래된 것부터).</summary>
    public List<LapRow> Laps(string track, string car, bool includeInvalid) =>
        QueryLaps($"WHERE l.track=$t AND l.car_model=$c {(includeInvalid ? "" : "AND " + Clean)} ORDER BY l.recorded_at, l.id",
            ("$t", track), ("$c", car));

    public List<LapRow> SessionLaps(long sessionId) =>
        QueryLaps("WHERE l.session_id=$s ORDER BY l.lap_number DESC, l.id DESC", ("$s", sessionId));   // 최근 랩이 먼저 (표 맨 위)

    public List<LapRow> LapsWithTrace(string track, string car) =>
        QueryLaps("WHERE l.track=$t AND l.car_model=$c AND EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id=l.id) ORDER BY l.recorded_at DESC, l.id DESC",
            ("$t", track), ("$c", car));

    public List<SessionRow> Sessions(string? track, string? car)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT s.id, s.started_at, s.track, s.car_model, IFNULL(s.session_type,''),
                   COUNT(l.id), SUM(CASE WHEN {Clean} THEN 1 ELSE 0 END),
                   MIN(CASE WHEN {Clean} THEN l.lap_time_ms END),
                   AVG(CASE WHEN {Clean} THEN l.lap_time_ms END),
                   IFNULL(MAX(l.recorded_at), s.started_at)
            FROM sessions s LEFT JOIN laps l ON l.session_id = s.id
            WHERE ($t IS NULL OR s.track=$t) AND ($c IS NULL OR s.car_model=$c)
            GROUP BY s.id
            HAVING COUNT(l.id) > 0 OR EXISTS(SELECT 1 FROM lap_aborts a WHERE a.session_id = s.id)
            ORDER BY s.started_at DESC, s.id DESC
            """;
        cmd.Parameters.AddWithValue("$t", (object?)track ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$c", (object?)car ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<SessionRow>();
        while (r.Read())
            list.Add(new SessionRow(r.GetInt64(0), ParseTime(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetInt32(5), r.IsDBNull(6) ? 0 : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetInt32(7),
                r.IsDBNull(8) ? null : r.GetDouble(8), ParseTime(r.GetString(9))));
        return list;
    }

    public bool SessionExists(long sessionId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sessions WHERE id=$s";
        cmd.Parameters.AddWithValue("$s", sessionId);
        return cmd.ExecuteScalar() != null;
    }

    /// <summary>서킷·차량의 목표 랩타임 (ms). 정하지 않았으면 null.</summary>
    public int? Target(string track, string car)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ms FROM targets WHERE track=$t AND car_model=$c";
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$c", car);
        return cmd.ExecuteScalar() is long v ? (int)v : null;
    }

    /// <summary>정해 둔 목표 랩타임 전부.</summary>
    public List<(string Track, string Car, int Ms)> Targets()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT track, car_model, ms FROM targets";
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string, int)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1), r.GetInt32(2)));
        return list;
    }

    /// <summary>서킷·차량 조합마다 달린 랩 수(아웃·인 랩 제외), 최고(정상 랩), 마지막으로 달린 때.</summary>
    public List<(string Track, string Car, int Laps, int? BestMs, DateTime LastAt)> ComboStats()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT track, car_model, SUM(CASE WHEN is_pit_lap = 0 THEN 1 ELSE 0 END), MIN(CASE WHEN {Clean} THEN lap_time_ms END), MAX(recorded_at)
            FROM laps GROUP BY track, car_model
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string, int, int?, DateTime)>();
        while (r.Read())
            list.Add((r.GetString(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt32(3), ParseTime(r.GetString(4))));
        return list;
    }

    /// <summary>목표 랩타임을 정한다. ms가 null이면 지운다.</summary>
    public void SetTarget(string track, string car, int? ms)
    {
        using var c = Open();
        if (ms is int v) Exec(c, "INSERT OR REPLACE INTO targets (track, car_model, ms) VALUES ($t,$c,$m)", ("$t", track), ("$c", car), ("$m", v));
        else Exec(c, "DELETE FROM targets WHERE track=$t AND car_model=$c", ("$t", track), ("$c", car));
    }

    /// <summary>세션 메모 (세션 id → 메모).</summary>
    public Dictionary<long, string> Notes(IEnumerable<long> sessionIds)
    {
        var ids = sessionIds.Distinct().ToList();
        var map = new Dictionary<long, string>();
        if (ids.Count == 0) return map;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT session_id, note FROM session_notes WHERE session_id IN ({string.Join(",", ids)})";
        using var r = cmd.ExecuteReader();
        while (r.Read()) map[r.GetInt64(0)] = r.GetString(1);
        return map;
    }

    /// <summary>세션 메모를 쓴다. 빈 글이면 지운다.</summary>
    public void SetNote(long sessionId, string? note)
    {
        using var c = Open();
        note = note?.Trim();
        if (string.IsNullOrEmpty(note)) Exec(c, "DELETE FROM session_notes WHERE session_id=$s", ("$s", sessionId));
        else Exec(c, "INSERT OR REPLACE INTO session_notes (session_id, note) VALUES ($s,$n)", ("$s", sessionId), ("$n", note));
    }

    /// <summary>이 시각 뒤에 기록된 모든 랩 (오래된 것부터).</summary>
    public List<LapRow> LapsSince(DateTime from) =>
        QueryLaps("WHERE l.recorded_at >= $a ORDER BY l.recorded_at, l.id", ("$a", FormatTime(from)));

    /// <summary>이 시각 전에 기록된 랩이 있는지.</summary>
    public bool LapsBefore(DateTime t)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM laps WHERE recorded_at < $a LIMIT 1";
        cmd.Parameters.AddWithValue("$a", FormatTime(t));
        return cmd.ExecuteScalar() != null;
    }

    /// <summary>주행 기록이 있는 랩 중 가장 최근 랩의 서킷·차량 (없으면 null).</summary>
    public (string Track, string Car)? LatestTracedCombo()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT l.track, l.car_model FROM laps l WHERE EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id=l.id)
            ORDER BY l.recorded_at DESC, l.id DESC LIMIT 1
            """;
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1)) : null;
    }

    /// <summary>서킷에서 주행 기록이 있는 모든 차의 랩 (최근 순). 비교 탭에서 다른 차 랩과 비교할 때.</summary>
    public List<LapRow> LapsWithTraceOnTrack(string track) =>
        QueryLaps("WHERE l.track=$t AND EXISTS(SELECT 1 FROM lap_traces t WHERE t.lap_id=l.id) ORDER BY l.recorded_at DESC, l.id DESC", ("$t", track));

    /// <summary>세션과 그 랩·주행 기록을 모두 지운다.</summary>
    public void DeleteSession(long sessionId)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        Exec(c, "DELETE FROM lap_traces WHERE lap_id IN (SELECT id FROM laps WHERE session_id=$s)", ("$s", sessionId));
        Exec(c, "DELETE FROM lap_traces_broken WHERE lap_id IN (SELECT id FROM laps WHERE session_id=$s)", ("$s", sessionId));
        Exec(c, "DELETE FROM lap_offtrack WHERE lap_id IN (SELECT id FROM laps WHERE session_id=$s)", ("$s", sessionId));
        Exec(c, "DELETE FROM lap_conditions WHERE lap_id IN (SELECT id FROM laps WHERE session_id=$s)", ("$s", sessionId));
        Exec(c, "DELETE FROM laps WHERE session_id=$s", ("$s", sessionId));
        Exec(c, "DELETE FROM lap_abort_traces WHERE abort_id IN (SELECT id FROM lap_aborts WHERE session_id=$s)", ("$s", sessionId));
        Exec(c, "DELETE FROM lap_aborts WHERE session_id=$s", ("$s", sessionId));
        Exec(c, "DELETE FROM sessions WHERE id=$s", ("$s", sessionId));
        Exec(c, "DELETE FROM session_notes WHERE session_id=$s", ("$s", sessionId));
        tx.Commit();
    }

    private List<LapRow> QueryLaps(string tail, params (string, object?)[] args)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {LapColumns} FROM laps l {tail}";
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<LapRow>();
        while (r.Read())
            list.Add(new LapRow(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), ParseTime(r.GetString(2)),
                r.GetString(3), r.GetString(4), r.IsDBNull(5) ? "" : r.GetString(5), r.IsDBNull(6) ? 0 : r.GetInt32(6),
                r.GetInt32(7), r.IsDBNull(8) ? null : r.GetInt32(8), r.IsDBNull(9) ? null : r.GetInt32(9),
                r.IsDBNull(10) ? null : r.GetInt32(10), r.GetInt32(11) == 1, r.GetInt32(12) == 1, r.GetInt64(13) == 1));
        return list;
    }

    // 파이썬 버전과 같은 형식(로컬 시각, ISO 8601 초 단위)
    private static string FormatTime(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    private static DateTime ParseTime(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>DB 파일을 옮기기 전에 열린 연결을 모두 닫는다.</summary>
    public static void ReleaseFiles() => SqliteConnection.ClearAllPools();
}
