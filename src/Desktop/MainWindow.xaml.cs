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
        CategoryBox.Items.Add("Все категории");
        foreach (var category in Classifier.Categories) CategoryBox.Items.Add(category.Name);
        CategoryBox.SelectedIndex = 0;
        Closing += (_, e) => { if (!IsEnabled) e.Cancel = true; };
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

    private async void Import(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Импорт событий из JSON", Filter = "События JSON|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var name = TitleBox.Text.Trim();
        if (name.Length == 0) name = Path.GetFileNameWithoutExtension(dialog.FileName);
        string file = dialog.FileName;
        await RunBackgroundAsync("Загрузка событий…", db => db.Create(name, Input.ReadJson(file)),
            id => Run(db => OpenDraft(db, id)));
    }

    private async Task RunBackgroundAsync<T>(string message, Func<Workspace, T> operation, Action<T> completed)
    {
        Status.Text = message;
        IsEnabled = false;
        string path = database;
        try
        {
            var result = await Task.Run(() =>
            {
                using var db = new Workspace(path);
                return operation(db);
            });
            IsEnabled = true;
            completed(result);
        }
        catch (JsonException) { Status.Text = "Проверьте структуру JSON и часовые пояса дат."; }
        catch (SqliteException) { Status.Text = "Ошибка SQLite. Проверьте доступ к файлу базы."; }
        catch (Exception ex) when (ex is IOException or ArgumentException or KeyNotFoundException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
        finally { IsEnabled = true; }
    }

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
        if (Charts.IsVisible) Draw(selection.Summary());
        DisplayRows(selection.Rows, prefix);
    }

    private void DisplayRows(RawEvent[] rows, string prefix = "")
    {
        Rows.ItemsSource = rows;
        RowEditor.Visibility = Visibility.Collapsed;
        Status.Text = prefix + (rows.Length == 0 ? "Найдено 0 записей. Измените условия или сбросьте фильтры." : $"Записей: {rows.Length}");
    }

    private void Filter(object sender, RoutedEventArgs e) => RefreshSelection(Charts.IsVisible);

    private void SelectRow(object sender, SelectionChangedEventArgs e)
    {
        RowEditor.Visibility = Rows.SelectedItem is RawEvent ? Visibility.Visible : Visibility.Collapsed;
        if (Rows.SelectedItem is not RawEvent row) return;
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
        if (Rows.SelectedItem is not RawEvent old) throw new ArgumentException("Выберите запись для правки.");
        if (!int.TryParse(Code.Text, out var code) || code is < 0 or > 65535 ||
            !int.TryParse(Level.Text, out var level) || level is < 0 or > 255)
            throw new ArgumentException("Event ID 0–65535, уровень 0–255.");
        if (string.IsNullOrWhiteSpace(Computer.Text) || string.IsNullOrWhiteSpace(Provider.Text))
            throw new ArgumentException("Укажите компьютер и поставщика.");
        var row = new RawEvent(old.RecordNo, Input.ParseTime(TimeBox.Text), Computer.Text.Trim(),
            Provider.Text.Trim(), code, level, old.Channel,
            Description.Text.Length == 0 ? null : Description.Text, old.WindowsRecordId);
        Filters().Validate(current);
        db.Edit(current.Id, row);
        LoadRows(db, "Запись сохранена. ");
    });

    private void Delete(object sender, RoutedEventArgs e) => Run(db =>
    {
        if (Rows.SelectedItem is not RawEvent row) throw new ArgumentException("Выберите запись");
        Filters().Validate(current);
        if (MessageBox.Show(this, $"Удалить запись №{row.RecordNo}?", "Удаление", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        db.Delete(current.Id, row.RecordNo);
        LoadRows(db, "Запись удалена. ");
    });

    private async void Analyze(object sender, RoutedEventArgs e)
    {
        var id = current.Id;
        var name = loadedProfile;
        var selected = Preset.Text.Trim();
        AnalysisProfile profile;
        try
        {
            profile = new(Filters(), detection);
            profile.Filter.Validate(current);
        }
        catch (ArgumentException ex) { Status.Text = ex.Message; return; }
        var dialog = new SaveFileDialog { Title = "Сохранить отчёт анализа SQLite", Filter = "Новый отчёт SQLite|*.db", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        var file = dialog.FileName;
        await RunBackgroundAsync("Анализ событий…", db =>
        {
            if (!string.Equals(selected, name ?? "", StringComparison.OrdinalIgnoreCase)
                && db.FilterNames().Contains(selected, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Сначала нажмите «Загрузить» или очистите имя профиля.");
            return db.Analyze(id, file, name, profile);
        }, ShowReport);
    }

    private void ShowReport(AnalysisResult report)
    {
        Status.Text = $"Событий: {report.Total}. Аномалий: {report.Findings.Length}. Отчёт сохранён.";
        var categories = string.Join(", ", report.Categories.Select(c => $"{c.Key}: {c.Value}"));
        var first = report.Findings.Take(10).Select(f => $"{f.Start:u}  {f.Computer}  {f.Reason} ({f.Count})");
        MessageBox.Show(this, $"{Status.Text}\n{categories}\nПервые 10 находок\n" + string.Join("\n", first),
            "Результаты анализа");
    }
}
