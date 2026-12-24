using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LogAnalyzer.Desktop;

public partial class MainWindow
{
    private static readonly string[] SortKeys = ["number", "time", "level", "code", "provider", "pc"];

    private EventFilter Filters() => EventFilter.Parse([
        "category=" + (CategoryBox.SelectedIndex > 0 ? CategoryBox.SelectedItem : ""),
        "text=" + Term.Text, "pc=" + PcFilter.Text, "provider=" + SourceFilter.Text,
        "code=" + CodeFilter.Text, "level=" + LevelFilter.Text,
        "from=" + FromBox.Text, "to=" + ToBox.Text, "sort=" + SortKeys[SortField.SelectedIndex],
        Reverse.IsChecked == true ? "order=desc" : "order=asc"
    ]);

    private void ClearFilters()
    {
        Preset.Text = "";
        loadedProfile = null;
        detection = new();
        foreach (var box in new[] { Term, PcFilter, SourceFilter, CodeFilter, LevelFilter }) box.Clear();
        FromBox.Text = current.From.ToString("O");
        ToBox.Text = current.To.ToString("O");
        CategoryBox.SelectedIndex = 0;
        SortField.SelectedIndex = 0;
        Reverse.IsChecked = false;
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        ClearFilters();
        Filter(sender, e);
    }

    private void SwitchView(bool summary)
    {
        Charts.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
        Editor.Visibility = summary ? Visibility.Collapsed : Visibility.Visible;
        ExportMode.SelectedIndex = summary ? 2 : 0;
    }

    private void ShowStats(object sender, RoutedEventArgs e) => Run(db =>
    {
        var selection = Filters().Apply(db, current.Id);
        Draw(selection.Summary());
        SwitchView(true);
        Status.Text = $"Найдено записей: {selection.Rows.Length}";
    });

    private void ShowRows(object sender, RoutedEventArgs e) => Run(db =>
    {
        LoadRows(db);
        SwitchView(false);
    });

    private void Draw(Statistics summary)
    {
        Cards.Children.Clear();
        foreach (var (key, value) in summary.Metrics)
            Cards.Children.Add(new TextBlock
            {
                Text = $"{key}\n{value}", Background = Brushes.White, Foreground = Brushes.DarkSlateBlue,
                Margin = new Thickness(3), Padding = new Thickness(10), FontSize = 16
            });
        TimelineTitle.Text = $"Ошибки и критические · шаг {summary.StepMinutes} мин";
        Bars(CategoryBars, summary.Categories, Brushes.Teal);
        GroupTitle.Text = $"Все события · групп: {summary.Groups.Length} · записей: {summary.Groups.Sum(x => x.Count)}";
        Groups.ItemsSource = summary.Groups;
        Bars(TopBars, summary.Top.Select(g => new KeyValuePair<string,int>($"{g.Key.Provider} / {g.Key.EventId}", g.Count)).ToArray(), Brushes.DarkSlateBlue);
        Bars(TimeBars, summary.Errors, Brushes.SteelBlue);
    }

    private static void Bars(StackPanel target, IReadOnlyCollection<KeyValuePair<string,int>> values, Brush color)
    {
        target.Children.Clear();
        if (values.Count == 0) target.Children.Add(new TextBlock { Text = "Нет данных для графика" });
        int max = Math.Max(1, values.Select(x => x.Value).DefaultIfEmpty().Max());
        foreach (var (name, value) in values)
        {
            var line = new DockPanel { Margin = new Thickness(0, 5, 6, 5) };
            line.Children.Add(new TextBlock { Text = name, ToolTip = name, TextTrimming = TextTrimming.CharacterEllipsis, Width = 172 });
            var count = new TextBlock { Text = value.ToString(), Width = 65, TextAlignment = TextAlignment.Right };
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(new ProgressBar { Maximum = max, Value = value, Foreground = color, Height = 14 });
            target.Children.Add(line);
        }
    }

    private void Export(object sender, RoutedEventArgs e) => Run(db =>
    {
        string mode = ExportMode.SelectedIndex switch { 1 => "all", 2 => "stats", _ => "view" };
        var label = mode switch { "all" => "весь сеанс", "stats" => "статистика", _ => "выборка" };
        var dialog = new SaveFileDialog { Title = $"Экспорт CSV · {label}", FileName = $"{mode}-{current.Id}.csv", Filter = "CSV UTF-8|*.csv", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        if (mode != "all") LoadRows(db);
        int count = db.Export(current.Id, mode, dialog.FileName, mode == "all" ? new() : Filters());
        Status.Text = $"CSV сохранён. Событий: {count}. {dialog.FileName}";
    });

    private void History(object sender, RoutedEventArgs e) => new AuditWindow(database) { Owner = this }.ShowDialog();
}
