
namespace LogAnalyzer;

public static class WorkspaceCommands
{
    public static object Run(string path, string[] args)
    {
        using var store = new Workspace(path);
        long Id() => long.TryParse(args[1], out var id) && id > 0
            ? id : throw new ArgumentException("Нужен положительный номер сеанса");
        switch (args)
        {
            case ["export", _, var mode, var target, .. var exportOptions]:
                return new { Count = store.Export(Id(), mode, target, EventFilter.Parse(exportOptions)) };
            case ["search", _, .. var options]: return EventFilter.Parse(options).Apply(store, Id());
            case ["stats", _, .. var filters]: return EventFilter.Parse(filters).Apply(store, Id()).Summary();
            case ["history", ..] when args.Length <= 3:
                return store.History(args.ElementAtOrDefault(1) ?? "", args.ElementAtOrDefault(2) ?? "");
            case ["import", var title, var file]: return store.Create(title, Input.ReadJson(file));
            case ["list", ..] when args.Length <= 2: return store.Sessions(args.ElementAtOrDefault(1) ?? "");
            case ["get", _]: return store.Get(Id());
            case ["rename", _, var name]: store.Rename(Id(), name); break;
            case ["remove", _]: store.Remove(Id()); break;
            case ["events", _, ..] when args.Length <= 4:
                return store.Events(Id(), args.ElementAtOrDefault(2) ?? "", args.Length == 4 ? int.Parse(args[3]) : null);
            case ["event", _, var key]: return store.Event(Id(), long.Parse(key));
            case ["delete", _, var number]: store.Delete(Id(), long.Parse(number)); break;
            case ["add" or "edit", _, var input]:
                var row = Input.ReadEvent(input);
                if (args[0] == "add") store.Add(Id(), row);
                else store.Edit(Id(), row);
                break;
            case ["analyze", _, var output]: return store.Analyze(Id(), output);
            default: throw new ArgumentException("work база.db import|list|get|rename|remove|events|event|add|edit|delete|analyze");
        }
        return new { Success = true };
    }
}
