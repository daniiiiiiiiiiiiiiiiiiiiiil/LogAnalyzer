using System.Text;

namespace LogAnalyzer;

public sealed partial class Workspace
{
    public int Export(long id, string mode, string path, EventFilter filter) =>
        Track(id, "Экспорт " + mode, () =>
        {
            if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Укажите файл с расширением .csv");
            if (File.Exists(path)) throw new IOException("Файл существует. Выберите новое имя.");
            var selection = (mode == "all" ? new EventFilter() : filter).Apply(this, id);
            var temp = path + "." + Guid.NewGuid() + ".tmp";
            try
            {
                using (var writer = new StreamWriter(temp, false, new UTF8Encoding(true)))
                {
                    if (mode == "stats") WriteStatistics(writer, selection.Summary());
                    else if (mode is "all" or "view") WriteEvents(writer, selection.Rows);
                    else throw new ArgumentException("Выберите all, view или stats");
                }
                File.Move(temp, path);
                return selection.Rows.Length;
            }
            finally { File.Delete(temp); }
        });

    private static string Cell(object? value)
    {
        string text = value?.ToString() ?? "";
        // Keep user text inert in spreadsheets, even after leading whitespace.
        if (value is string && text.TrimStart() is [ '=' or '+' or '-' or '@', .. ]) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    private static void Line(TextWriter writer, params object?[] values) =>
        writer.WriteLine(string.Join(";", values.Select(Cell)));

    private static void WriteEvents(TextWriter writer, RawEvent[] rows)
    {
        Line(writer, "Номер", "Время UTC", "Компьютер", "Канал", "Поставщик", "Код события",
            "Уровень", "Категория", "Описание", "Номер Windows", "Критичность");
        foreach (var e in rows)
            Line(writer, e.RecordNo, e.Time.UtcDateTime.ToString("O"), e.Computer, e.Channel,
                e.Provider, e.EventId, e.Level, Selection.Category(e), e.Message, e.WindowsRecordId, e.Severity);
    }

    private static void WriteStatistics(TextWriter writer, Statistics stats)
    {
        Line(writer, "Раздел", "Показатель", "Значение");
        Line(writer, "Период", "С UTC", stats.From.ToString("O"));
        Line(writer, "Период", "До UTC (исключая)", stats.To.ToString("O"));
        Line(writer, "Период", "Шаг в минутах", stats.StepMinutes);
        foreach (var pair in stats.Metrics) Line(writer, "Сводка", pair.Key, pair.Value);
        foreach (var pair in stats.Categories) Line(writer, "Категория", pair.Key, pair.Value);
        foreach (var group in stats.Top) Line(writer, "Частые ошибки", $"{group.Key.Provider} / {group.Key.EventId}", group.Count);
        foreach (var group in stats.Groups) Line(writer, "Все группы", $"{group.Key.Provider} / {group.Key.EventId}", group.Count);
        foreach (var pair in stats.Errors) Line(writer, "Ошибки и критические", pair.Key, pair.Value);
    }
}
