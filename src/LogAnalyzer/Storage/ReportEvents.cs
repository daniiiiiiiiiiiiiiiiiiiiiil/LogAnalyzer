using Microsoft.Data.Sqlite;

namespace LogAnalyzer;

public sealed partial class Workspace
{
    // Open the immutable snapshot, never the current (possibly archived) draft.
    public List<RawEvent> ReportEvents(long runId, long? finding = null)
    {
        var info = Runs(runId).SingleOrDefault() ?? throw new KeyNotFoundException("Запуск не найден.");
        if (info.Status != "DONE") throw new ArgumentException("Нет завершённого отчёта.");
        if (!File.Exists(info.Path)) throw new FileNotFoundException("Файл отчёта отсутствует. Сводка сохранена в истории.");
        using var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = info.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        snapshot.Open();
        using var cmd = snapshot.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM analysis_session WHERE session_id=$id AND started_utc=$start AND status='DONE'";
        cmd.Parameters.AddWithValue("$id", info.SessionId);
        cmd.Parameters.AddWithValue("$start", info.Started);
        if (cmd.ExecuteScalar() == null) throw new ArgumentException("Файл не соответствует выбранному запуску.");
        cmd.Parameters.Clear();
        cmd.CommandText = """
            SELECT record_no,occurred_utc,computer,provider,event_id,windows_level,channel,message,windows_record_id
            FROM log_event WHERE $finding IS NULL OR event_key IN
                (SELECT event_key FROM anomaly_event WHERE anomaly_id=$finding)
            ORDER BY occurred_utc,record_no
            """;
        cmd.Parameters.AddWithValue("$finding", (object?)finding ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var rows = new List<RawEvent>();
        while (reader.Read())
            rows.Add(new(reader.GetInt64(0), reader.GetDateTimeOffset(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetInt64(8)));
        if (finding != null && rows.Count == 0) throw new KeyNotFoundException("Аномалия не найдена.");
        return rows;
    }
}
