namespace LogAnalyzer;

public static class Report
{
    public static object Analyze(DataSource source, IEnumerable<RawEvent> input, string path, string search = "")
    {
        var rows = Input.Collect(source, input);
        var found = Detector.Repeats(rows);
        found.AddRange(Detector.Spikes(rows, found.Count));
        var view = rows.Where(x => x.Data.Provider.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            x.Data.Message?.Contains(search, StringComparison.OrdinalIgnoreCase) == true).ToArray();
        var summary = new
        {
            Total = rows.Length,
            Visible = view.Length,
            source.SkippedCount,
            Categories = view.GroupBy(x => x.Category.Name).ToDictionary(g => g.Key, g => g.Count()),
            Top = view.Where(x => x.IsError).GroupBy(x => new { x.Data.Provider, x.Data.EventId })
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Provider).ThenBy(g => g.Key.EventId)
                .Take(10).Select(g => new { g.Key, Count = g.Count() }).ToArray(),
            Findings = found.Select(a => new { a.Id, a.Rule.Kind, a.Computer, a.Start, a.End, a.Observed, a.Reason, Count = a.Links.Count }).ToArray()
        };
        Store.Save(path, source, rows, found);
        return summary;
    }
}
