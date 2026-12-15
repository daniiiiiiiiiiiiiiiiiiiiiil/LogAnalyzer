namespace LogAnalyzer;

public static class Demo
{
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static RawEvent[] Series(params int[] seconds) => seconds.Select((s, i) =>
        new RawEvent(i + 1, Start.AddSeconds(s), "PC", "Display", 4101, 2, Message: "Display timeout")).ToArray();

    public static void Examples()
    {
        foreach (var rows in new[] { Series(0, 12, 23, 38, 53), Series(0, 1, 2, 3), Series(60, 0, 10, 20, 30) })
        {
            var session = new AnalysisSession(1, Start, Start, Start.AddHours(1));
            var source = new DataSource(1, session, "EVTX", "demo.evtx");
            var events = rows.Select(r => Classifier.Create(r.RecordNo, source, r)).ToArray();
            var found = Detector.Repeats(events);
            session.Finish();
            Console.WriteLine($"{string.Join(",", rows.Select(r => (r.Time - Start).TotalSeconds))} с — серий {found.Count}");
        }
    }

    public static Batch Sample(string mode)
    {
        if (mode == "repeat") return new(Start, Start.AddHours(1), Series(0, 12, 23, 38, 53));
        if (mode != "spike") throw new ArgumentException("Неизвестный сценарий");
        var rows = new List<RawEvent>();
        for (int minute = 0; minute <= 30; minute++)
        {
            int count = minute == 30 ? 10 : minute % 2 == 0 ? 2 : 6;
            for (int n = 0; n < count; n++)
                rows.Add(new RawEvent(rows.Count + 1, Start.AddMinutes(minute).AddSeconds(n),
                    "PC", "DNS Client Events", 1014 + n, 2));
        }
        return new(Start, Start.AddMinutes(31), rows.ToArray());
    }
}
