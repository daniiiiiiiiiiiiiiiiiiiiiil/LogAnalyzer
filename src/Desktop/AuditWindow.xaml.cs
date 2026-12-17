using System.Windows;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Desktop;

public partial class AuditWindow : Window
{
    private readonly string path;
    public AuditWindow(string database)
    {
        InitializeComponent();
        path = database;
        LoadHistory();
    }

    private void Search(object sender, RoutedEventArgs e) => LoadHistory();

    private void Reset(object sender, RoutedEventArgs e)
    {
        Term.Clear();
        ActionBox.Clear();
        LoadHistory();
    }

    private void LoadHistory()
    {
        try
        {
            using var store = new Workspace(path);
            var rows = store.History(Term.Text.Trim(), ActionBox.Text.Trim());
            GridRows.ItemsSource = rows;
            Status.Text = rows.Count == 0 ? "Действий не найдено." : $"Найдено: {rows.Count}. Выберите строку для просмотра изменений.";
        }
        catch (SqliteException) { Status.Text = "Не удалось прочитать журнал. Проверьте доступ к рабочей базе."; }
    }
}
