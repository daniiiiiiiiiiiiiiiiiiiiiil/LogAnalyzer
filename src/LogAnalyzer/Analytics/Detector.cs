namespace LogAnalyzer;

public static partial class Detector
{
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

    public static bool InWindow(DateTimeOffset first, DateTimeOffset last, int seconds = 60)
    {
        if (last < first) throw new ArgumentException("Обратный интервал");
        return (last - first).TotalSeconds <= seconds;
    }

    public static List<Anomaly> Analyze(IEnumerable<LogEvent> events, DetectionOptions options)
    {
        options.Validate();
        var errors = Prepare(events);
        var result = FindRepeats(errors, options);
        result.AddRange(FindSpikes(errors, result.Count, options));
        return result;
    }

    public static List<Anomaly> Repeats(IEnumerable<LogEvent> events) => FindRepeats(Prepare(events), new());

    private static List<Anomaly> FindRepeats(LogEvent[] errors, DetectionOptions options)
    {
        var rule = options.RepeatRule();
        var result = new List<Anomaly>();
        foreach (var group in errors.GroupBy(e => (e.Data.Computer.ToUpperInvariant(),
            e.Data.Provider.ToUpperInvariant(), e.Data.EventId)))
        {
            var a = group.ToArray();
            int left = 0, start = -1, end = -1;
            void Emit()
            {
                var series = a[start..(end + 1)];
                result.Add(new Anomaly(result.Count + 1, rule, series, series.Length, $"Не менее {options.Count} ошибок за {options.Seconds} секунд"));
            }
            // Merge only qualifying windows sharing at least one record.
            for (int right = 0; right < a.Length; right++)
            {
                while (!InWindow(a[left].Time, a[right].Time, options.Seconds)) left++;
                if (right - left + 1 < options.Count) continue;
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
