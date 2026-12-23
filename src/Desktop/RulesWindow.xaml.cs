using System.Globalization;
using System.Windows;

namespace LogAnalyzer.Desktop;

public partial class RulesWindow : Window
{
    public DetectionOptions Options { get; private set; }

    public RulesWindow(DetectionOptions options)
    {
        InitializeComponent();
        Options = options;
        Fill(options);
    }

    private void Fill(DetectionOptions options)
    {
        CountBox.Text = options.Count.ToString();
        SecondsBox.Text = options.Seconds.ToString();
        MinutesBox.Text = options.HistoryMinutes.ToString();
        MinimumBox.Text = options.Minimum.ToString();
        ZBox.Text = options.Z.ToString(CultureInfo.InvariantCulture);
        Error.Text = "";
    }

    private void Defaults(object sender, RoutedEventArgs e) => Fill(new());

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(CountBox.Text, out int count) || !int.TryParse(SecondsBox.Text, out int seconds)
            || !int.TryParse(MinutesBox.Text, out int minutes) || !int.TryParse(MinimumBox.Text, out int minimum)
            || !decimal.TryParse(ZBox.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal z))
        {
            Error.Text = "Введите числа. Дробное значение допускается только для Z.";
            return;
        }
        try
        {
            Options = new(count, seconds, minutes, minimum, z);
            Options.Validate();
            DialogResult = true;
        }
        catch (ArgumentException ex) { Error.Text = ex.Message; }
    }
}
