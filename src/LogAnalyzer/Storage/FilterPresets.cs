using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogAnalyzer;

public sealed record AnalysisProfile(EventFilter Filter, DetectionOptions Detection, int Version = 1)
{
    public static AnalysisProfile Default => new(new(), new());

    public void Validate()
    {
        if (Version != 1 || Filter == null || Detection == null || Filter.Text == null ||
            Filter.Computer == null || Filter.Provider == null)
            throw new ArgumentException("Неверная структура или версия профиля.");
        Detection.Validate();
        Filter.Validate(new Draft(0, "", DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
    }
}

public sealed partial class Workspace
{
    private const int MaxProfileBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions ProfileJson = new()
    {
        AllowDuplicateProperties = false,
        Converters = { new TimestampConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(
            System.Text.Unicode.UnicodeRanges.BasicLatin, System.Text.Unicode.UnicodeRanges.Cyrillic),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        WriteIndented = true
    };

    private static string FilterName(string name) => name.Trim().Length is >= 1 and <= 80
        ? name.Trim() : throw new ArgumentException("Введите имя профиля от 1 до 80 символов.");

    public List<string> FilterNames()
    {
        using var cmd = Command("SELECT name FROM saved_filter ORDER BY name");
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static AnalysisProfile Decode(string json, bool legacy = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            var profile = legacy && doc.RootElement.TryGetProperty("Sort", out _)
                ? new AnalysisProfile(JsonSerializer.Deserialize<EventFilter>(json, ProfileJson)!, new())
                : JsonSerializer.Deserialize<AnalysisProfile>(json, ProfileJson)!;
            profile.Validate();
            return profile;
        }
        catch (JsonException ex) { throw new ArgumentException("Некорректный JSON профиля.", ex); }
    }

    public AnalysisProfile LoadProfile(string name)
    {
        using var cmd = Command("SELECT settings FROM saved_filter WHERE name=$0", FilterName(name));
        if (cmd.ExecuteScalar() is not string json) throw new KeyNotFoundException("Профиль не найден.");
        return Decode(json, legacy: true);
    }

    public EventFilter LoadFilter(string name) => LoadProfile(name).Filter;

    public void SaveProfile(long id, string name, AnalysisProfile profile, bool replace = false)
    {
        var draft = Get(id);
        profile.Validate();
        var filter = profile.Filter;
        filter.Validate(draft);
        if ((filter.From ?? draft.From) == draft.From && (filter.To ?? draft.To) == draft.To)
            profile = profile with { Filter = filter with { From = null, To = null } };
        PutProfile(name, profile, replace);
    }

    private void PutProfile(string name, AnalysisProfile profile, bool replace)
    {
        name = FilterName(name);
        string json = JsonSerializer.Serialize(profile, ProfileJson);
        CheckProfileSize(System.Text.Encoding.UTF8.GetByteCount(json));
        using var cmd = Command(replace
            ? "UPDATE saved_filter SET settings=$1 WHERE name=$0"
            : "INSERT INTO saved_filter(name,settings) VALUES($0,$1) ON CONFLICT(name) DO NOTHING", name, json);
        if (cmd.ExecuteNonQuery() == 0)
            throw new ArgumentException(replace ? "Профиль не найден." : "Профиль с таким именем уже существует.");
    }

    private static void CheckProfileSize(long size)
    {
        if (size > MaxProfileBytes) throw new ArgumentException("Размер профиля превышает 1 МБ.");
    }

    public void ImportProfile(string name, string file)
    {
        CheckProfileSize(new FileInfo(file).Length);
        PutProfile(name, Decode(File.ReadAllText(file)), false);
    }

    public void ExportProfile(string name, string file)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(LoadProfile(name), ProfileJson);
        CheckProfileSize(bytes.Length);
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
    }

    public void DeleteFilter(string name) =>
        Execute("DELETE FROM saved_filter WHERE name=$0", FilterName(name));
}
