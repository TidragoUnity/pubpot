using System.Globalization;
using System.Text;
using PubPot.Web.Admin;
using PubPot.Web.Creators;

namespace PubPot.Web.Games;

/// <summary>
/// Verlauf über die Zeit als SVG-Linie (Schritt 11.2, E-077): ein Wert pro Stunde, fehlende Stunden bleiben eine Lücke.
/// Nur Attribute, kein Inline-Style (CSP). Jede Stunde mit Daten hat eine unsichtbare Fläche mit <c>&lt;title&gt;</c>
/// als Tooltip. Feste Breite: Auf dem Handy scrollt das Diagramm, statt die Schrift zu verkleinern.
/// </summary>
public sealed class TimeSeriesChart
{
    public const double Width = 720;
    public const double Height = 180;
    public const double PlotLeft = 60;
    public const double PlotRight = 708;
    public const double PlotTop = 12;
    public const double PlotBottom = 150;

    public sealed record Tick(double Position, string Label);

    public sealed record HourArea(double X, double Width, string Title);

    private readonly DateTimeOffset _from;
    private readonly DateTimeOffset _to;

    private TimeSeriesChart(DateTimeOffset from, DateTimeOffset to, double max)
    {
        _from = from;
        _to = to;
        Max = max;
    }

    /// <summary>Oberer Rand der y-Achse, eine runde Zahl über dem höchsten Stundenmittel.</summary>
    public double Max { get; }

    public string LinePath { get; private init; } = "";

    public IReadOnlyList<Tick> XTicks { get; private init; } = [];

    public IReadOnlyList<Tick> YTicks { get; private init; } = [];

    public IReadOnlyList<HourArea> Areas { get; private init; } = [];

    /// <summary>Kurzfassung für Screenreader und als Text unter dem Diagramm.</summary>
    public string Summary { get; private init; } = "";

    /// <param name="hours">Stundenwerte, nach Zeit sortiert.</param>
    /// <param name="from">Linker Rand der Zeitachse.</param>
    /// <param name="to">Rechter Rand der Zeitachse (meist jetzt).</param>
    /// <param name="unit">Einheit im Tooltip, z. B. „Spieler“.</param>
    /// <param name="culture">Sprache für Zahlen und Datum.</param>
    public static TimeSeriesChart For(IReadOnlyList<HourValue> hours, DateTimeOffset from, DateTimeOffset to, string unit, CultureInfo culture)
    {
        var max = NiceMax(hours.Count == 0 ? 0 : hours.Max(h => h.Average));
        var shell = new TimeSeriesChart(from, to, max);
        var path = new StringBuilder();
        var areas = new List<HourArea>();
        HourValue? previous = null;
        foreach (var hour in hours)
        {
            var x = shell.X(hour.Hour.AddMinutes(30));
            var y = shell.Y(hour.Average);
            var connected = previous is not null && hour.Hour - previous.Hour <= TimeSpan.FromHours(1);
            path.Append(path.Length == 0 ? "" : " ").Append(connected ? 'L' : 'M').Append(F(x)).Append(' ').Append(F(y));
            if (!connected)
            {
                // Einzelne Stunde zwischen zwei Lücken: ein kurzer Strich, sonst wäre sie unsichtbar.
                path.Append(" h0.01");
            }

            var x0 = shell.X(hour.Hour);
            var local = AdminText.InBerlin(hour.Hour);
            areas.Add(new HourArea(x0, shell.X(hour.Hour.AddHours(1)) - x0,
                $"{local.ToString("dd.MM.", culture)}, {local:HH}–{local.AddHours(1):HH} Uhr: Ø {StatsFormat.Number(hour.Average, 0, culture)} {unit}, Spitze {StatsFormat.Number(hour.Peak, 0, culture)}"));
            previous = hour;
        }

        var decimals = max < 10 ? 1 : 0;
        var yTicks = new[] { 0, max / 2, max }.Select(v => new Tick(shell.Y(v), StatsFormat.Number(v, decimals, culture))).ToList();
        var summary = hours.Count == 0
            ? "Keine Daten im Zeitraum."
            : $"{hours.Count} {(hours.Count == 1 ? "Stunde" : "Stunden")} mit Daten, Ø {StatsFormat.Number(hours.Average(h => h.Average), 0, culture)} {unit}, höchster Wert {StatsFormat.Number(hours.Max(h => h.Peak), 0, culture)}.";
        return new TimeSeriesChart(from, to, max)
        {
            LinePath = path.ToString(),
            Areas = areas,
            YTicks = yTicks,
            XTicks = DayTicks(shell, from, to, culture),
            Summary = summary,
        };
    }

    /// <summary>Zahl für SVG-Attribute: immer mit Punkt, egal welche Sprache die Seite hat.</summary>
    public static string F(double value) => CurveChart.F(value);

    /// <summary>Runde Obergrenze: 1, 2, 2,5 oder 5 mal eine Zehnerpotenz, mindestens 1.</summary>
    public static double NiceMax(double value)
    {
        if (value <= 1)
        {
            return 1;
        }

        var power = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var step in new[] { 1, 2, 2.5, 5, 10 })
        {
            if (step * power >= value)
            {
                return step * power;
            }
        }

        return 10 * power;
    }

    /// <summary>Mitternacht in Berlin: bis 10 Tage jeder Tag, sonst jeder fünfte.</summary>
    private static List<Tick> DayTicks(TimeSeriesChart chart, DateTimeOffset from, DateTimeOffset to, CultureInfo culture)
    {
        var step = (to - from).TotalDays <= 10 ? 1 : 5;
        var ticks = new List<Tick>();
        var day = AdminText.InBerlin(from).Date.AddDays(1);
        for (var i = 0; ; i++, day = day.AddDays(1))
        {
            var at = AdminText.FromBerlin(day);
            if (at > to)
            {
                break;
            }

            if (i % step == 0)
            {
                ticks.Add(new Tick(chart.X(at), day.ToString("dd.MM.", culture)));
            }
        }

        return ticks;
    }

    private double X(DateTimeOffset at) =>
        PlotLeft + ((at - _from) / (_to - _from) * (PlotRight - PlotLeft));

    private double Y(double value) => PlotBottom - (Math.Min(value, Max) / Max * (PlotBottom - PlotTop));
}
