using System.Globalization;
using System.Text;

namespace PubPot.Web.Games;

/// <summary>
/// Stufendiagramm einer Abnahmekurve als SVG (Schritt 10.3, E-072): x = Stunden, die ein Creator ein Spiel zeigt,
/// y = Wert dieser Stunde. Nur Attribute, kein Inline-Style (CSP). Jede Stunde hat eine unsichtbare Fläche mit
/// <c>&lt;title&gt;</c>, damit der Browser beim Darüberfahren „Stunde 12: 70 %“ zeigt, ganz ohne Skript.
/// </summary>
public sealed class CurveChart
{
    public const double Width = 360;
    public const double Height = 170;

    private const double Left = 44;
    private const double Right = 352;
    private const double Top = 10;
    private const double Bottom = 140;

    public sealed record Tick(double Position, string Label);

    public sealed record HourArea(double X, double Width, string Title);

    private CurveChart(int hours, double maxWeight)
    {
        Hours = hours;
        MaxWeight = maxWeight;
    }

    /// <summary>Gezeigte Stunden: alle Werte der Kurve und ein paar danach, damit die Untergrenze sichtbar ist.</summary>
    public int Hours { get; }

    public double MaxWeight { get; }

    public string LinePath { get; private init; } = "";

    public IReadOnlyList<Tick> XTicks { get; private init; } = [];

    public IReadOnlyList<Tick> YTicks { get; private init; } = [];

    public IReadOnlyList<HourArea> Areas { get; private init; } = [];

    public static double PlotLeft => Left;

    public static double PlotRight => Right;

    public static double PlotTop => Top;

    public static double PlotBottom => Bottom;

    public static CurveChart For(PayoutCurve curve, CultureInfo culture)
    {
        var hours = Math.Min(Math.Max(curve.Weights.Count + 4, 20), 40);
        var maxWeight = Math.Max(1, curve.Weights.DefaultIfEmpty(1).Max());
        var chart = new CurveChart(hours, maxWeight);
        var path = new StringBuilder();
        var areas = new List<HourArea>();
        for (var hour = 1; hour <= hours; hour++)
        {
            var weight = curve.WeightForHour(hour);
            var x0 = chart.X(hour - 1);
            var x1 = chart.X(hour);
            var y = chart.Y(weight);
            path.Append(hour == 1 ? $"M{F(x0)} {F(y)}" : $" V{F(y)}").Append($" H{F(x1)}");
            areas.Add(new HourArea(x0, x1 - x0, $"Stunde {hour}: {PayoutCurve.Percent(weight, culture)}"));
        }

        var xTicks = Enumerable.Range(0, (hours / 5) + 1).Select(i => i * 5)
            .Select(h => new Tick(chart.X(h), h == 0 ? "0" : $"{h} h")).ToList();
        var yTicks = new[] { 0, 0.5, 1 }.Concat(maxWeight > 1 ? [maxWeight] : [])
            .Select(w => new Tick(chart.Y(w), PayoutCurve.Percent(w, culture))).ToList();
        return new CurveChart(hours, maxWeight) { LinePath = path.ToString(), XTicks = xTicks, YTicks = yTicks, Areas = areas };
    }

    /// <summary>Zahl für SVG-Attribute: immer mit Punkt, egal welche Sprache die Seite hat.</summary>
    public static string F(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private double X(double hour) => Left + (hour / Hours * (Right - Left));

    private double Y(double weight) => Bottom - (weight / MaxWeight * (Bottom - Top));
}
