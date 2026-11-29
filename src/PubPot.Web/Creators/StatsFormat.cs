using System.Globalization;

namespace PubPot.Web.Creators;

/// <summary>
/// Zahlen für die Anzeige, kaufmännisch gerundet (1,25 → 1,3). .NET rundet exakte Hälften beim Formatieren sonst
/// zur geraden Ziffer (1,25 → 1,2), das wirkt auf Nutzer wie ein Fehler.
/// </summary>
public static class StatsFormat
{
    public static string Number(double value, int decimals, CultureInfo culture) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), culture);
}
