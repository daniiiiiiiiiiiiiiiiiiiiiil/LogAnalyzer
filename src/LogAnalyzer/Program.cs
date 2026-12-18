using LogAnalyzer;
using System.Text.Json;

// Use the same encoding for JSON and diagnostics regardless of the Windows code page.
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

static object Run(Batch batch, string path, string name, string search = "")
{
    var session = new AnalysisSession(1, DateTimeOffset.UtcNow, batch.From, batch.To);
    var source = new DataSource(1, session, "JSON", "fixture:" + name);
    return Report.Analyze(source, batch.Events, path, search);
}

static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value,
    new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

try
{
    switch (args)
    {
        case ["work", var database, .. var command]:
            Print(WorkspaceCommands.Run(database, command));
            break;
        case [] or ["examples"]:
            Demo.Examples();
            break;
        case ["demo", var mode, var output] when mode is "repeat" or "spike":
            Print(Run(Demo.Sample(mode), output, mode));
            break;
        case ["json", var file, var destination, ..] when args.Length <= 4:
            Print(Run(Input.ReadJson(file), destination, file, args.ElementAtOrDefault(3) ?? ""));
            break;
        case [var kind, var locator, var from, var to, var target] when kind is "local" or "evtx":
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Журналы доступны на Windows");
            if (kind == "local" && locator is not ("System" or "Application"))
                throw new ArgumentException("Выберите System или Application");
            var session = new AnalysisSession(1, DateTimeOffset.UtcNow, Input.ParseTime(from), Input.ParseTime(to));
            var source = new DataSource(1, session, kind.ToUpperInvariant(), locator);
            Print(Report.Analyze(source, Input.ReadWindows(source), target));
            break;
        default: throw new ArgumentException("examples | demo repeat|spike out.db | json input.json out.db [поиск] | local|evtx канал/файл начало конец out.db");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
