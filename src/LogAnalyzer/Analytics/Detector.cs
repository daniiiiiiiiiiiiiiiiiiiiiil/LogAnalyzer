namespace LogAnalyzer;

public static partial class Detector
{
    public static readonly Rule Repeat = new(1, "REPEAT", "Повтор", 1, """{"count":5,"seconds":60}""");

    public static LogEvent[] Prepare(IEnumerable<LogEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var rows = events.ToArray();
        foreach (var row in rows) row.Validate();
        if (rows.Select(e => e.Source.Session).Distinct().Count() > 1 ||
            rows.DistinctBy(e => e.Key).Count() != rows.Length ||
            rows.DistinctBy(e => (e.Source.Id, e.Data.RecordNo)).Count() != rows.Length)
            throw new ArgumentException("Разные сеансы или повтор записи");
        return rows.Where(e => e.IsError).OrderBy(e => e.Time).ToArray();
    }

    public static bool InWindow(DateTimeOffset first, DateTimeOffset last)
    {
        if (last < first) throw new ArgumentException("Обратный интервал");
        return (last - first).TotalSeconds <= 60;
    }

    public static List<Anomaly> Analyze(IEnumerable<LogEvent> events)
    {
        var errors = Prepare(events);
        var result = FindRepeats(errors);
        result.AddRange(FindSpikes(errors, result.Count));
        return result;
    }

    public static List<Anomaly> Repeats(IEnumerable<LogEvent> events) => FindRepeats(Prepare(events));

    private static List<Anomaly> FindRepeats(LogEvent[] errors)
    {
        var result = new List<Anomaly>();
        foreach (var group in errors.GroupBy(e => (e.Data.Computer.ToUpperInvariant(),
            e.Data.Provider.ToUpperInvariant(), e.Data.EventId)))
        {
            var a = group.ToArray();
            int left = 0, start = -1, end = -1;
            void Emit()
            {
                var series = a[start..(end + 1)];
                result.Add(new Anomaly(result.Count + 1, Repeat, series, series.Length, "Не менее 5 ошибок за 60 секунд"));
            }
            // Merge only qualifying windows sharing at least one record.
            for (int right = 0; right < a.Length; right++)
            {
                while (!InWindow(a[left].Time, a[right].Time)) left++;
                if (right - left + 1 < 5) continue;
                if (left > end)
                {
                    if (start >= 0) Emit();
                    start = left;
                }
                end = right;
            }
            if (start >= 0) Emit();
        }
        return result;
    }
}
