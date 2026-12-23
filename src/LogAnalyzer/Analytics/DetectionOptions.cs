using System.Text.Json;

namespace LogAnalyzer;

public sealed record DetectionOptions(int Count = 5, int Seconds = 60, int HistoryMinutes = 30,
    int Minimum = 10, decimal Z = 3)
{
    public void Validate()
    {
        if (Count is < 2 or > 1000000 || Seconds is < 1 or > 86400)
            throw new ArgumentException("Повторы: от 2 до 1 000 000 ошибок за 1–86 400 секунд.");
        if (HistoryMinutes is < 2 or > 1440 || Minimum is < 1 or > 1000000 || Z is < 0.01m or > 100)
            throw new ArgumentException("Всплески: история 2–1440 минут, минимум 1–1 000 000 ошибок, Z от 0,01 до 100.");
    }

    internal Rule RepeatRule() => new(1, "REPEAT", "Повтор", 1,
        JsonSerializer.Serialize(new { count = Count, seconds = Seconds }));
    internal Rule SpikeRule() => new(2, "SPIKE", "Всплеск", 1,
        JsonSerializer.Serialize(new { historyMinutes = HistoryMinutes, minimum = Minimum, z = Z }));
}
