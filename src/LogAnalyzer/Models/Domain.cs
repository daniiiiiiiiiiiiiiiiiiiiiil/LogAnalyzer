namespace LogAnalyzer;

public sealed class AnalysisSession(long id, DateTimeOffset started, DateTimeOffset? from, DateTimeOffset? to)
{
    public long Id { get; } = id > 0 ? id : throw new ArgumentException("Неверный номер сеанса");
    public DateTimeOffset StartedUtc { get; } = started.ToUniversalTime();
    public DateTimeOffset? From { get; } = from?.ToUniversalTime();
    public DateTimeOffset? To { get; } = to <= from ? throw new ArgumentException("Пустой период") : to?.ToUniversalTime();
    public string Status { get; private set; } = "OPEN";
    public bool Contains(DateTimeOffset t) => !(t < From || t >= To);
    public void RequireOpen()
    {
        if (Status != "OPEN") throw new InvalidOperationException("Сеанс уже завершён");
    }
    public void Finish() { RequireOpen(); Status = "DONE"; }
}

public sealed class DataSource(long id, AnalysisSession session, string kind, string locator)
{
    public long Id { get; } = id > 0 ? id : throw new ArgumentException("Неверный источник");
    public AnalysisSession Session { get; } = session ?? throw new ArgumentNullException(nameof(session));
    public string Kind { get; } = kind is "EVTX" or "LOCAL" or "DRAFT" or "JSON" ? kind : throw new ArgumentException("Тип источника");
    public string Locator { get; } = string.IsNullOrWhiteSpace(locator) ? throw new ArgumentException("Пустой путь") : locator;
    private readonly List<string> errors = [];
    public IReadOnlyList<string> Errors => errors.AsReadOnly();
    public int SkippedCount => errors.Count;
    public void Skip(string reason)
    {
        Session.RequireOpen();
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        errors.Add(reason);
    }
}

public sealed record Category(int Id, string Name);
public sealed record Rule(int Id, string Kind, string Name, int Version, string ParametersJson);
public sealed record RawEvent(long RecordNo, DateTimeOffset Time, string Computer, string Provider,
    int EventId, int Level, string Channel = "System", string? Message = null, long? WindowsRecordId = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string CategoryName => Classifier.Resolve(Classifier.Match(this)).Name;
    [System.Text.Json.Serialization.JsonIgnore]
    public int Severity => Classifier.Severity(this);

    public void Validate()
    {
        if (RecordNo <= 0 || WindowsRecordId < 0 || Time == default || EventId is < 0 or > 65535 ||
            Level is < 0 or > 255) throw new ArgumentException("Недопустимые поля события");
        ArgumentException.ThrowIfNullOrWhiteSpace(Computer);
        ArgumentException.ThrowIfNullOrWhiteSpace(Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(Channel);
    }
}

public sealed record LogEvent(long Key, DataSource Source, RawEvent Data, Category Category, Rule? ClassRule)
{
    public int Severity => Classifier.Severity(Data);
    public bool IsError => Severity is 1 or 2;
    public DateTimeOffset Time => Data.Time.ToUniversalTime();
    public void Validate()
    {
        Data.Validate();
        if (Key <= 0 || !Source.Session.Contains(Time) || ClassRule is { Kind: not "CLASS" })
            throw new ArgumentException("Событие не принадлежит выборке");
    }
}

public sealed record AnomalyEvent(long AnomalyId, long EventKey);
public sealed class Anomaly
{
    public long Id { get; }
    public Rule Rule { get; }
    public string Computer { get; }
    public long SessionId { get; }
    public DateTimeOffset Start { get; }
    public DateTimeOffset End { get; }
    public double Observed { get; }
    public string Reason { get; }
    public IReadOnlyList<AnomalyEvent> Links { get; }

    public Anomaly(long id, Rule rule, IReadOnlyList<LogEvent> items, double value, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (id <= 0 || rule.Kind is not ("REPEAT" or "SPIKE") || items.Count == 0 || !double.IsFinite(value))
            throw new ArgumentException("Некорректная аномалия");
        Id = id; Rule = rule; Reason = reason; Observed = value;
        Computer = items[0].Data.Computer;
        SessionId = items[0].Source.Session.Id;
        if (items.Any(e => e.Source.Session.Id != SessionId ||
            !StringComparer.OrdinalIgnoreCase.Equals(e.Data.Computer, Computer)) ||
            items.Select(e => e.Key).Distinct().Count() != items.Count)
            throw new ArgumentException("Несовместимые события");
        Start = items.Min(e => e.Time);
        End = items.Max(e => e.Time);
        Links = Array.AsReadOnly(items.Select(e => new AnomalyEvent(id, e.Key)).ToArray());
    }
}
