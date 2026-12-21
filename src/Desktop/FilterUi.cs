using System.Windows;

namespace LogAnalyzer.Desktop;

public partial class MainWindow
{
    private void RefreshPresets(Workspace db, string name = "")
    {
        Preset.ItemsSource = db.FilterNames();
        Preset.Text = name;
    }

    private void SavePreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var name = Preset.Text.Trim();
        var filter = Filters();
        filter.Validate(current);
        bool replace = db.FilterNames().Contains(name, StringComparer.OrdinalIgnoreCase);
        if (replace && !ConfirmPreset($"Заменить фильтр «{name}» текущими условиями?")) return;
        db.SaveFilter(current.Id, name, filter, replace);
        RefreshPresets(db, name);
        Status.Text = $"Фильтр «{name}» сохранён.";
    });

    private void LoadPreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var filter = db.LoadFilter(Preset.Text);
        filter.Validate(current);
        Term.Text = filter.Text;
        PcFilter.Text = filter.Computer;
        SourceFilter.Text = filter.Provider;
        CodeFilter.Text = filter.Code?.ToString() ?? "";
        LevelFilter.Text = filter.Level?.ToString() ?? "";
        FromBox.Text = (filter.From ?? current.From).ToString("O");
        ToBox.Text = (filter.To ?? current.To).ToString("O");
        SortField.SelectedIndex = Array.IndexOf(SortKeys, filter.Sort);
        Reverse.IsChecked = filter.Descending;
        LoadRows(db, "Фильтр применён. ");
    });

    private void DeletePreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var name = Preset.Text.Trim();
        if (name.Length == 0) throw new ArgumentException("Выберите фильтр для удаления.");
        if (!ConfirmPreset($"Удалить фильтр «{name}» из рабочей базы?")) return;
        db.DeleteFilter(name);
        RefreshPresets(db);
        Status.Text = "Фильтр удалён. Текущие условия оставлены без изменений.";
    });

    private bool ConfirmPreset(string message) => MessageBox.Show(this, message, "Сохранённые фильтры",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
