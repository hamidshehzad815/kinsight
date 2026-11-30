using Kinsight.Core;
using Microsoft.Data.Sqlite;

namespace Kinsight.Service;

internal sealed class Database : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly Lock _lock = new();

    public Database()
    {
        SecureFolder.Ensure();
        _conn = new SqliteConnection($"Data Source={AppPaths.DatabasePath}");
        _conn.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS segments (
                id INTEGER PRIMARY KEY,
                ts_start INTEGER NOT NULL,
                ts_end INTEGER NOT NULL,
                usr TEXT NOT NULL,
                process TEXT NOT NULL,
                app TEXT NOT NULL,
                title TEXT NOT NULL,
                url TEXT,
                domain TEXT,
                browser TEXT,
                incognito INTEGER NOT NULL DEFAULT 0,
                idle INTEGER NOT NULL DEFAULT 0,
                cont INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_segments_start ON segments(ts_start);
            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY,
                ts INTEGER NOT NULL,
                usr TEXT NOT NULL,
                kind TEXT NOT NULL,
                detail TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_events_ts ON events(ts);
            CREATE TABLE IF NOT EXISTS icons (
                key TEXT PRIMARY KEY,
                mime TEXT,
                data BLOB,
                updated INTEGER NOT NULL
            );
            """);
    }

    public Dictionary<string, (string? Mime, byte[]? Data, long Updated)> GetIcons(IReadOnlyCollection<string> keys)
    {
        var result = new Dictionary<string, (string?, byte[]?, long)>();
        if (keys.Count == 0) return result;
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            var names = new List<string>();
            var i = 0;
            foreach (var key in keys)
            {
                var name = "$k" + i++;
                names.Add(name);
                cmd.Parameters.AddWithValue(name, key);
            }
            cmd.CommandText = $"SELECT key, mime, data, updated FROM icons WHERE key IN ({string.Join(",", names)})";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result[r.GetString(0)] = (
                    r.IsDBNull(1) ? null : r.GetString(1),
                    r.IsDBNull(2) ? null : (byte[])r.GetValue(2),
                    r.GetInt64(3));
            }
        }
        return result;
    }

    /// <summary>Saves an icon. A null image records "no icon found" so it isn't looked up again too soon.</summary>
    public void SaveIcon(string key, string? mime, byte[]? data)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO icons (key, mime, data, updated) VALUES ($k, $m, $d, $u)";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$m", (object?)mime ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$d", (object?)data ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    private void Execute(string sql)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    public void InsertSegments(IReadOnlyList<ActivitySegment> segments)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO segments (ts_start, ts_end, usr, process, app, title, url, domain, browser, incognito, idle, cont)
                VALUES ($s, $e, $u, $p, $a, $t, $url, $d, $b, $i, $idle, $c)
                """;
            var p = new Dictionary<string, SqliteParameter>();
            foreach (var name in new[] { "$s", "$e", "$u", "$p", "$a", "$t", "$url", "$d", "$b", "$i", "$idle", "$c" })
                p[name] = cmd.Parameters.Add(new SqliteParameter { ParameterName = name });

            foreach (var s in segments)
            {
                p["$s"].Value = s.Start;
                p["$e"].Value = s.End;
                p["$u"].Value = s.User;
                p["$p"].Value = s.Process;
                p["$a"].Value = s.App;
                p["$t"].Value = s.Title;
                p["$url"].Value = (object?)s.Url ?? DBNull.Value;
                p["$d"].Value = (object?)s.Domain ?? DBNull.Value;
                p["$b"].Value = (object?)s.Browser ?? DBNull.Value;
                p["$i"].Value = s.Incognito ? 1 : 0;
                p["$idle"].Value = s.Idle ? 1 : 0;
                p["$c"].Value = s.Continued ? 1 : 0;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void InsertEvent(ActivityEvent e)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO events (ts, usr, kind, detail) VALUES ($t, $u, $k, $d)";
            cmd.Parameters.AddWithValue("$t", e.Time);
            cmd.Parameters.AddWithValue("$u", e.User);
            cmd.Parameters.AddWithValue("$k", e.Kind);
            cmd.Parameters.AddWithValue("$d", (object?)e.Detail ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public List<ActivitySegment> GetSegments(long from, long to, string? user)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT ts_start, ts_end, usr, process, app, title, url, domain, browser, incognito, idle, cont
                FROM segments
                WHERE ts_end > $from AND ts_start < $to AND ($user IS NULL OR usr = $user)
                ORDER BY ts_start
                """;
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            cmd.Parameters.AddWithValue("$user", (object?)user ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            var list = new List<ActivitySegment>();
            while (r.Read())
            {
                list.Add(new ActivitySegment
                {
                    // Clip to the requested range so totals are exact.
                    Start = Math.Max(r.GetInt64(0), from),
                    End = Math.Min(r.GetInt64(1), to),
                    User = r.GetString(2),
                    Process = r.GetString(3),
                    App = r.GetString(4),
                    Title = r.GetString(5),
                    Url = r.IsDBNull(6) ? null : r.GetString(6),
                    Domain = r.IsDBNull(7) ? null : r.GetString(7),
                    Browser = r.IsDBNull(8) ? null : r.GetString(8),
                    Incognito = r.GetInt64(9) != 0,
                    Idle = r.GetInt64(10) != 0,
                    Continued = r.GetInt64(11) != 0,
                });
            }
            return list;
        }
    }

    public List<ActivityEvent> GetEvents(long from, long to, string? user)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT ts, usr, kind, detail FROM events
                WHERE ts >= $from AND ts < $to AND ($user IS NULL OR usr = $user OR usr = '')
                ORDER BY ts DESC LIMIT 2000
                """;
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            cmd.Parameters.AddWithValue("$user", (object?)user ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            var list = new List<ActivityEvent>();
            while (r.Read())
            {
                list.Add(new ActivityEvent
                {
                    Time = r.GetInt64(0),
                    User = r.GetString(1),
                    Kind = r.GetString(2),
                    Detail = r.IsDBNull(3) ? null : r.GetString(3),
                });
            }
            return list;
        }
    }

    public List<string> GetUsers()
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT usr FROM segments ORDER BY usr";
            using var r = cmd.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    /// <summary>
    /// Marks a user's time from <paramref name="from"/> to <paramref name="to"/> as idle.
    /// A segment that started before <paramref name="from"/> is split so only its idle part changes.
    /// </summary>
    public void MarkIdle(string user, long from, long to)
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$u", user);
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            cmd.CommandText = """
                INSERT INTO segments (ts_start, ts_end, usr, process, app, title, url, domain, browser, incognito, idle, cont)
                    SELECT $from, ts_end, usr, process, app, title, url, domain, browser, incognito, 1, 1 FROM segments
                    WHERE usr = $u AND idle = 0 AND ts_start < $from AND ts_end > $from;
                UPDATE segments SET ts_end = $from
                    WHERE usr = $u AND idle = 0 AND ts_start < $from AND ts_end > $from;
                UPDATE segments SET idle = 1
                    WHERE usr = $u AND idle = 0 AND ts_start >= $from AND ts_start < $to;
                """;
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public void DeleteBefore(long time)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM segments WHERE ts_end < $t; DELETE FROM events WHERE ts < $t;";
            cmd.Parameters.AddWithValue("$t", time);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteAll()
    {
        Execute("DELETE FROM segments; DELETE FROM events; VACUUM;");
    }

    public void Dispose() => _conn.Dispose();
}
