using System.Globalization;
using System.Text;

namespace PubPot.Web.Games;

/// <summary>
/// Stufendiagramm einer Abnahmekurve als SVG (Schritte 10.3 und 10.5, E-072, E-074): x = Zuschauerstunden eines
/// Creators mit dem Spiel, y = Wert dieser Stufe. Nur Attribute, kein Inline-Style (CSP). Jede Stufe hat eine
/// unsichtbare Fläche mit <c>&lt;title&gt;</c>, damit der Browser beim Darüberfahren
/// „1.100–1.200 Zuschauerstunden: 70 %“ zeigt, ganz ohne Skript.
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

    public sealed record StepArea(double X, double Width, string Title);

    private CurveChart(int steps, double maxWeight)
    {
        Steps = steps;
        MaxWeight = maxWeight;
    }

    /// <summary>Gezeigte Stufen: alle Werte der Kurve und ein paar danach, damit die Untergrenze sichtbar ist.</summary>
    public int Steps { get; }

    public double MaxWeight { get; }

    public string LinePath { get; private init; } = "";

    public IReadOnlyList<Tick> XTicks { get; private init; } = [];

    public IReadOnlyList<Tick> YTicks { get; private init; } = [];

    public IReadOnlyList<StepArea> Areas { get; private init; } = [];

    public static double PlotLeft => Left;

    public static double PlotRight => Right;

    public static double PlotTop => Top;

    public static double PlotBottom => Bottom;

    public static CurveChart For(PayoutCurve curve, CultureInfo culture)
    {
        var steps = Math.Min(Math.Max(curve.Weights.Count + 4, 20), 40);
        var maxWeight = Math.Max(1, curve.Weights.DefaultIfEmpty(1).Max());
        var chart = new CurveChart(steps, maxWeight);
        var path = new StringBuilder();
        var areas = new List<StepArea>();
        for (var step = 1; step <= steps; step++)
        {
            var weight = curve.WeightForStep(step);
            var x0 = chart.X(step - 1);
            var x1 = chart.X(step);
            var y = chart.Y(weight);
            path.Append(step == 1 ? $"M{F(x0)} {F(y)}" : $" V{F(y)}").Append($" H{F(x1)}");
            var from = PayoutCurve.Amount((step - 1) * curve.Step, culture);
            var to = PayoutCurve.Amount(step * curve.Step, culture);
            areas.Add(new StepArea(x0, x1 - x0, $"{from}–{to} Zuschauerstunden: {PayoutCurve.Percent(weight, culture)}"));
        }

        var xTicks = Enumerable.Range(0, (steps / 5) + 1).Select(i => i * 5)
            .Select(s => new Tick(chart.X(s), PayoutCurve.Amount(s * curve.Step, culture))).ToList();
        var yTicks = new[] { 0, 0.5, 1 }.Concat(maxWeight > 1 ? [maxWeight] : [])
            .Select(w => new Tick(chart.Y(w), PayoutCurve.Percent(w, culture))).ToList();
        return new CurveChart(steps, maxWeight) { LinePath = path.ToString(), XTicks = xTicks, YTicks = yTicks, Areas = areas };
    }

    /// <summary>Zahl für SVG-Attribute: immer mit Punkt, egal welche Sprache die Seite hat.</summary>
    public static string F(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private double X(double step) => Left + (step / Steps * (Right - Left));

    private double Y(double weight) => Bottom - (weight / MaxWeight * (Bottom - Top));
}
