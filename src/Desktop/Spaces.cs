using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace LogAnalyzer.Desktop;

public partial class MainWindow
{
    private string database = "";
    private string LastSpace => Path.Combine(directory, "last-workspace.txt");

    private void InitializeSpace()
    {
        database = Path.Combine(directory, "work.db");
        try
        {
            Directory.CreateDirectory(directory);
            string previous = File.Exists(LastSpace) ? File.ReadAllText(LastSpace) : "";
            if (File.Exists(previous)) database = previous;
            Title = "LogAnalyzer · " + database;
            Run(db => LoadSessions(db));
            if (previous != "" && previous != database)
                Status.Text = "Последняя база недоступна. Открыта стандартная work.db.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void NewSpace(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Рабочая база SQLite|*.db", OverwritePrompt = false };
        if (dialog.ShowDialog(this) == true) SwitchSpace(dialog.FileName, true);
    }

    private void OpenSpace(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Рабочая база SQLite|*.db" };
        if (dialog.ShowDialog(this) == true) SwitchSpace(dialog.FileName, false);
    }

    private void SwitchSpace(string path, bool create)
    {
        if (EventsPage.IsVisible && MessageBox.Show(this,
            "При переходе несохранённые изменения формы будут потеряны. Продолжить?",
            "Смена рабочего пространства", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            if (create)
            {
                using var empty = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            }
            using var next = new Workspace(path);
            var items = next.Sessions();
            File.WriteAllText(LastSpace, path);
            database = path;
            Title = "LogAnalyzer · " + path;
            StateFilter.SelectedIndex = 0;
            Query.Clear();
            TitleBox.Clear();
            Rows.ItemsSource = null;
            Preset.ItemsSource = null;
            Sessions.ItemsSource = items;
            EventsPage.Visibility = Visibility.Collapsed;
            SessionsPage.Visibility = Visibility.Visible;
            Status.Text = $"Открыта база {path}. Сеансов: {items.Count}.";
        }
        catch (SqliteException) { Status.Text = "Не удалось открыть рабочую базу. Проверьте формат и доступ."; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void ShowRuns(object sender, RoutedEventArgs e) => Run(db =>
        new RunsWindow(db) { Owner = this }.ShowDialog());
}
