namespace LogAnalyzer;

public record EventFilter(string Text = "", string Computer = "", string Provider = "",
    int? Code = null, int? Level = null, DateTimeOffset? From = null, DateTimeOffset? To = null,
    string Sort = "number", bool Descending = false, string Category = "")
{
    public static EventFilter Parse(IEnumerable<string> options)
    {
        var fields = new Dictionary<string, string>();
        foreach (var option in options)
        {
            var pair = option.Split('=', 2);
            if (pair.Length != 2 || pair[0] is not ("text" or "pc" or "provider" or "code" or
                "category" or "level" or "from" or "to" or "sort" or "order") || !fields.TryAdd(pair[0], pair[1].Trim()))
                throw new ArgumentException("Неверный или повторный параметр: " + pair[0]);
        }
        string Field(string key) => fields.GetValueOrDefault(key, "");
        int? Number(string key) => Field(key) == "" ? null : int.TryParse(Field(key), out int n)
            ? n : throw new ArgumentException("Введите целое число в поле " + key);
        DateTimeOffset? Time(string key) => Field(key) == "" ? null : Input.ParseTime(Field(key));
        return new(Field("text"), Field("pc"), Field("provider"), Number("code"), Number("level"),
            Time("from"), Time("to"), fields.GetValueOrDefault("sort", "number"),
            Field("order") switch { "desc" => true, "asc" or "" => false, _ => throw new ArgumentException("Порядок asc или desc") }, Field("category"));
    }

    private bool Matches(RawEvent e) =>
        (Category == "" || Category.Equals(e.CategoryName, StringComparison.OrdinalIgnoreCase)) &&
        (Computer == "" || Computer.Equals(e.Computer, StringComparison.OrdinalIgnoreCase)) &&
        (Provider == "" || Provider.Equals(e.Provider, StringComparison.OrdinalIgnoreCase)) &&
        (Code == null || Code == e.EventId) && (Level == null || Level == e.Level) &&
        (From == null || From <= e.Time) && (To == null || e.Time < To) &&
        (Text == "" || new[] { e.Message, e.Computer, e.Provider, e.Channel, e.EventId.ToString() }
            .Any(s => s?.Contains(Text, StringComparison.OrdinalIgnoreCase) == true));

    public void Validate(Draft draft)
    {
        if (Category != "" && !Classifier.Categories.Any(c => c.Name.Equals(Category, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Неизвестная категория");
        if (Level is < 0 or > 255 || Code is < 0 or > 65535)
            throw new ArgumentException("Уровень 0–255, код события 0–65535.");
        if (Sort is not ("time" or "number" or "level" or "code" or "provider" or "pc"))
            throw new ArgumentException("Неизвестное поле сортировки");
        var start = From ?? draft.From;
        var end = To ?? draft.To;
        if (start >= end || start < draft.From || end > draft.To)
            throw new ArgumentException("Период должен лежать внутри сеанса. Начало должно быть раньше конца.");
    }

    public Selection Apply(Workspace store, long id)
    {
        var draft = store.Get(id);
        Validate(draft);
        var start = From ?? draft.From;
        var end = To ?? draft.To;
        var rows = store.Events(id, level: Level).Where(Matches);
        IOrderedEnumerable<RawEvent> Order<T>(Func<RawEvent,T> key, IComparer<T>? comparer = null) =>
            Descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);
        var ordered = Sort switch
        {
            "time" => Order(x => x.Time),
            "number" => Order(x => x.RecordNo),
            "level" => Order(x => x.Level),
            "code" => Order(x => x.EventId),
            "provider" => Order(x => x.Provider, StringComparer.OrdinalIgnoreCase),
            "pc" => Order(x => x.Computer, StringComparer.OrdinalIgnoreCase),
            _ => throw new ArgumentException("Неизвестное поле сортировки")
        };
        return new(start.ToUniversalTime(), end.ToUniversalTime(), ordered.ThenBy(x => x.RecordNo).ToArray());
    }
}

public record Selection(DateTimeOffset From, DateTimeOffset To, RawEvent[] Rows)
{
    public static string Category(RawEvent e) => e.CategoryName;

    public static IEnumerable<ErrorGroup> Group(IEnumerable<RawEvent> rows) =>
        rows.GroupBy(x => (x.Provider.ToUpperInvariant(), x.EventId))
            .Select(g => new ErrorGroup(new(g.First().Provider, g.Key.EventId), g.Count()))
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Key.Provider, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.EventId);

    public Statistics Summary()
    {
        var metrics = new Dictionary<string, int>
        {
            ["Всего"] = Rows.Length,
            ["Критические"] = Rows.Count(x => x.Severity == 1),
            ["Ошибки"] = Rows.Count(x => x.Severity == 2),
            ["Предупреждения"] = Rows.Count(x => x.Severity == 3),
            ["Информация"] = Rows.Count(x => x.Severity == 4),
            ["Компьютеры"] = Rows.DistinctBy(x => x.Computer, StringComparer.OrdinalIgnoreCase).Count(),
            ["Поставщики"] = Rows.DistinctBy(x => x.Provider, StringComparer.OrdinalIgnoreCase).Count()
        };
        var categories = Rows.GroupBy(Category).OrderByDescending(g => g.Count())
            .ToDictionary(g => g.Key, g => g.Count());
        // Keep zero buckets but bound memory for long periods.
        long minutes = (long)Math.Ceiling((To - From).TotalMinutes);
        long step = Math.Max(1, (minutes + 59) / 60);
        var errors = new Dictionary<string, int>();
        if (Rows.Length != 0)
        {
            var groups = Rows.Where(e => e.Severity is 1 or 2)
                .GroupBy(e => (e.Time - From).Ticks / TimeSpan.TicksPerMinute / step)
                .ToDictionary(g => g.Key, g => g.Count());
            for (long i = 0; i * step < minutes; i++)
                errors[From.AddMinutes(i * step).ToString("u")] = groups.GetValueOrDefault(i);
        }
        return new(From, To, metrics, categories, step, errors, Group(Rows).ToArray(),
            Group(Rows.Where(x => x.Severity is 1 or 2)).Take(10).ToArray());
    }
}

public record Statistics(DateTimeOffset From, DateTimeOffset To, Dictionary<string,int> Metrics,
    Dictionary<string,int> Categories, long StepMinutes, Dictionary<string,int> Errors, ErrorGroup[] Groups, ErrorGroup[] Top);
