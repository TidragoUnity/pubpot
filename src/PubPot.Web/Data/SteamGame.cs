namespace PubPot.Web.Data;

/// <summary>
/// Ein Spiel aus dem Steam-Shop, geladen über die öffentliche Store-Schnittstelle (Schritt 8.4, E-065).
/// Vorerst nur ein Entwurf für den Katalog im Admin-Bereich (F-030). Die App-ID ist der Schlüssel, wie bei Steam.
/// </summary>
public sealed class SteamGame
{
    public long AppId { get; set; }

    public required string Name { get; set; }

    public string? ShortDescriptionDe { get; set; }

    public string? ShortDescriptionEn { get; set; }

    /// <summary>Genres in der jeweiligen Sprache, kommagetrennt (z. B. „Action, Kostenlos spielbar“).</summary>
    public string? GenresDe { get; set; }

    public string? GenresEn { get; set; }

    public string? Developers { get; set; }

    public string? Publishers { get; set; }

    /// <summary>Release-Datum, wie Steam es auf Deutsch anzeigt („21. Aug. 2012“, „Demnächst“). Kein echtes Datum.</summary>
    public string? ReleaseDate { get; set; }

    public bool ComingSoon { get; set; }

    public bool IsFree { get; set; }

    /// <summary>Aktueller Preis in Cent (deutscher Shop), ohne Preis bei kostenlosen oder unveröffentlichten Spielen.</summary>
    public int? PriceCents { get; set; }

    public string? Currency { get; set; }

    /// <summary>Zahl der Nutzerbewertungen bei Steam (grobes Maß für die Bekanntheit).</summary>
    public int? Recommendations { get; set; }

    public string? Website { get; set; }

    /// <summary>Passende Twitch-Kategorie. Automatisch über den Namen gesucht, im Admin-Bereich korrigierbar.</summary>
    public string? TwitchCategoryId { get; set; }

    public string? TwitchCategoryName { get; set; }

    public DateTimeOffset ImportedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<SteamGameImage> Images { get; set; } = [];

    public string StoreUrl => $"https://store.steampowered.com/app/{AppId}/";
}

public enum SteamImageKind
{
    Header = 1,
    Screenshot = 2,
}

/// <summary>
/// Bild eines Spiels, kopiert von Steam in unsere Datenbank. Wir verlinken nicht zu Valve: Sonst lüde jeder
/// Besucher die Bilder dort und gäbe dabei seine IP-Adresse weiter. Die CSP bleibt so bei <c>img-src 'self'</c>.
/// </summary>
public sealed class SteamGameImage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public long AppId { get; set; }

    public SteamImageKind Kind { get; set; }

    /// <summary>Reihenfolge der Screenshots (0, 1, 2, …), beim Titelbild 0.</summary>
    public int Position { get; set; }

    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }
}
