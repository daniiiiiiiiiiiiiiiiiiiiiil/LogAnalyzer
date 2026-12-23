using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Desktop;

public partial class MainWindow : Window
{
    private readonly string directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LogAnalyzer");
    private Draft current = null!;
    private Draft Selected => Sessions.SelectedItem as Draft
        ?? throw new ArgumentException("Выберите сеанс в таблице");

    public MainWindow()
    {
        InitializeComponent();
        InitializeSpace();
    }

    private void Run(Action<Workspace> action)
    {
        try
        {
            Directory.CreateDirectory(directory);
            using var db = new Workspace(database);
            action(db);
        }
        catch (JsonException) { Status.Text = "Проверьте структуру JSON и часовые пояса дат."; }
        catch (SqliteException) { Status.Text = "Ошибка SQLite. Проверьте файл базы, права записи и блокировки."; }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException or IOException or UnauthorizedAccessException)
        {
            Status.Text = e.Message;
        }
    }

    private void LoadSessions(Workspace db, string prefix = "")
    {
        var state = StateFilter.SelectedIndex switch { 1 => "archived", 2 => "all", _ => "active" };
        var items = db.Sessions(Query.Text, state);
        Sessions.ItemsSource = items;
        Status.Text = prefix + (items.Count == 0 ? "Нет сеансов по выбранным условиям." : $"Сеансов: {items.Count}");
    }

    private void SelectSession(object sender, SelectionChangedEventArgs e)
    {
        var draft = Sessions.SelectedItem as Draft;
        ArchiveButton.IsEnabled = RemoveButton.IsEnabled = RenameButton.IsEnabled =
            draft is { ArchivedUtc: null };
        RestoreButton.IsEnabled = draft?.ArchivedUtc != null;
        TitleBox.Text = draft?.Name ?? "";
    }

    private void Search(object sender, RoutedEventArgs e) => Run(db => LoadSessions(db));

    private void Create(object sender, RoutedEventArgs e) => Run(db =>
    {
        DateTimeOffset today = DateTime.UtcNow.Date;
        OpenDraft(db, db.Create(TitleBox.Text, new Batch(today, today.AddDays(1), [])));
    });

    private void Import(object sender, RoutedEventArgs e) => Run(db =>
    {
        var dialog = new OpenFileDialog { Filter = "События JSON|*.json" };
        if (dialog.ShowDialog(this) == true)
            OpenDraft(db, db.Create(TitleBox.Text, Input.ReadJson(dialog.FileName)));
    });

    private void Rename(object sender, RoutedEventArgs e) => Run(db =>
    {
        db.Rename(Selected.Id, TitleBox.Text);
        Query.Clear();
        LoadSessions(db, "Название изменено. ");
    });

    private void Remove(object sender, RoutedEventArgs e) => Run(db =>
    {
        var draft = Selected;
        if (MessageBox.Show(this, $"Удалить «{draft.Name}» и все события?", "Удаление",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        db.Remove(draft.Id);
        LoadSessions(db, "Сеанс удалён. ");
    });

    private void Open(object sender, RoutedEventArgs e) => Run(db =>
    {
        if (Selected.ArchivedUtc == null) OpenDraft(db, Selected.Id);
        else ViewRows(this, $"Архив · {Selected.Name}", db.ArchivedEvents(Selected.Id));
    });

    private void OpenDraft(Workspace db, long id)
    {
        current = db.Get(id);
        StateFilter.SelectedIndex = 0;
        RefreshPresets(db);
        ClearFilters();
        SwitchView(false);
        Period.Text = $"{current.Name}   •   [{current.From:O}, {current.To:O})";
        LoadRows(db);
        SessionsPage.Visibility = Visibility.Collapsed;
        EventsPage.Visibility = Visibility.Visible;
    }

    private void Back(object sender, RoutedEventArgs e)
    {
        Query.Clear();
        EventsPage.Visibility = Visibility.Collapsed;
        SessionsPage.Visibility = Visibility.Visible;
        Search(sender, e);
    }

    private void LoadRows(Workspace db, string prefix = "")
    {
        var selection = Filters().Apply(db, current.Id);
        var rows = selection.Rows;
        if (Charts.IsVisible) Draw(selection.Summary());
        Rows.ItemsSource = rows;
        ResetEditor();
        Status.Text = prefix + (rows.Length == 0 ? "Найдено 0 записей. Измените условия или сбросьте фильтры." : $"Записей: {rows.Length}");
    }

    private void Filter(object sender, RoutedEventArgs e) => Run(db => LoadRows(db));

    private void ResetEditor()
    {
        Rows.SelectedItem = null;
        Number.IsReadOnly = false;
        Number.Clear();
        TimeBox.Text = current.From.ToString("O");
        Computer.Clear();
        Provider.Clear();
        Code.Clear();
        Level.Text = "2";
        Description.Clear();
    }

    private void NewRow(object sender, RoutedEventArgs e) => ResetEditor();

    private void SelectRow(object sender, SelectionChangedEventArgs e)
    {
        if (Rows.SelectedItem is not RawEvent row) return;
        Number.IsReadOnly = true;
        Number.Text = row.RecordNo.ToString();
        TimeBox.Text = row.Time.ToString("O");
        Computer.Text = row.Computer;
        Provider.Text = row.Provider;
        Code.Text = row.EventId.ToString();
        Level.Text = row.Level.ToString();
        Description.Text = row.Message ?? "";
    }

    private void Save(object sender, RoutedEventArgs e) => Run(db =>
    {
        var old = Rows.SelectedItem as RawEvent;
        if (!long.TryParse(Number.Text, out var number) || number <= 0 ||
            !int.TryParse(Code.Text, out var code) || code is < 0 or > 65535 ||
            !int.TryParse(Level.Text, out var level) || level is < 0 or > 255)
            throw new ArgumentException("Номер от 1, Event ID 0–65535, уровень 0–255.");
        if (string.IsNullOrWhiteSpace(Computer.Text) || string.IsNullOrWhiteSpace(Provider.Text))
            throw new ArgumentException("Укажите компьютер и поставщика.");
        var row = new RawEvent(number, Input.ParseTime(TimeBox.Text), Computer.Text.Trim(),
            Provider.Text.Trim(), code, level, old?.Channel ?? "System",
            Description.Text.Length == 0 ? null : Description.Text, old?.WindowsRecordId);
        if (old == null) db.Add(current.Id, row);
        else db.Edit(current.Id, row);
        LoadRows(db, "Запись сохранена. ");
    });

    private void Delete(object sender, RoutedEventArgs e) => Run(db =>
    {
        if (Rows.SelectedItem is not RawEvent row) throw new ArgumentException("Выберите запись");
        if (MessageBox.Show(this, $"Удалить запись №{row.RecordNo}?", "Удаление", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        db.Delete(current.Id, row.RecordNo);
        LoadRows(db, "Запись удалена. ");
    });

    private void Analyze(object sender, RoutedEventArgs e) => Run(db =>
    {
        if (!string.Equals(Preset.Text.Trim(), loadedProfile ?? "", StringComparison.OrdinalIgnoreCase)
            && db.FilterNames().Contains(Preset.Text.Trim(), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Сначала нажмите «Применить профиль» или очистите его имя.");
        var dialog = new SaveFileDialog { Filter = "Новый отчёт SQLite|*.db", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        var filter = Filters();
        filter.Validate(current);
        var report = db.Analyze(current.Id, dialog.FileName, loadedProfile, new(filter, detection));
        Status.Text = $"Событий: {report.Total}. Аномалий: {report.Findings.Length}. Отчёт сохранён.";
        var categories = string.Join(", ", report.Categories.Select(c => $"{c.Key}: {c.Value}"));
        var first = report.Findings.Take(10).Select(f => $"{f.Start:u}  {f.Computer}  {f.Reason} ({f.Count})");
        MessageBox.Show(this, $"{Status.Text}\n{categories}\nПервые 10 находок\n" + string.Join("\n", first),
            "Результаты анализа");
    });
}
