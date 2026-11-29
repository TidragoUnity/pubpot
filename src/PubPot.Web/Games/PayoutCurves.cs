using System.Globalization;
using System.Text.RegularExpressions;

namespace PubPot.Web.Games;

/// <summary>
/// Abnahmekurven für die Verteilung des Pots (I-06, Schritt 10.3, E-072): Nicht jede Stunde, die ein Creator ein Spiel
/// zeigt, zählt gleich viel. Abschnitt "PayoutCurves" in der Konfiguration, damit sich Kurven ohne neuen Code ändern
/// und vergleichen lassen.
/// </summary>
public sealed partial class PayoutCurveOptions
{
    public const string SectionName = "PayoutCurves";

    /// <summary>Höchstens so viele Stunden pro Kurve. Danach gilt der letzte Wert weiter.</summary>
    public const int MaxHours = 200;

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
            && c.Value.Weights.Count is > 0 and <= MaxHours
            && c.Value.Weights.All(w => w is >= 0 and <= 2));
}

/// <summary>
/// Eine Kurve: Wert jeder Stunde, die ein Creator ein Spiel zeigt. <c>Weights[0]</c> gilt für Stunde 1,
/// <c>Weights[1]</c> für Stunde 2 usw. Nach dem letzten Eintrag gilt dieser weiter (Untergrenze). 1 = 100 %.
/// </summary>
public sealed class PayoutCurve
{
    public string Name { get; set; } = "";

    public List<double> Weights { get; set; } = [];

    /// <summary>Wert der Stunde <paramref name="hour"/> (ab 1).</summary>
    public double WeightForHour(int hour) =>
        Weights.Count == 0 ? 1 : Weights[Math.Clamp(hour, 1, Weights.Count) - 1];

    /// <summary>
    /// Die Kurve als Text, Abschnitte mit gleichem Wert zusammengefasst, z. B.
    /// „Stunde 1–5: 75 %, 6–10: 100 %, 11: 80 %, … ab 17: 20 %“.
    /// </summary>
    public string Describe(CultureInfo culture)
    {
        var parts = new List<string>();
        var start = 1;
        for (var hour = 1; hour <= Weights.Count; hour++)
        {
            var last = hour == Weights.Count;
            if (!last && Weights[hour].Equals(Weights[hour - 1]))
            {
                continue;
            }

            var percent = Percent(Weights[hour - 1], culture);
            parts.Add(last ? $"ab {start}: {percent}" : start == hour ? $"{start}: {percent}" : $"{start}–{hour}: {percent}");
            start = hour + 1;
        }

        return "Stunde " + string.Join(", ", parts);
    }

    public static string Percent(double weight, CultureInfo culture) =>
        Math.Round(weight * 100, 1, MidpointRounding.AwayFromZero).ToString("0.#", culture) + " %";
}
