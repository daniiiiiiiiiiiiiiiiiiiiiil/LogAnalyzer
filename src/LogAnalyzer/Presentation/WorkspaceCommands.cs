
namespace LogAnalyzer;

public static class WorkspaceCommands
{
    public static object Run(string path, string[] args)
    {
        using var store = new Workspace(path);
        long Id() => long.TryParse(args[1], out var id) && id > 0
            ? id : throw new ArgumentException("Нужен положительный номер сеанса");
        EventFilter Resolve(string[] options) =>
            options is [var item] && item.StartsWith("preset=", StringComparison.Ordinal)
                ? store.LoadFilter(item["preset=".Length..]) : EventFilter.Parse(options);
        switch (args)
        {
            case ["runs"]: return store.Runs();
            case ["report-events", _, ..] when args.Length <= 3:
                return store.ReportEvents(Id(), args.Length == 3 ? long.Parse(args[2]) : null);
            case ["run", _]: return store.Details(Id());
            case ["profile", var keyName]: return store.LoadProfile(keyName);
            case ["import-profile", var newName, var profileFile]: store.ImportProfile(newName, profileFile); break;
            case ["export-profile", var existing, var dest]: store.ExportProfile(existing, dest); break;
            case ["analyze", _, var report, var profile]: return store.Analyze(Id(), report, profile);
            case ["save-profile" or "update-profile", _, var name, var count, var seconds,
                  var minutes, var minimum, var z, .. var criteria]:
                var settings = new DetectionOptions(int.Parse(count), int.Parse(seconds), int.Parse(minutes),
                    int.Parse(minimum), decimal.Parse(z, System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture));
                store.SaveProfile(Id(), name, new(EventFilter.Parse(criteria), settings), args[0] == "update-profile");
                break;
            case ["filters"]: return store.FilterNames();
            case ["save-filter" or "update-filter", _, var titleFilter, .. var fields]:
                bool replace = args[0] == "update-filter";
                var rules = replace ? store.LoadProfile(titleFilter).Detection : new DetectionOptions();
                store.SaveProfile(Id(), titleFilter, new(EventFilter.Parse(fields), rules), replace);
                break;
            case ["delete-filter", var preset]: store.DeleteFilter(preset); break;
            case ["export", _, var mode, var target, .. var exportOptions]:
                return new { Count = store.Export(Id(), mode, target, Resolve(exportOptions)) };
            case ["search", _, .. var options]: return Resolve(options).Apply(store, Id());
            case ["stats", _, .. var filters]: return Resolve(filters).Apply(store, Id()).Summary();
            case ["history", ..] when args.Length <= 3:
                return store.History(args.ElementAtOrDefault(1) ?? "", args.ElementAtOrDefault(2) ?? "");
            case ["import", var title, var file]: return store.Create(title, Input.ReadJson(file));
            case ["list", var term, var state]: return store.Sessions(term, state);
            case ["archived-events", _]: return store.ArchivedEvents(Id());
            case ["archive", _, "--yes"]: store.Archive(Id()); break;
            case ["restore", _, "--yes", ..] when args.Length <= 4: store.Restore(Id(), args.ElementAtOrDefault(3)); break;
            case ["archive" or "restore", ..]: throw new ArgumentException("Для подтверждения укажите --yes после номера сеанса.");
            case ["list", ..] when args.Length <= 2: return store.Sessions(args.ElementAtOrDefault(1) ?? "");
            case ["get", _]: return store.Get(Id());
            case ["rename", _, var name]: store.Rename(Id(), name); break;
            case ["remove", _]: store.Remove(Id()); break;
            case ["events", _, ..] when args.Length <= 4:
                return store.Events(Id(), args.ElementAtOrDefault(2) ?? "", args.Length == 4 ? int.Parse(args[3]) : null);
            case ["event", _, var key]: return store.Event(Id(), long.Parse(key));
            case ["delete", _, var number]: store.Delete(Id(), long.Parse(number)); break;
            case ["add", ..]:
                throw new ArgumentException("Ручное добавление событий отключено. Импортируйте журнал.");
            case ["edit", _, var input]:
                store.Edit(Id(), Input.ReadEvent(input));
                break;
            case ["analyze", _, var output]: return store.Analyze(Id(), output);
            default: throw new ArgumentException("work база.db import|list|get|rename|remove|events|event|edit|delete|analyze");
        }
        return new { Success = true };
    }
}
