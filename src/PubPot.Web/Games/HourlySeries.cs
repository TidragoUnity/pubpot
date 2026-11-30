namespace PubPot.Web.Games;

/// <summary>Werte einer Stunde (UTC): Mittel und höchster Wert der Messungen in dieser Stunde (Schritt 11.2).</summary>
public sealed record HourValue(DateTimeOffset Hour, double Average, double Peak);

/// <summary>Messungen zu Stundenwerten zusammenfassen (Schritt 11.2, E-077).</summary>
public static class HourlySeries
{
    /// <summary>Beginn der Stunde in UTC.</summary>
    public static DateTimeOffset HourOf(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }

    /// <summary>Messungen pro Stunde: Mittel und höchster Wert, nach Zeit sortiert. Stunden ohne Messung fehlen.</summary>
    public static IReadOnlyList<HourValue> Build(IEnumerable<(DateTimeOffset At, double Value)> samples) =>
        [.. samples.GroupBy(s => HourOf(s.At))
            .OrderBy(g => g.Key)
            .Select(g => new HourValue(g.Key, g.Average(s => s.Value), g.Max(s => s.Value)))];
}
