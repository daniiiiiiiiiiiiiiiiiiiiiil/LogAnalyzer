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

    private void OpenSnapshot(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not RunInfo row) return;
        try
        {
            long? finding = (FindingBox.SelectedItem as ComboBoxItem)?.Tag as long?;
            MainWindow.ViewRows(this, $"Отчёт №{row.Id} · {FindingBox.Text}", store.ReportEvents(row.Id, finding));
        }
        catch (Exception ex) when (ex is System.IO.IOException or Microsoft.Data.Sqlite.SqliteException
            or ArgumentException or KeyNotFoundException or FormatException or InvalidCastException)
        {
            MessageBox.Show(this, ex.Message, "Не удалось открыть отчёт");
        }
    }

    private void SelectRun(object sender, SelectionChangedEventArgs e)
    {
        SnapshotButton.IsEnabled = false;
        FindingBox.Items.Clear();
        Details.Clear();
        if (List.SelectedItem is not RunInfo row) return;
        try
        {
            DisplayRun(row);
            SnapshotButton.IsEnabled = row.Status == "DONE";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException
            or ArgumentException or KeyNotFoundException or FormatException or InvalidCastException or OverflowException)
        {
            Details.Text = "Не удалось прочитать данные запуска. " + ex.Message;
        }
    }

    private void DisplayRun(RunInfo row)
    {
        var detail = store.Details(row.Id);
        if (detail.Settings?.Filter == null || detail.Settings.Detection == null ||
            detail.Result is { } data && (data.Categories == null || data.Top == null || data.Findings == null ||
                data.Top.Any(g => g?.Key == null) || data.Findings.Any(a => a == null)))
            throw new ArgumentException("Повреждена структура записи.");
        FindingBox.Items.Add("Все события");
        FindingBox.SelectedIndex = 0;
        var f = detail.Settings.Filter;
        var d = detail.Settings.Detection;
        var text = new StringBuilder()
            .AppendLine($"Сеанс №{row.SessionId} · {row.Session} · Завершение: {row.Finished ?? "нет отметки"}")
            .AppendLine($"Файл: {row.Path}")
            .AppendLine($"Период: [{f.From:O}, {f.To:O})")
            .AppendLine($"Категория: {f.Category} | Поиск: {f.Text} | ПК: {f.Computer} | Поставщик: {f.Provider} | Код: {f.Code} | Уровень: {f.Level}")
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
            {
                FindingBox.Items.Add(new ComboBoxItem { Tag = a.Id, Content = $"№{a.Id} · {a.Kind} · {a.Computer} · {a.Count} зап." });
                text.AppendLine($"#{a.Id} {a.Start:O} — {a.End:O} · {a.Computer} · {a.Reason} · записей {a.Count}, значение {a.Observed}");
            }
        }
        Details.Text = text.ToString();
        Details.ScrollToHome();
    }
}
