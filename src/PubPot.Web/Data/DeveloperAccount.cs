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

/// <summary>Wie ein Entwickler nachgewiesen hat, dass ihm ein Spiel gehört (Schritt 13.3, E-088). Als Text gespeichert.</summary>
public enum GameVerification
{
    /// <summary>Weg A: Code an die Support-Adresse aus dem Steam-Shop.</summary>
    SupportEmail = 1,

    /// <summary>Weg C: Freigabe von Hand im Admin-Bereich (Schritt 13.4).</summary>
    Manual = 2,
}

/// <summary>
/// Ein Spiel, das nachweislich zu einem Entwickler-Konto gehört (Schritt 13.3, E-088). Mehrere Konten pro Spiel sind
/// erlaubt (Team), jedes weist es selbst nach.
/// </summary>
public sealed class DeveloperGame
{
    public Guid AccountId { get; set; }

    public long AppId { get; set; }

    public GameVerification Method { get; set; }

    public DateTimeOffset VerifiedAt { get; set; }
}

/// <summary>
/// Ein verschickter Code für den Nachweis eines Spiels (Weg A, Schritt 13.3, E-088). Gespeichert ist nur ein Hash des
/// Codes und die gekürzte Adresse für die Anzeige. Die Zeilen bleiben einen Tag lang stehen, sie zählen für die Limits.
/// </summary>
public sealed class DeveloperGameClaim
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AccountId { get; set; }

    public long AppId { get; set; }

    /// <summary>Name des Spiels bei Steam zum Zeitpunkt der Anfrage, für die Anzeige.</summary>
    public required string GameName { get; set; }

    /// <summary>Gekürzte Support-Adresse, z. B. <c>s•••@stardewvalley.net</c>. Die volle Adresse speichern wir nicht.</summary>
    public required string SentTo { get; set; }

    /// <summary>SHA-256 aus ID und Code (32 Byte).</summary>
    public required byte[] CodeHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Alle Eingaben, auch die richtige. Nach dem Höchstwert ist der Code gesperrt.</summary>
    public int Attempts { get; set; }

    /// <summary>Gesetzt, sobald der richtige Code eingegeben wurde. Danach gilt er nicht mehr.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>Stand eines Antrags auf Freigabe von Hand (Schritt 13.4). Als Text gespeichert.</summary>
public enum GameRequestStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// Antrag eines Entwicklers, ein Spiel von Hand freizugeben (Weg C, Schritt 13.4, E-089): wenn es im Steam-Shop keine
/// Support-Adresse gibt oder der Entwickler an das Postfach nicht herankommt. Der Admin prüft und entscheidet.
/// </summary>
public sealed class DeveloperGameRequest
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AccountId { get; set; }

    public long AppId { get; set; }

    /// <summary>Name des Spiels bei Steam zum Zeitpunkt des Antrags.</summary>
    public required string GameName { get; set; }

    /// <summary>Begründung des Entwicklers, z. B. „Ich bin Lead Developer bei …, unsere Support-Adresse ist ein Ticketsystem“.</summary>
    public required string Reason { get; set; }

    public GameRequestStatus Status { get; set; } = GameRequestStatus.Pending;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }
}
