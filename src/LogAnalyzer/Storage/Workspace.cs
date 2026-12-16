using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace LogAnalyzer;

public record Draft(long Id, string Name, DateTimeOffset From, DateTimeOffset To);

// A draft is one editable stream. Published reports remain independent snapshots.
public sealed class Workspace : IDisposable
{
    private readonly SqliteConnection db;

    public Workspace(string path)
    {
        db = new(new SqliteConnectionStringBuilder
            { DataSource = path, ForeignKeys = true, Pooling = false }.ToString());
        try
        {
            db.Open();
            db.CreateFunction("matches", (string value, string term) =>
                value.Contains(term, StringComparison.OrdinalIgnoreCase));
            db.CreateCollation("TITLE", StringComparer.OrdinalIgnoreCase.Compare);
            using var tx = db.BeginTransaction();
            transaction = tx;
            using var check = Command("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='analysis_session'");
            if ((long)check.ExecuteScalar()! != 0)
                throw new ArgumentException("Выберите рабочую базу вместо готового отчёта");
            using var schema = Command("""
                CREATE TABLE IF NOT EXISTS draft(
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL UNIQUE COLLATE TITLE CHECK(length(trim(name)) BETWEEN 1 AND 100),
                    from_utc TEXT NOT NULL, to_utc TEXT NOT NULL CHECK(from_utc < to_utc));
                CREATE TABLE IF NOT EXISTS entry(
                    draft_id INTEGER NOT NULL REFERENCES draft(id) ON DELETE CASCADE,
                    number INTEGER NOT NULL CHECK(number > 0),
                    payload TEXT NOT NULL CHECK(json_valid(payload)
                        AND json_extract(payload,'$.RecordNo') IS number
                        AND json_extract(payload,'$.EventId') BETWEEN 0 AND 65535
                        AND json_extract(payload,'$.Level') BETWEEN 0 AND 255),
                    PRIMARY KEY(draft_id,number));
                """);
            schema.ExecuteNonQuery();
            tx.Commit();
            transaction = null;
        }
        catch { Dispose(); throw; }
    }

    public void Dispose() => db.Dispose();

    private SqliteTransaction? transaction;
    private SqliteCommand Command(string sql, params object[] values)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("$" + i, values[i]);
        return command;
    }

    private void Execute(string sql, params object[] values)
    {
        using var cmd = Command(sql, values);
        try
        {
            if (cmd.ExecuteNonQuery() == 0)
                throw new KeyNotFoundException("Сеанс или запись не найдены");
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is 1555 or 2067)
        {
            throw new ArgumentException("Название сеанса или номер события уже используется", e);
        }
    }

    private static string Title(string name) => name.Trim().Length is >= 1 and <= 100
        ? name.Trim() : throw new ArgumentException("Название должно содержать от 1 до 100 символов");

    public long Create(string name, Batch batch)
    {
        if (batch.From >= batch.To) throw new ArgumentException("Начало должно предшествовать концу");
        using var tx = db.BeginTransaction();
        transaction = tx;
        try
        {
            Execute("INSERT INTO draft(name,from_utc,to_utc) VALUES($0,$1,$2)", Title(name),
                batch.From.ToUniversalTime().ToString("O"), batch.To.ToUniversalTime().ToString("O"));
            using var cmd = Command("SELECT last_insert_rowid()");
            long id = (long)cmd.ExecuteScalar()!;
            var draft = Get(id);
            foreach (var row in batch.Events) Write(draft, row, false);
            tx.Commit();
            return id;
        }
        finally { transaction = null; }
    }

    public List<Draft> Sessions(string term = "") => ReadSessions(term, null);

    private List<Draft> ReadSessions(string term, long? id)
    {
        using var cmd = Command("SELECT id,name,from_utc,to_utc FROM draft WHERE " +
            (id.HasValue ? "id=$0" : "matches(name,$0) ORDER BY id DESC"), (object?)id ?? term);
        using var reader = cmd.ExecuteReader();
        var result = new List<Draft>();
        while (reader.Read())
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetDateTimeOffset(2), reader.GetDateTimeOffset(3)));
        return result;
    }

    public Draft Get(long id) => ReadSessions("", id).SingleOrDefault()
        ?? throw new KeyNotFoundException("Сеанс не найден");
    public void Rename(long id, string name) => Execute("UPDATE draft SET name=$0 WHERE id=$1", Title(name), id);
    public void Remove(long id) => Execute("DELETE FROM draft WHERE id=$0", id);

    public void Add(long id, RawEvent row) => Write(Get(id), row, false);
    public void Edit(long id, RawEvent row) => Write(Get(id), row, true);

    private void Write(Draft draft, RawEvent row, bool edit)
    {
        row.Validate();
        if (row.Time < draft.From || row.Time >= draft.To)
            throw new ArgumentException("Время вне периода сеанса (конец не включён)");
        Execute(edit ? "UPDATE entry SET payload=$2 WHERE draft_id=$0 AND number=$1"
                     : "INSERT INTO entry(draft_id,number,payload) VALUES($0,$1,$2)",
            draft.Id, row.RecordNo, JsonSerializer.Serialize(row));
    }

    public void Delete(long id, long number) =>
        Execute("DELETE FROM entry WHERE draft_id=$0 AND number=$1", id, number);

    public List<RawEvent> Events(long id, string term = "", int? level = null) =>
        ReadEvents(id, term, level, null);

    private List<RawEvent> ReadEvents(long id, string term, int? level, long? number)
    {
        if (level is < 0 or > 255) throw new ArgumentException("Уровень от 0 до 255");
        Get(id);
        using var cmd = Command("""
            SELECT payload FROM entry WHERE draft_id=$0 AND
                (matches(payload ->> '$.Provider',$1) OR matches(coalesce(payload ->> '$.Message',''),$1))
                AND ($2=-1 OR payload ->> '$.Level'=$2) AND ($3 IS NULL OR number=$3) ORDER BY number
            """, id, term, level ?? -1, (object?)number ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var result = new List<RawEvent>();
        while (reader.Read()) result.Add(JsonSerializer.Deserialize<RawEvent>(reader.GetString(0))!);
        return result;
    }

    public RawEvent Event(long id, long number) => ReadEvents(id, "", null, number).SingleOrDefault()
        ?? throw new KeyNotFoundException("Запись не найдена");

    public AnalysisResult Analyze(long id, string output)
    {
        var draft = Get(id);
        var session = new AnalysisSession(id, DateTimeOffset.UtcNow, draft.From, draft.To);
        return Report.Analyze(new DataSource(1, session, "DRAFT", draft.Name), Events(id), output);
    }
}
