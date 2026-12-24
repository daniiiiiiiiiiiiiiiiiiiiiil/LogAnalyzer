using System.Windows;
using Microsoft.Win32;

namespace LogAnalyzer.Desktop;

public partial class MainWindow
{
    private DetectionOptions detection = new();
    private string? loadedProfile;

    private void EditRules(object sender, RoutedEventArgs e)
    {
        var dialog = new RulesWindow(detection) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        detection = dialog.Options;
        Status.Text = $"Повторы: {detection.Count} за {detection.Seconds} с. Всплески: от {detection.Minimum}, Z ≥ {detection.Z}, история {detection.HistoryMinutes} мин.";
    }

    private void ImportPreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var dialog = new OpenFileDialog { Title = "Импорт профиля анализа из JSON", Filter = "Профиль JSON|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var name = Preset.Text.Trim();
        if (name.Length == 0) name = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
        db.ImportProfile(name, dialog.FileName);
        RefreshPresets(db, name);
        Status.Text = $"Профиль «{name}» импортирован. Нажмите «Загрузить».";
    });

    private void ExportPreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var dialog = new SaveFileDialog { Title = "Экспорт сохранённого профиля в JSON", Filter = "Профиль JSON|*.json", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        db.ExportProfile(Preset.Text, dialog.FileName);
        Status.Text = "Сохранённый профиль экспортирован.";
    });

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
        if (replace && !ConfirmPreset($"Заменить профиль «{name}» текущими условиями?")) return;
        db.SaveProfile(current.Id, name, new(filter, detection), replace);
        loadedProfile = name;
        RefreshPresets(db, name);
        Status.Text = $"Профиль «{name}» сохранён.";
    });

    private void LoadPreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var profile = db.LoadProfile(Preset.Text);
        var filter = profile.Filter;
        filter.Validate(current);
        detection = profile.Detection;
        loadedProfile = Preset.Text.Trim();
        CategoryBox.SelectedIndex = 1 + Array.FindIndex(Classifier.Categories,
            c => c.Name.Equals(filter.Category, StringComparison.OrdinalIgnoreCase));
        Term.Text = filter.Text;
        PcFilter.Text = filter.Computer;
        SourceFilter.Text = filter.Provider;
        CodeFilter.Text = filter.Code?.ToString() ?? "";
        LevelFilter.Text = filter.Level?.ToString() ?? "";
        FromBox.Text = (filter.From ?? current.From).ToString("O");
        ToBox.Text = (filter.To ?? current.To).ToString("O");
        SortField.SelectedIndex = Array.IndexOf(SortKeys, filter.Sort);
        Reverse.IsChecked = filter.Descending;
        LoadRows(db, $"Профиль применён. Серия от {detection.Count} за {detection.Seconds} с, Z ≥ {detection.Z}. ");
    });

    private void DeletePreset(object sender, RoutedEventArgs e) => Run(db =>
    {
        var name = Preset.Text.Trim();
        if (name.Length == 0) throw new ArgumentException("Выберите профиль для удаления.");
        if (!ConfirmPreset($"Удалить профиль «{name}» из рабочей базы?")) return;
        db.DeleteFilter(name);
        loadedProfile = null;
        RefreshPresets(db);
        Status.Text = "Профиль удалён. Текущие условия оставлены без изменений.";
    });

    private bool ConfirmPreset(string message) => MessageBox.Show(this, message, "Сохранённые профили",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
