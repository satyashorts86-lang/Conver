using Microsoft.Data.Sqlite;

namespace Conver.Core;

public record HistoryItem(long Id, DateTime Time, string Title, string Route, string Category, string Status, string Error, string Outputs, long SizeIn, long SizeOut, double Seconds)
{
    public string FirstOutput => Outputs?.Split('|').FirstOrDefault(x => x.Length > 0);
    public string Info => $"{Time:dd.MM.yyyy HH:mm} · {Route} · " + (Status == "Done" ? $"{Fmt.Size(SizeIn)} → {Fmt.Size(SizeOut)} · {Seconds:0.#} с" : Status == "Failed" ? "Ошибка: " + Error : "Отменено");
    public bool Ok => Status == "Done";
}

/// <summary>SQLite: history, settings, user profiles.</summary>
public static class Store
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CONVER");
    static string _cs;
    static string Cs
    {
        get
        {
            if (_cs != null) return _cs;
            Directory.CreateDirectory(Dir);
            _cs = new SqliteConnectionStringBuilder { DataSource = Path.Combine(Dir, "conver.db") }.ToString();
            Exec("CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY, v TEXT)");
            Exec("CREATE TABLE IF NOT EXISTS history(id INTEGER PRIMARY KEY AUTOINCREMENT, t INTEGER, title TEXT, route TEXT, cat TEXT, status TEXT, error TEXT, outputs TEXT, sin INTEGER, sout INTEGER, secs REAL)");
            Exec("CREATE TABLE IF NOT EXISTS profiles(name TEXT, cat TEXT, json TEXT, PRIMARY KEY(name, cat))");
            return _cs;
        }
    }
    static SqliteConnection Open() { var c = new SqliteConnection(Cs); c.Open(); return c; }
    static void Exec(string sql, params (string, object)[] p)
    {
        using var c = new SqliteConnection(_cs); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static string Get(string k, string def = null)
    {
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT v FROM settings WHERE k=$k"; cmd.Parameters.AddWithValue("$k", k);
        return cmd.ExecuteScalar() as string ?? def;
    }
    public static void Set(string k, object v) { _ = Cs; Exec("INSERT OR REPLACE INTO settings(k,v) VALUES($k,$v)", ("$k", k), ("$v", Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture))); }
    public static int GetInt(string k, int d) => int.TryParse(Get(k), out var x) ? x : d;
    public static bool GetBool(string k, bool d) => Get(k) is string s ? s == "True" : d;

    public static void AddHistory(Job j)
    {
        _ = Cs;
        Exec("INSERT INTO history(t,title,route,cat,status,error,outputs,sin,sout,secs) VALUES($t,$ti,$r,$c,$s,$e,$o,$i,$so,$sec)",
            ("$t", DateTimeOffset.Now.ToUnixTimeMilliseconds()), ("$ti", j.Title), ("$r", j.Route), ("$c", j.Category.ToString()), ("$s", j.Status.ToString()),
            ("$e", j.Error), ("$o", string.Join("|", j.Outputs)), ("$i", j.InputSize), ("$so", j.OutputSize),
            ("$sec", j.Started.HasValue && j.Finished.HasValue ? (j.Finished.Value - j.Started.Value).TotalSeconds : 0));
    }
    public static List<HistoryItem> History(int limit = 1000)
    {
        var l = new List<HistoryItem>();
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT id,t,title,route,cat,status,error,outputs,sin,sout,secs FROM history ORDER BY id DESC LIMIT " + limit;
        using var r = cmd.ExecuteReader();
        while (r.Read()) l.Add(new HistoryItem(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)).LocalDateTime, r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
            r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? "" : r.GetString(7), r.GetInt64(8), r.GetInt64(9), r.GetDouble(10)));
        return l;
    }
    public static void DeleteHistory(long id) { _ = Cs; Exec("DELETE FROM history WHERE id=$i", ("$i", id)); }
    public static void ClearHistory() { _ = Cs; Exec("DELETE FROM history"); }

    public static void SaveProfile(string name, Category cat, object options) { _ = Cs; Exec("INSERT OR REPLACE INTO profiles(name,cat,json) VALUES($n,$c,$j)", ("$n", name), ("$c", cat.ToString()), ("$j", Json.Write(options))); }
    public static void DeleteProfile(string name, Category cat) { _ = Cs; Exec("DELETE FROM profiles WHERE name=$n AND cat=$c", ("$n", name), ("$c", cat.ToString())); }
    public static List<(string Name, string Json)> Profiles(Category cat)
    {
        var l = new List<(string, string)>();
        using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT name,json FROM profiles WHERE cat=$c ORDER BY name"; cmd.Parameters.AddWithValue("$c", cat.ToString());
        using var r = cmd.ExecuteReader(); while (r.Read()) l.Add((r.GetString(0), r.GetString(1)));
        return l;
    }
}

public static class ErrorLog
{
    static readonly string F = Path.Combine(Store.Dir, "errors.log");
    public static void Log(string msg, Exception ex = null)
    {
        try
        {
            Directory.CreateDirectory(Store.Dir);
            if (File.Exists(F) && new FileInfo(F).Length > 400_000) File.WriteAllText(F, File.ReadAllText(F)[^200_000..]);
            File.AppendAllText(F, $"[{DateTime.Now:dd.MM.yyyy HH:mm:ss}] {msg}\n" + (ex != null ? ex + "\n" : ""));
        }
        catch { }
    }
    public static string Read() { try { return File.Exists(F) ? File.ReadAllText(F) : ""; } catch { return ""; } }
    public static void Clear() { try { File.Delete(F); } catch { } }
    public static async Task<string> Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"ОТЧЁТ ОБ ОШИБКЕ — CONVER {typeof(ErrorLog).Assembly.GetName().Version} (Windows)");
        sb.AppendLine($"Система: {Environment.OSVersion.VersionString}, ядер: {Environment.ProcessorCount}, 64-бит: {Environment.Is64BitOperatingSystem}");
        foreach (var e in Engines.List) sb.AppendLine($"{e.Name}: {(Engines.Has(e.Key) ? await Engines.Version(e.Key) ?? "есть" : "НЕ УСТАНОВЛЕН")}");
        var gpu = await Engines.DetectGpu();
        sb.AppendLine("GPU-кодировщики: " + (gpu.Count == 0 ? "нет" : string.Join(", ", gpu.Select(g => g.Encoder))));
        var log = Read(); if (log.Length > 15000) log = log[^15000..];
        sb.AppendLine().AppendLine("--- Журнал ошибок ---").Append(string.IsNullOrWhiteSpace(log) ? "(ошибок не записано)" : log);
        return sb.ToString();
    }
}
