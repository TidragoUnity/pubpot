namespace PubPot.Web.Data;

/// <summary>
/// Konto eines Entwicklers (Schritt 13.2, E-087). Angemeldet wird mit Steam, gefunden wird das Konto nur über die
/// Steam-ID aus dem Login-Cookie. Getrennt von den Anmeldungen über das Formular (<see cref="Signup"/>).
/// </summary>
public sealed class DeveloperAccount
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>SteamID64 (17 Ziffern). Ein Steam-Konto hat höchstens ein Entwickler-Konto (eindeutiger Index).</summary>
    public required string SteamId { get; set; }

    /// <summary>Selbst eingetragener Name (Steam liefert ohne API-Schlüssel keinen).</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Bestätigte E-Mail-Adresse, erst nach dem Klick auf den Link in der Mail gesetzt. Eine neue Adresse wartet bis
    /// dahin in <see cref="DeveloperEmailConfirmation"/>, die alte bleibt so lange gültig.
    /// </summary>
    public string? Email { get; set; }

    /// <summary>Wann die aktuelle Adresse bestätigt wurde.</summary>
    public DateTimeOffset? EmailConfirmedAt { get; set; }

    /// <summary>Sprache für Mails ("de"/"en"), zuletzt beim Speichern gewählt.</summary>
    public required string Language { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    // --- Aufbewahrungsfrist wie bei Anmeldungen (E-023, E-087) ---

    /// <summary>Letzter Besuch im Entwickler-Bereich oder letzte Bestätigung einer Adresse.</summary>
    public DateTimeOffset LastActivityAt { get; set; }

    /// <summary>Wann die Warnmail verschickt wurde. 30 Tage danach wird gelöscht, außer der Entwickler war vorher da.</summary>
    public DateTimeOffset? RetentionWarningSentAt { get; set; }

    public bool IsEmailConfirmed => EmailConfirmedAt is not null;

    /// <summary>Zählt als Aktivität: Frist beginnt neu, eine laufende Warnung ist erledigt.</summary>
    public void RecordActivity(DateTimeOffset now)
    {
        LastActivityAt = now;
        RetentionWarningSentAt = null;
    }
}

/// <summary>
/// Offener Bestätigungslink für eine E-Mail-Adresse eines Entwickler-Kontos. Gespeichert ist nur der SHA-256-Hash
/// des Tokens, wie bei <see cref="SignupConfirmation"/>.
/// </summary>
public sealed class DeveloperEmailConfirmation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AccountId { get; set; }

    public DeveloperAccount Account { get; set; } = null!;

    /// <summary>Die Adresse, die mit dem Klick bestätigt wird.</summary>
    public required string Email { get; set; }

    public required byte[] TokenHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
