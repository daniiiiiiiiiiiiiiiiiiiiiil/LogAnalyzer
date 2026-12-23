namespace LogAnalyzer;

public static partial class Detector
{
    public static double? Score(IReadOnlyList<int> history, int current, DetectionOptions options)
    {
        int n = options.HistoryMinutes;
        ArgumentNullException.ThrowIfNull(history);
        if (current < 0 || history.Any(x => x < 0)) throw new ArgumentException("Отрицательный счётчик");
        if (history.Count != n || current < options.Minimum) return null;
        // Compare squared values at the configured threshold, population variance.
        decimal sum = history.Sum(x => (decimal)x);
        decimal spread = n * history.Sum(x => (decimal)x * x) - sum * sum;
        decimal delta = (decimal)n * current - sum;
        if (spread == 0 || delta <= 0 || delta * delta < options.Z * options.Z * spread) return null;
        return (double)delta / Math.Sqrt((double)spread);
    }

    public static List<Anomaly> Spikes(IEnumerable<LogEvent> events, long offset = 0) =>
        FindSpikes(Prepare(events), offset, new());

    private static List<Anomaly> FindSpikes(LogEvent[] errors, long offset, DetectionOptions options)
    {
        var rule = options.SpikeRule();
        var result = new List<Anomaly>();
        foreach (var pc in errors.GroupBy(x => x.Data.Computer, StringComparer.OrdinalIgnoreCase))
        {
            var session = pc.First().Source.Session;
            if (session.From is not { } from || session.To is not { } to) continue;
            const long minute = TimeSpan.TicksPerMinute;
            var bins = pc.GroupBy(e => e.Time.UtcTicks / minute).ToDictionary(g => g.Key, g => g.ToArray());
            foreach (var (index, rows) in bins)
            {
                if (rows.Length < options.Minimum || (index - options.HistoryMinutes) * minute < from.UtcTicks || (index + 1) * minute > to.UtcTicks)
                    continue;
                var history = Enumerable.Range(1, options.HistoryMinutes).Select(i => bins.GetValueOrDefault(index - i)?.Length ?? 0).ToArray();
                if (Score(history, rows.Length, options) is double z)
                    result.Add(new Anomaly(offset + result.Count + 1, rule, rows, z,
                        $"Всплеск за минуту, ошибок {rows.Length}, Z={z:F2}"));
            }
        }
        return result;
    }
}
