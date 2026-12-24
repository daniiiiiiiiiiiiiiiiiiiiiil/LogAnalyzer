using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace LogAnalyzer;

public static class Store
{
    // One immutable report per file. Publish only after committing and closing SQLite.
    public static void Save(string path, DataSource source, LogEvent[] events, List<Anomaly> anomalies, DetectionOptions options)
    {
        var session = source.Session;
        session.RequireOpen();
        if (File.Exists(path)) throw new IOException("Отчёт уже существует");
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Write(temp, source, events, anomalies, options);
            File.Move(temp, path);
            session.Finish();
        }
        finally { File.Delete(temp); }
    }

    private static void Write(string file, DataSource source, LogEvent[] events, List<Anomaly> anomalies, DetectionOptions options)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = file, ForeignKeys = true, Pooling = false }.ToString());
        db.Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        using var schema = new StreamReader(typeof(Store).Assembly.GetManifestResourceStream("LogAnalyzer.Storage.schema.sql")!);
        cmd.CommandText = schema.ReadToEnd();
        cmd.ExecuteNonQuery();
        string? activeTable = null;
        void Insert(string table, params object?[] values)
        {
            if (activeTable != table)
            {
                activeTable = table;
                cmd.Parameters.Clear();
                for (int i = 0; i < values.Length; i++)
                    cmd.Parameters.AddWithValue("$p" + i, DBNull.Value);
                cmd.CommandText = $"INSERT INTO {table} VALUES ({string.Join(",", Enumerable.Range(0, values.Length).Select(i => "$p" + i))})";
                cmd.Prepare();
            }
            for (int i = 0; i < values.Length; i++) cmd.Parameters[i].Value = values[i] ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        var s = source.Session;
        Insert("analysis_session", s.Id, s.StartedUtc.ToString("O"), s.From?.ToString("O"), s.To?.ToString("O"), "DONE");
        Insert("data_source", source.Id, s.Id, source.Kind, source.Locator, source.SkippedCount, JsonSerializer.Serialize(source.Errors));
        foreach (var c in Classifier.Categories) Insert("category", c.Id, c.Name);
        foreach (var r in Classifier.Rules.Append(options.RepeatRule()).Append(options.SpikeRule()))
            Insert("rule", r.Id, r.Kind, r.Name, r.Version, r.ParametersJson);
        foreach (var e in events)
        {
            var d = e.Data;
            Insert("log_event", e.Key, e.Source.Id, d.RecordNo, d.WindowsRecordId, e.Time.ToString("O"), d.Computer,
                d.Channel, d.Provider, d.EventId, d.Level, d.Message, e.Category.Id, e.Severity, e.ClassRule?.Id);
        }
        foreach (var a in anomalies)
        {
            Insert("anomaly", a.Id, a.SessionId, a.Rule.Id, a.Computer, a.Start.ToString("O"), a.End.ToString("O"), a.Observed, a.Reason);
            foreach (var link in a.Links) Insert("anomaly_event", link.AnomalyId, link.EventKey);
        }
        tx.Commit();
    }
}
