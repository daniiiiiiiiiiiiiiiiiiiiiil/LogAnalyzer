using Microsoft.Win32;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows;

namespace LogAnalyzer.Desktop;

public partial class LogImportWindow : Window
{
    private readonly string database;
    public long DraftId { get; private set; }
    public int Skipped { get; private set; }

    public LogImportWindow(string path, string name)
    {
        InitializeComponent();
        database = path;
        SessionName.Text = name;
        var now = DateTime.UtcNow;
        Start.Text = now.AddHours(-1).ToString("O");
        End.Text = now.ToString("O");
        Closing += (_, e) => e.Cancel = !IsEnabled;
    }

    private async void LoadEvents(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = SessionName.Text.Trim();
            if (name.Length is < 1 or > 100) throw new ArgumentException("Введите название от 1 до 100 символов.");
            var from = Input.ParseTime(Start.Text);
            var to = Input.ParseTime(End.Text);
            var session = new AnalysisSession(1, DateTimeOffset.UtcNow, from, to);
            bool file = Channel.SelectedIndex == 2;
            var locator = Channel.SelectedIndex == 0 ? "System" : "Application";
            if (file)
            {
                var dialog = new OpenFileDialog { Filter = "Журнал Windows|*.evtx" };
                if (dialog.ShowDialog(this) != true) return;
                locator = dialog.FileName;
            }
            var source = new DataSource(1, session, file ? "EVTX" : "LOCAL", locator);
            IsEnabled = false;
            Error.Text = "Чтение журнала и сохранение событий…";
            DraftId = await Task.Run(() =>
            {
                var rows = Input.ReadWindows(source).Where(e => session.Contains(e.Time)).ToArray();
                using var store = new Workspace(database);
                return store.Create(name, new Batch(from, to, rows));
            });
            Skipped = source.SkippedCount;
            IsEnabled = true;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is EventLogException or IOException or ArgumentException or
            UnauthorizedAccessException or System.Security.SecurityException or Microsoft.Data.Sqlite.SqliteException
            or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Error.Text = "Не удалось загрузить журнал. " + ex.Message;
        }
        finally { IsEnabled = true; }
    }
}

public partial class MainWindow
{
    private void WindowsLogs(object sender, RoutedEventArgs e)
    {
        var dialog = new LogImportWindow(database, TitleBox.Text) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        StateFilter.SelectedIndex = 0;
        Run(db =>
        {
            OpenDraft(db, dialog.DraftId);
            Status.Text += $" Пропущено при чтении: {dialog.Skipped}.";
        });
    }
}
