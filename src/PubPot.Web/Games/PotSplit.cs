namespace PubPot.Web.Games;

/// <summary>
/// Teilt einen Pot nach Gewichten auf (Schritt 10.2, E-071), z. B. nach Zuschauerstunden. Die Beträge gehen auf den
/// Cent genau auf: Erst bekommt jeder seinen Anteil abgerundet auf ganze Cent, die übrigen Cent gehen an die größten
/// Reste (Verfahren nach Hare-Niemeyer, wie bei der Sitzverteilung im Bundestag). Bei gleichem Rest gewinnt der
/// frühere Eintrag, damit das Ergebnis immer gleich ist.
/// </summary>
public static class PotSplit
{
    public static IReadOnlyList<decimal> Split(decimal pot, IReadOnlyList<double> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pot);
        if (weights.Any(w => w < 0 || double.IsNaN(w) || double.IsInfinity(w)))
        {
            throw new ArgumentException("Gewichte müssen endlich und nicht negativ sein.", nameof(weights));
        }

        // Rechnung in decimal statt double, damit die Reste sauber vergleichbar sind.
        var decimals = weights.Select(w => (decimal)w).ToArray();
        var total = decimals.Sum();
        var cents = (long)Math.Round(pot * 100, MidpointRounding.ToZero);
        if (weights.Count == 0 || total <= 0)
        {
            return [.. weights.Select(_ => 0m)];
        }

        var exact = decimals.Select(w => w * cents / total).ToArray();
        var result = exact.Select(e => (long)Math.Floor(e)).ToArray();
        var left = cents - result.Sum();
        foreach (var index in exact.Select((e, i) => (Remainder: e - Math.Floor(e), Index: i))
                     .Where(x => weights[x.Index] > 0)
                     .OrderByDescending(x => x.Remainder).ThenBy(x => x.Index)
                     .Take((int)Math.Max(0, left))
                     .Select(x => x.Index))
        {
            result[index]++;
        }

        return [.. result.Select(c => c / 100m)];
    }

    /// <summary>Anteil jedes Gewichts an der Summe (0 bis 1). Ohne Gewicht überall 0.</summary>
    public static IReadOnlyList<double> Shares(IReadOnlyList<double> weights)
    {
        var total = weights.Sum();
        return [.. weights.Select(w => total > 0 ? w / total : 0)];
    }
}
