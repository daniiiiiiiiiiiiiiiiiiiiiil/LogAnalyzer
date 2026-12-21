using System.Text.Json;

namespace LogAnalyzer;

public sealed partial class Workspace
{
    private static string FilterName(string name) => name.Trim().Length is >= 1 and <= 80
        ? name.Trim() : throw new ArgumentException("Введите имя фильтра от 1 до 80 символов.");

    public List<string> FilterNames()
    {
        using var cmd = Command("SELECT name FROM saved_filter ORDER BY name");
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    public EventFilter LoadFilter(string name)
    {
        using var cmd = Command("SELECT settings FROM saved_filter WHERE name=$0", FilterName(name));
        if (cmd.ExecuteScalar() is not string json)
            throw new KeyNotFoundException("Сохранённый фильтр не найден.");
        return JsonSerializer.Deserialize<EventFilter>(json) ?? throw new JsonException();
    }

    public void SaveFilter(long id, string name, EventFilter filter, bool replace = false)
    {
        name = FilterName(name);
        var draft = Get(id);
        filter.Validate(draft);
        // Full-session presets should also work on logs from a different day.
        if ((filter.From ?? draft.From) == draft.From && (filter.To ?? draft.To) == draft.To)
            filter = filter with { From = null, To = null };
        if (replace)
            Execute("UPDATE saved_filter SET settings=$1 WHERE name=$0", name, JsonSerializer.Serialize(filter));
        else
        {
            using var cmd = Command("INSERT INTO saved_filter(name, settings) VALUES($0,$1) ON CONFLICT(name) DO NOTHING",
                name, JsonSerializer.Serialize(filter));
            if (cmd.ExecuteNonQuery() == 0) throw new ArgumentException("Фильтр с таким именем уже существует.");
        }
    }

    public void DeleteFilter(string name) =>
        Execute("DELETE FROM saved_filter WHERE name=$0", FilterName(name));
}
