namespace PubPot.Web.Games;

/// <summary>
/// Beispielrechnung für den Pot eines Spiels im Katalog-Entwurf (Schritt 8.5, E-066). Die Zahlen sind ausgedacht und
/// stehen nur, damit sich die Gestaltung beurteilen lässt. Echte Werte gibt es erst mit Kampagnen und Abrechnung.
/// </summary>
/// <remarks>
/// Modell aus dem Auftrag: Der Entwickler gibt einen Anteil seines Steam-Nettoerlöses (Standard 25 % für 3 Monate)
/// in den Pool. Netto heißt hier vereinfacht: Preis ohne 19 % Umsatzsteuer, davon behält Steam 30 %.
/// </remarks>
public sealed record PotExample(int PriceCents, int CopiesSold, decimal SteamShare, decimal VatRate, decimal PoolShare)
{
    public const int ExampleCopies = 1000;

    public const decimal DefaultPoolShare = 0.25m;

    /// <summary>Beispiel für ein Spiel mit Preis, sonst <c>null</c> (kostenlos oder ohne Preis: kein Pot aus Verkäufen).</summary>
    public static PotExample? For(int? priceCents) =>
        priceCents is > 0 and { } cents ? new PotExample(cents, ExampleCopies, 0.30m, 0.19m, DefaultPoolShare) : null;

    public decimal GrossRevenue => PriceCents / 100m * CopiesSold;

    public decimal NetRevenue => Math.Round(GrossRevenue / (1 + VatRate) * (1 - SteamShare), 2);

    public decimal Pot => Math.Round(NetRevenue * PoolShare, 2);
}

/// <summary>
/// Beispiel für „wie viele sind schon dabei“ als Ring (SVG). Der Anteil wird über <c>stroke-dasharray</c> gezeichnet,
/// ein Attribut statt eines Inline-Styles, damit die strenge CSP gilt.
/// </summary>
public sealed record ParticipationExample(int Taken, int Slots)
{
    /// <summary>Umfang des Kreises mit Radius 15,9155: genau 100, damit die Prozentzahl direkt die Strichlänge ist.</summary>
    public const double Radius = 15.9155;

    public static ParticipationExample Default { get; } = new(12, 30);

    public int Percent => Slots <= 0 ? 0 : (int)Math.Round(100.0 * Math.Clamp(Taken, 0, Slots) / Slots);

    public string DashArray => $"{Percent} {100 - Percent}";
}
