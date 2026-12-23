using System.Text.Json;

namespace LogAnalyzer;

public sealed partial class Workspace
{
    // Rebuild both sides of the FK in the schema transaction. Keep AUTOINCREMENT
    // above deleted IDs and copy rows before installing audit triggers.
    private void UpgradeDrafts(string schema)
    {
        using var column = Command("SELECT count(*) FROM pragma_table_info('draft') WHERE name='archived_utc'");
        if ((long)column.ExecuteScalar()! != 0) return;
        var tables = schema[..schema.IndexOf("-- audit and history", StringComparison.Ordinal)];
        using var migration = Command($"""
            ALTER TABLE draft RENAME TO previous_draft;
            ALTER TABLE entry RENAME TO previous_entry;
            {tables}
            INSERT INTO draft(id,name,from_utc,to_utc) SELECT id,name,from_utc,to_utc FROM previous_draft;
            INSERT INTO entry(draft_id,number,payload) SELECT draft_id,number,payload FROM previous_entry;
            UPDATE sqlite_sequence SET seq=max(seq,coalesce(
                (SELECT seq FROM sqlite_sequence WHERE name='previous_draft'),0)) WHERE name='draft';
            DROP TABLE previous_entry;
            DROP TABLE previous_draft;
            """);
        migration.ExecuteNonQuery();
    }

    private void Atomic(Action operation)
    {
        using var tx = db.BeginTransaction();
        transaction = tx;
        try { operation(); tx.Commit(); }
        finally { transaction = null; }
    }

    private void Modify(long id, string action, string entity, string key, Action operation) =>
        Change(action, entity, key, () => Atomic(() => { Get(id); operation(); }));

    private void EnsureIdle(long id)
    {
        using var cmd = Command("SELECT 1 FROM analysis_run WHERE draft_id=$0 AND status='RUNNING' LIMIT 1", id);
        if (cmd.ExecuteScalar() != null) throw new ArgumentException("У сеанса есть незавершённый анализ.");
    }

    public void Archive(long id) =>
        Change("Архивирование", "Сеанс", id.ToString(), () => Atomic(() =>
        {
            if (Lookup(id).ArchivedUtc != null) throw new ArgumentException("Сеанс уже в архиве.");
            EnsureIdle(id);
            Execute("UPDATE draft SET archived_utc=$0 WHERE id=$1", DateTimeOffset.UtcNow.ToString("O"), id);
        }));

    public List<RawEvent> ArchivedEvents(long id)
    {
        if (Lookup(id).ArchivedUtc == null) throw new ArgumentException("Сеанс не в архиве.");
        return ReadRows(id, "", null, null);
    }

    public void Restore(long id, string? newName = null) =>
        Change("Восстановление", "Сеанс", id.ToString(), () => Atomic(() =>
        {
            var draft = Lookup(id);
            if (draft.ArchivedUtc == null) throw new ArgumentException("Сеанс уже активен.");
            EnsureIdle(id);
            var name = Title(newName ?? draft.Name);
            using var conflict = Command("SELECT 1 FROM draft WHERE name=$0 AND archived_utc IS NULL", name);
            if (conflict.ExecuteScalar() != null)
                throw new ArgumentException("Имя занято. Укажите другое название для восстановления.");
            ValidateArchive(draft);
            Execute("UPDATE draft SET archived_utc=NULL,name=$0 WHERE id=$1", name, id);
        }));

    private void ValidateArchive(Draft draft)
    {
        if (draft.From >= draft.To) throw new ArgumentException("Неверный период сеанса.");
        using var cmd = Command("SELECT number,payload FROM entry WHERE draft_id=$0", draft.Id);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var row = JsonSerializer.Deserialize<RawEvent>(reader.GetString(1));
                if (row == null || row.RecordNo != reader.GetInt64(0) || row.Time < draft.From || row.Time >= draft.To)
                    throw new ArgumentException("Проверьте номер и время события.");
                row.Validate();
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                throw new ArgumentException($"Некорректное событие №{reader.GetInt64(0)}. Сеанс оставлен в архиве.", ex);
            }
        }
    }
}
