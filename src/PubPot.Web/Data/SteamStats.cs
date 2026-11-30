namespace PubPot.Web.Data;

/// <summary>
/// Spielerzahl eines Katalogspiels auf Steam zu einem Zeitpunkt (Schritt 11.1, E-075). Steam liefert nur den aktuellen
/// Wert, keinen Verlauf: Gesammelt wird ab dem Start der Abfragen, Lücken entstehen, wenn die App nicht läuft.
/// </summary>
public sealed class SteamPlayerSample
{
    public long AppId { get; set; }

    /// <summary>Beginn der Abfragerunde. Alle Spiele einer Runde haben denselben Zeitpunkt.</summary>
    public DateTimeOffset TakenAt { get; set; }

    public int Players { get; set; }
}

/// <summary>Zahl der Nutzerbewertungen eines Spiels auf Steam an einem Tag (UTC), höchstens ein Wert pro Tag.</summary>
public sealed class SteamReviewCount
{
    public long AppId { get; set; }

    public DateOnly Day { get; set; }

    public int Total { get; set; }
}
