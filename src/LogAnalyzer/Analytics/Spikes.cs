namespace LogAnalyzer;

public static partial class Detector
{
    public static readonly Rule Spike = new(2, "SPIKE", "Всплеск", 1,
        """{"historyMinutes":30,"minimum":10,"z":3}""");

    public static double? Score(IReadOnlyList<int> history, int current)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (current < 0 || history.Any(x => x < 0)) throw new ArgumentException("Отрицательный счётчик");
        if (history.Count != 30 || current < 10) return null;
        // Exact integer comparison at the Z=3 boundary, population variance.
        decimal sum = history.Sum(x => (decimal)x);
        decimal spread = 30 * history.Sum(x => (decimal)x * x) - sum * sum;
        decimal delta = 30m * current - sum;
        if (spread == 0 || delta <= 0 || delta * delta < 9 * spread) return null;
        return (double)delta / Math.Sqrt((double)spread);
    }

    public static List<Anomaly> Spikes(IEnumerable<LogEvent> events, long offset = 0) =>
        FindSpikes(Prepare(events), offset);

    private static List<Anomaly> FindSpikes(LogEvent[] errors, long offset)
    {
        var result = new List<Anomaly>();
        foreach (var pc in errors.GroupBy(x => x.Data.Computer, StringComparer.OrdinalIgnoreCase))
        {
            var session = pc.First().Source.Session;
            if (session.From is not { } from || session.To is not { } to) continue;
            const long minute = TimeSpan.TicksPerMinute;
            var bins = pc.GroupBy(e => e.Time.UtcTicks / minute).ToDictionary(g => g.Key, g => g.ToArray());
            foreach (var (index, rows) in bins)
            {
                if (rows.Length < 10 || (index - 30) * minute < from.UtcTicks || (index + 1) * minute > to.UtcTicks)
                    continue;
                var history = Enumerable.Range(1, 30).Select(i => bins.GetValueOrDefault(index - i)?.Length ?? 0).ToArray();
                if (Score(history, rows.Length) is double z)
                    result.Add(new Anomaly(offset + result.Count + 1, Spike, rows, z,
                        $"Всплеск за минуту, ошибок {rows.Length}, Z={z:F2}"));
            }
        }
        return result;
    }
}
