namespace PubPot.Web.Data;

/// <summary>
/// Ein Twitch-Kanal aus den Worker-Daten, den der Admin einem Spiel im Katalog-Entwurf als Test-Creator zugeschaltet
/// hat (Schritt 10.1, E-070). Nur zum Ausprobieren der Verteilung, der Kanal weiß davon nichts. Gespeichert sind nur
/// Twitch-ID und Kanalname: Die Zahlen kommen immer frisch aus der Worker-Datenbank.
/// </summary>
public sealed class CatalogTestCreator
{
    public long AppId { get; set; }

    public required string TwitchUserId { get; set; }

    /// <summary>Kanalname beim Zuschalten (wie in twitch.tv/…). Kann sich bei Twitch ändern, die ID bleibt.</summary>
    public required string TwitchLogin { get; set; }

    public DateTimeOffset AddedAt { get; set; }
}
