using System.Globalization;
using System.Text.RegularExpressions;

namespace PubPot.Web.Games;

/// <summary>
/// Abnahmekurven für die Verteilung des Pots (I-06, Schritte 10.3 und 10.5, E-072, E-074): Nicht jede Zuschauerstunde
/// eines Creators zählt gleich viel. Abschnitt "PayoutCurves" in der Konfiguration, damit sich Kurven ohne neuen Code
/// ändern und vergleichen lassen.
/// </summary>
public sealed partial class PayoutCurveOptions
{
    public const string SectionName = "PayoutCurves";

    /// <summary>Höchstens so viele Stufen pro Kurve. Danach gilt der letzte Wert weiter.</summary>
    public const int MaxSteps = 200;

    /// <summary>Größte erlaubte Stufe in Zuschauerstunden.</summary>
    public const double MaxStep = 1_000_000;

    /// <summary>Kurven nach Kürzel (z. B. „A“), in der Reihenfolge aus der Konfiguration.</summary>
    public Dictionary<string, PayoutCurve> Curves { get; set; } = [];

    /// <summary>Kürzel: 1 bis 10 Buchstaben oder Ziffern. Es steht in der Adresse der Seite (<c>?curve=A</c>).</summary>
    [GeneratedRegex("^[A-Za-z0-9]{1,10}$")]
    private static partial Regex KeyPattern();

    public PayoutCurve? Find(string? key) =>
        string.IsNullOrEmpty(key) ? null
        : Curves.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Gültiges Kürzel aus der Konfiguration (in ihrer Schreibweise), sonst <c>null</c>.</summary>
    public string? KeyOf(string? key) =>
        string.IsNullOrEmpty(key) ? null
        : Curves.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

    public static bool IsValid(PayoutCurveOptions options) =>
        options.Curves.All(c => KeyPattern().IsMatch(c.Key)
            && !string.IsNullOrWhiteSpace(c.Value.Name)
            && c.Value.Step is > 0 and <= MaxStep
            && c.Value.Weights.Count is > 0 and <= MaxSteps
            && c.Value.Weights.All(w => w is >= 0 and <= 2));
}

/// <summary>
/// Eine Kurve wie Steuerstufen (E-074): Die ersten <see cref="Step"/> Zuschauerstunden eines Creators zählen mit
/// <c>Weights[0]</c>, die nächsten <see cref="Step"/> mit <c>Weights[1]</c> usw. Nach dem letzten Eintrag gilt dieser
/// weiter (Untergrenze). 1 = 100 %. Große Kanäle erreichen die unteren Stufen schnell, kleine bleiben lange bei 100 %.
/// </summary>
public sealed class PayoutCurve
{
    public string Name { get; set; } = "";

    /// <summary>Zuschauerstunden pro Stufe.</summary>
    public double Step { get; set; } = 100;

    public List<double> Weights { get; set; } = [];

    /// <summary>Wert der Stufe <paramref name="step"/> (ab 1).</summary>
    public double WeightForStep(int step) =>
        Weights.Count == 0 ? 1 : Weights[Math.Clamp(step, 1, Weights.Count) - 1];

    /// <summary>
    /// Zuschauerstunden mit Kurve: jede Stufe mit ihrem Wert, der Rest mit dem letzten. Es zählt nur die Summe eines
    /// Creators, nicht, wann er die Zuschauer hatte. Beispiel Kurve A, Stufe 100: 2.000 Zuschauerstunden zählen wie 1.285.
    /// </summary>
    public double Apply(double viewerHours)
    {
        if (viewerHours <= 0)
        {
            return 0;
        }

        if (Weights.Count == 0)
        {
            return viewerHours;
        }

        var rest = viewerHours;
        var total = 0.0;
        for (var i = 0; i < Weights.Count - 1 && rest > 0; i++)
        {
            var part = Math.Min(rest, Step);
            total += part * Weights[i];
            rest -= part;
        }

        return total + (rest * Weights[^1]);
    }

    /// <summary>
    /// Die Kurve als Text, Stufen mit gleichem Wert zusammengefasst, z. B.
    /// „Zuschauerstunden 0–500: 75 %, 500–1.000: 100 %, 1.000–1.100: 80 %, … ab 1.600: 20 %“.
    /// </summary>
    public string Describe(CultureInfo culture)
    {
        var parts = new List<string>();
        var start = 1;
        for (var step = 1; step <= Weights.Count; step++)
        {
            var last = step == Weights.Count;
            if (!last && Weights[step].Equals(Weights[step - 1]))
            {
                continue;
            }

            var percent = Percent(Weights[step - 1], culture);
            var from = Amount((start - 1) * Step, culture);
            parts.Add(last ? $"ab {from}: {percent}" : $"{from}–{Amount(step * Step, culture)}: {percent}");
            start = step + 1;
        }

        return "Zuschauerstunden " + string.Join(", ", parts);
    }

    /// <summary>Zuschauerstunden als Text, z. B. „1.000“ oder „2,5“.</summary>
    public static string Amount(double viewerHours, CultureInfo culture) => viewerHours.ToString("#,##0.##", culture);

    public static string Percent(double weight, CultureInfo culture) =>
        Math.Round(weight * 100, 1, MidpointRounding.AwayFromZero).ToString("0.#", culture) + " %";
}
