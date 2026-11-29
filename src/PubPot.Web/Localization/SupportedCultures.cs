namespace PubPot.Web.Localization;

/// <summary>Die Sprachen der Website. Deutsch ist Standard (Sitz in Deutschland).</summary>
public static class SupportedCultures
{
    public const string German = "de";
    public const string English = "en";
    public const string Default = German;

    public static readonly IReadOnlyList<string> All = [German, English];

    public static bool IsSupported(string? culture) =>
        culture is not null && All.Contains(culture, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Der feste Wert aus <see cref="All"/> („de“/„en“) zu einer Eingabe wie „DE“, sonst <c>null</c>.
    /// Für Weiterleitungen: Dort landet so nie die Eingabe selbst, nur einer der festen Werte.
    /// </summary>
    public static string? Canonical(string? culture) =>
        All.FirstOrDefault(c => string.Equals(c, culture, StringComparison.OrdinalIgnoreCase));

    /// <summary>Die jeweils andere Sprache, z. B. für den Sprachumschalter.</summary>
    public static string Other(string culture) =>
        string.Equals(culture, German, StringComparison.OrdinalIgnoreCase) ? English : German;
}
