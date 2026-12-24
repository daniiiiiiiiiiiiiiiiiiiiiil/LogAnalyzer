using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Text.Json;

namespace LogAnalyzer;

public sealed record Batch(DateTimeOffset From, DateTimeOffset To, RawEvent[] Events);

public static class Input
{
    private static readonly JsonSerializerOptions Options = new()
        { AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true, Converters = { new TimestampConverter() } };

    public static DateTimeOffset ParseTime(string value)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"(Z|[+-]\d\d:\d\d)\z") ||
            !DateTimeOffset.TryParseExact(value,
                ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time))
            throw new ArgumentException("Нужно время ISO 8601 с Z или смещением UTC");
        return time;
    }

    public static RawEvent ReadEvent(string path) =>
        JsonSerializer.Deserialize<RawEvent>(File.ReadAllText(path), Options)
        ?? throw new ArgumentException("Запись пуста");

    public static Batch ReadJson(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Файл не найден", path);
        var batch = JsonSerializer.Deserialize<Batch>(File.ReadAllText(path), Options);
        if (batch?.Events == null || batch.Events.Any(e => e == null))
            throw new ArgumentException("Нет массива событий или запись пуста");
        return batch;
    }

    public static LogEvent[] Collect(DataSource source, IEnumerable<RawEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        source.Session.RequireOpen();
        var result = new List<LogEvent>();
        var numbers = new HashSet<long>();
        foreach (var item in events)
        {
            item.Validate();
            if (!numbers.Add(item.RecordNo)) throw new ArgumentException("Повтор позиции в источнике");
            if (source.Session.Contains(item.Time))
                result.Add(Classifier.Create(result.Count + 1, source, item));
        }
        return result.ToArray();
    }

    [SupportedOSPlatform("windows")]
    public static IEnumerable<RawEvent> ReadWindows(DataSource source)
    {
        var path = source.Kind == "LOCAL" ? PathType.LogName : PathType.FilePath;
        if (path == PathType.FilePath && !File.Exists(source.Locator)) throw new FileNotFoundException("Нет EVTX");
        using var reader = new EventLogReader(source.Locator, path);
        for (long n = 1; ; n++)
        {
            using var record = reader.ReadEvent();
            if (record == null) yield break;
            RawEvent row;
            try
            {
                var time = record.TimeCreated?.ToUniversalTime() ?? throw new ArgumentException("Нет времени");
                if (!source.Session.Contains(time)) continue;
                string? message;
                try { message = record.FormatDescription(); }
                catch (Exception ex) when (ex is EventLogException or System.ComponentModel.Win32Exception) { message = null; }
                row = new RawEvent(n, time,
                    record.MachineName ?? "", record.ProviderName ?? "", record.Id, record.Level ?? 0,
                    record.LogName ?? "", string.IsNullOrWhiteSpace(message) ? null : message, record.RecordId);
                row.Validate();
            }
            catch (Exception ex) when (ex is EventLogException or ArgumentException)
            {
                source.Skip($"#{n} {ex.Message}");
                continue;
            }
            yield return row;
        }
    }
}

internal sealed class TimestampConverter : System.Text.Json.Serialization.JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String || reader.GetString() is not { } text ||
            !System.Text.RegularExpressions.Regex.IsMatch(text, @"(Z|[+-]\d\d:\d\d)$") ||
            !reader.TryGetDateTimeOffset(out var value))
            throw new JsonException("Укажите ISO 8601 с Z или смещением UTC");
        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToUniversalTime());
}
