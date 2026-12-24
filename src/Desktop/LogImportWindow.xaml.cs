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

    private void SourceChanged(object sender, RoutedEventArgs e)
    {
        if (WholeFile == null) return;
        WholeFile.Visibility = Channel.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        AdjustPeriod(sender, e);
    }

    private void AdjustPeriod(object sender, RoutedEventArgs e)
    {
        if (DateFields != null)
            DateFields.Visibility = Channel.SelectedIndex == 2 && WholeFile.IsChecked == true
                ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void LoadEvents(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = SessionName.Text.Trim();
            if (name.Length is < 1 or > 100) throw new ArgumentException("Введите название от 1 до 100 символов.");
            bool file = Channel.SelectedIndex == 2;
            bool entire = file && WholeFile.IsChecked == true;
            DateTimeOffset? from = entire ? null : Input.ParseTime(Start.Text);
            DateTimeOffset? to = entire ? null : Input.ParseTime(End.Text);
            var session = new AnalysisSession(1, DateTimeOffset.UtcNow, from, to);
            string[] locators = Channel.SelectedIndex switch
            {
                1 => ["Application"],
                3 => ["System", "Application"],
                _ => ["System"]
            };
            if (file)
            {
                var dialog = new OpenFileDialog { Filter = "Журнал Windows|*.evtx" };
                if (dialog.ShowDialog(this) != true) return;
                locators = [dialog.FileName];
            }
            var sources = locators.Select((path, i) =>
                new DataSource(i + 1, session, file ? "EVTX" : "LOCAL", path)).ToArray();
            IsEnabled = false;
            Error.Text = "Чтение журнала и сохранение событий…";
            DraftId = await Task.Run(() =>
            {
                var rows = sources.SelectMany(Input.ReadWindows).Where(e => session.Contains(e.Time))
                    .OrderBy(e => e.Time).Select((e, i) => e with { RecordNo = i + 1L }).ToArray();
                var start = from ?? (rows.Length == 0 ? session.StartedUtc : rows[0].Time);
                var end = to ?? (rows.Length == 0 ? start.AddSeconds(1) : rows[^1].Time.AddTicks(1));
                using var store = new Workspace(database);
                return store.Create(name, new Batch(start, end, rows));
            });
            Skipped = sources.Sum(s => s.SkippedCount);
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
