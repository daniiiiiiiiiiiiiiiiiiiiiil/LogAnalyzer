using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace LogAnalyzer.Desktop;

public partial class RunsWindow : Window
{
    private readonly Workspace store;

    public RunsWindow(Workspace db)
    {
        InitializeComponent();
        store = db;
        var runs = db.Runs();
        Header.Text = runs.Count == 0 ? "Анализ ещё не запускался" : $"Запусков: {runs.Count}";
        List.ItemsSource = runs;
        if (runs.Count > 0) List.SelectedIndex = 0;
    }

    private void SelectRun(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not RunInfo row) return;
        var detail = store.Details(row.Id);
        var f = detail.Settings.Filter;
        var d = detail.Settings.Detection;
        var text = new StringBuilder()
            .AppendLine($"Сеанс №{row.SessionId} · {row.Session} · Завершение: {row.Finished ?? "нет отметки"}")
            .AppendLine($"Файл: {row.Path}")
            .AppendLine($"Период: [{f.From:O}, {f.To:O})")
            .AppendLine($"Поиск: {f.Text} | ПК: {f.Computer} | Поставщик: {f.Provider} | Код: {f.Code} | Уровень: {f.Level}")
            .AppendLine($"Сортировка: {f.Sort} {(f.Descending ? "↓" : "↑")}")
            .AppendLine($"Серия: от {d.Count} за {d.Seconds} с. Всплеск: история {d.HistoryMinutes} мин, минимум {d.Minimum}, Z ≥ {d.Z}.");
        if (row.Error != null) text.AppendLine(row.Error);
        if (detail.Result is { } result)
        {
            text.AppendLine(string.Join(", ", result.Categories.Select(c => $"{c.Key}: {c.Value}")));
            text.AppendLine("Частые ошибки:");
            foreach (var group in result.Top)
                text.AppendLine($"{group.Key.Provider} {group.Key.EventId} — {group.Count}");
            text.AppendLine("Аномалии:");
            foreach (var a in result.Findings)
                text.AppendLine($"#{a.Id} {a.Start:O} — {a.End:O} · {a.Computer} · {a.Reason} · записей {a.Count}, значение {a.Observed}");
        }
        Details.Text = text.ToString();
        Details.ScrollToHome();
    }
}
