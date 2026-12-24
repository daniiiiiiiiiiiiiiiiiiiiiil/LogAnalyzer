using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace LogAnalyzer;

public record Draft(long Id, string Name, DateTimeOffset From, DateTimeOffset To, DateTimeOffset? ArchivedUtc = null);

// A draft is one editable stream. Published reports remain independent snapshots.
public sealed partial class Workspace : IDisposable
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
            using var tables = Command("SELECT count(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'");
            using var required = Command("SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('draft','entry')");
            if ((long)tables.ExecuteScalar()! > 0 && (long)required.ExecuteScalar()! != 2)
                throw new ArgumentException("Этот файл не является рабочей базой LogAnalyzer.");
            using var script = new StreamReader(typeof(Workspace).Assembly
                .GetManifestResourceStream("LogAnalyzer.Storage.workspace.sql")!);
            var sql = script.ReadToEnd();
            if ((long)required.ExecuteScalar()! == 2) UpgradeDrafts(sql);
            using var schema = Command(sql);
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
        long id = 0;
        Change("Создание", "Сеанс", "не присвоен", () => id = InsertDraft(name, batch));
        return id;
    }

    private long InsertDraft(string name, Batch batch)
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
            using var insert = Command("INSERT INTO entry(draft_id,number,payload) VALUES($0,$1,$2)", id, 0L, "");
            insert.Prepare();
            foreach (var row in batch.Events)
            {
                ValidateEvent(draft, row);
                insert.Parameters[1].Value = row.RecordNo;
                insert.Parameters[2].Value = JsonSerializer.Serialize(row);
                try { insert.ExecuteNonQuery(); }
                catch (SqliteException e) when (e.SqliteExtendedErrorCode is 1555 or 2067)
                {
                    throw new ArgumentException("Номер события уже используется", e);
                }
            }
            tx.Commit();
            return id;
        }
        finally { transaction = null; }
    }

    public List<Draft> Sessions(string term = "", string state = "active") => ReadSessions(term, null, state);

    private List<Draft> ReadSessions(string term, long? id, string state)
    {
        var condition = state switch
        {
            "active" => "archived_utc IS NULL",
            "archived" => "archived_utc IS NOT NULL",
            "all" => "1",
            _ => throw new ArgumentException("Состояние: active, archived или all")
        };
        using var cmd = Command("SELECT id,name,from_utc,to_utc,archived_utc FROM draft WHERE " +
            condition + (id.HasValue ? " AND id=$0" : " AND matches(name,$0) ORDER BY id DESC"), (object?)id ?? term);
        using var reader = cmd.ExecuteReader();
        var result = new List<Draft>();
        while (reader.Read())
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetDateTimeOffset(2),
                reader.GetDateTimeOffset(3), reader.IsDBNull(4) ? null : reader.GetDateTimeOffset(4)));
        return result;
    }

    private Draft Lookup(long id) => ReadSessions("", id, "all").SingleOrDefault()
        ?? throw new KeyNotFoundException("Сеанс не найден");

    public Draft Get(long id)
    {
        var draft = Lookup(id);
        if (draft.ArchivedUtc != null) throw new ArgumentException("Сеанс в архиве. Сначала восстановите его.");
        return draft;
    }

    public void Rename(long id, string name) =>
        Modify(id, "Изменение", "Сеанс", id.ToString(), () =>
            Execute("UPDATE draft SET name=$0 WHERE id=$1", Title(name), id));
    public void Remove(long id) =>
        Modify(id, "Удаление", "Сеанс", id.ToString(), () =>
        {
            EnsureIdle(id);
            Execute("DELETE FROM draft WHERE id=$0", id);
        });

    public void Edit(long id, RawEvent row) =>
        Modify(id, "Изменение", "Событие", $"{id}/{row.RecordNo}", () =>
        {
            ValidateEvent(Get(id), row);
            Execute("UPDATE entry SET payload=$2 WHERE draft_id=$0 AND number=$1",
                id, row.RecordNo, JsonSerializer.Serialize(row));
        });

    private static void ValidateEvent(Draft draft, RawEvent row)
    {
        row.Validate();
        if (row.Time < draft.From || row.Time >= draft.To)
            throw new ArgumentException("Время вне периода сеанса (конец не включён)");
    }

    public void Delete(long id, long number) =>
        Modify(id, "Удаление", "Событие", $"{id}/{number}", () =>
            Execute("DELETE FROM entry WHERE draft_id=$0 AND number=$1", id, number));

    public List<RawEvent> Events(long id, string term = "", int? level = null) =>
        ReadEvents(id, term, level, null);

    private List<RawEvent> ReadEvents(long id, string term, int? level, long? number)
    {
        if (level is < 0 or > 255) throw new ArgumentException("Уровень от 0 до 255");
        Get(id);
        return ReadRows(id, term, level, number);
    }

    private List<RawEvent> ReadRows(long id, string term, int? level, long? number)
    {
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

}
