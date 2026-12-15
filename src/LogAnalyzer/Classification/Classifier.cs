using System.Text.Json;

namespace LogAnalyzer;

public static class Classifier
{
    public static readonly Category[] Categories = new[] {"Оборудование", "Система", "Драйверы",
        "Приложения", "Службы", "Сеть", "Прочее"}.Select((string name, int i) => new Category(i + 1, name)).ToArray();
    private static readonly Dictionary<string, int> Providers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WHEA-Logger"] = 1,
        ["Disk"] = 1,
        ["Kernel-Power"] = 2,
        ["Display"] = 3,
        ["Kernel-PnP"] = 3,
        ["Application Error"] = 4,
        ["Application Hang"] = 4,
        [".NET Runtime"] = 4,
        ["Service Control Manager"] = 5,
        ["DNS Client Events"] = 6,
        ["DNS-Client"] = 6,
        ["Dhcp-Client"] = 6,
        ["TCPIP"] = 6,
        ["NDIS"] = 6
    };
    public static readonly Rule[] Rules = Providers.Select((p, i) =>
        new Rule(100 + i, "CLASS", p.Key, 1, JsonSerializer.Serialize(new { provider = p.Key, category = p.Value }))).ToArray();

    public static Rule? Match(string provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        const string prefix = "Microsoft-Windows-";
        var name = provider.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? provider[prefix.Length..] : provider;
        return Rules.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static Category Resolve(Rule? rule)
    {
        if (rule == null) return Categories[^1];
        if (!Providers.TryGetValue(rule.Name, out int id)) throw new KeyNotFoundException("Правило не найдено");
        return Categories[id - 1];
    }

    public static LogEvent Create(long key, DataSource source, RawEvent data)
    {
        source.Session.RequireOpen();
        data.Validate();
        var rule = Match(data.Provider);
        var item = new LogEvent(key, source, data, Resolve(rule), rule);
        item.Validate();
        return item;
    }
}
