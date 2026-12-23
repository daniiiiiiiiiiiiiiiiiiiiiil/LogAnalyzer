using System.Windows;
using System.Windows.Controls;

namespace LogAnalyzer.Desktop;

public partial class MainWindow
{
    private void StateChangedByUser(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Run(db => LoadSessions(db));
    }

    private void ArchiveSelected(object sender, RoutedEventArgs e) => Run(db =>
    {
        var item = Selected;
        if (MessageBox.Show(this, $"Перенести «{item.Name}» в архив? События останутся доступны для просмотра.",
            "Архивирование", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        db.Archive(item.Id);
        LoadSessions(db, "Сеанс помещён в архив. ");
    });

    private void RestoreSelected(object sender, RoutedEventArgs e) => Run(db =>
    {
        var item = Selected;
        var name = TitleBox.Text.Trim();
        if (MessageBox.Show(this, $"Восстановить «{item.Name}» как «{name}»?",
            "Восстановление", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        db.Restore(item.Id, name);
        LoadSessions(db, "Сеанс восстановлен. ");
    });

    internal static void ViewRows(Window owner, string title, List<RawEvent> events)
    {
        var grid = new DataGrid
        {
            IsReadOnly = true, AutoGenerateColumns = true, CanUserAddRows = false,
            CanUserDeleteRows = false, Margin = new Thickness(12),
            ItemsSource = events.Select(x => new
            {
                Номер = x.RecordNo, Время = x.Time.ToString("O"), Компьютер = x.Computer,
                Канал = x.Channel, Поставщик = x.Provider, Код = x.EventId,
                Уровень = x.Level, Категория = Selection.Category(x), Описание = x.Message
            }).ToList()
        };
        new Window
        {
            Title = $"{title} · Только чтение · Событий: {events.Count}",
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 990, Height = 560, Content = events.Count == 0
                ? new TextBlock { Text = "В сеансе нет событий.", Margin = new Thickness(24) } : grid
        }.ShowDialog();
    }
}
