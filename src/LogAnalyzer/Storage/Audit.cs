namespace LogAnalyzer;

public record AuditRow(long Id, string Time, string Action, string Entity, string ObjectId,
    string Result, string? Before, string? After);

public sealed partial class Workspace
{
    // A rejected change has no committed trigger, so record it after rollback.
    private void Change(string action, string entity, string key, Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
        {
            Execute("INSERT INTO audit(action,entity,object_id,result) VALUES($0,$1,$2,'Ошибка')",
                action, entity, key);
            throw;
        }
    }

    // Mutations use triggers inside the original transaction. File operations run outside it.
    private T Track<T>(long id, string action, Func<T> operation)
    {
        const string sql = "INSERT INTO audit(action,entity,object_id,result) VALUES($0,'Сеанс',$1,$2)";
        T value;
        try { value = operation(); }
        catch
        {
            Execute(sql, action, id, "Ошибка");
            throw;
        }
        Execute(sql, action, id, "Успех");
        return value;
    }

    public List<AuditRow> History(string term = "", string action = "")
    {
        using var command = Command("""
            SELECT id,at_utc,action,entity,object_id,result,old_value,new_value FROM audit
            WHERE matches(action,$0) AND matches(
                at_utc || ' ' || entity || ' ' || object_id || ' ' || result || ' ' ||
                coalesce(old_value,'') || ' ' || coalesce(new_value,''),$1)
            ORDER BY id DESC
            """, action, term);
        using var r = command.ExecuteReader();
        var rows = new List<AuditRow>();
        while (r.Read())
            rows.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7)));
        return rows;
    }
}
