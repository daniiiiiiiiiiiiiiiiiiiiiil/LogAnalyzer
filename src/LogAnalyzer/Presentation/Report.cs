namespace LogAnalyzer;

public record ErrorKey(string Provider, int EventId);
public record ErrorGroup(ErrorKey Key, int Count);
public record Finding(long Id, string Kind, string Computer, DateTimeOffset Start, DateTimeOffset End,
    double Observed, string Reason, int Count);
public record AnalysisResult(int Total, int Visible, int SkippedCount, Dictionary<string, int> Categories,
    ErrorGroup[] Top, Finding[] Findings);

public static class Report
{
    public static AnalysisResult Analyze(DataSource source, IEnumerable<RawEvent> input, string path, string search = "", DetectionOptions? options = null)
    {
        options ??= new();
        var rows = Input.Collect(source, input);
        var found = Detector.Analyze(rows, options);
        var view = rows.Where(x => x.Data.Provider.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            x.Data.Message?.Contains(search, StringComparison.OrdinalIgnoreCase) == true).ToArray();
        var result = new AnalysisResult(rows.Length, view.Length, source.SkippedCount,
            view.GroupBy(x => x.Category.Name).ToDictionary(g => g.Key, g => g.Count()),
            FrequentErrors(view),
            found.Select(a => new Finding(a.Id, a.Rule.Kind, a.Computer, a.Start, a.End,
                a.Observed, a.Reason, a.Links.Count)).ToArray());
        Store.Save(path, source, rows, found, options);
        return result;
    }

    private static ErrorGroup[] FrequentErrors(IEnumerable<LogEvent> view) =>
        view.Where(x => x.IsError)
            .GroupBy(x => (x.Data.Provider.ToUpperInvariant(), x.Data.EventId))
            .Select(g => new ErrorGroup(new(g.First().Data.Provider, g.Key.EventId), g.Count()))
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Key.Provider, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.EventId).Take(10).ToArray();
}
