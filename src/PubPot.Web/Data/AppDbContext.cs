using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace PubPot.Web.Data;

/// <summary>
/// Datenbank der Web-App (PostgreSQL, Datenbank "pubpot").
/// Tabellen und Spalten heißen snake_case (<c>signup_confirmations.token_hash</c>), wie in Postgres üblich.
/// Schema-Änderungen nur über EF-Migrationen: <c>dotnet ef migrations add &lt;Name&gt;</c> im Projektordner.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public const int AdminNoteMaxLength = 4000;

    /// <summary>Begründung eines Antrags auf Freigabe von Hand (Schritt 13.4).</summary>
    public const int GameRequestReasonMaxLength = 1000;

    /// <summary>
    /// Gemeinsame Einstellungen für die App und für Werkzeuge (<c>dotnet ef</c>, Migrations-Bundle).
    /// </summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString)
    {
        // Kerberos/GSSAPI nutzen wir nicht. Sonst versucht Npgsql, libgssapi zu laden, und schreibt im schlanken
        // Container-Image eine harmlose, aber verwirrende Fehlermeldung ins Log (wie beim Worker).
        var connection = new NpgsqlConnectionStringBuilder(connectionString) { GssEncryptionMode = GssEncryptionMode.Disable };
        return options.UseNpgsql(connection.ConnectionString).UseSnakeCaseNamingConvention();
    }

    public DbSet<Signup> Signups => Set<Signup>();

    public DbSet<SignupConfirmation> SignupConfirmations => Set<SignupConfirmation>();

    public DbSet<OutboxEmail> OutboxEmails => Set<OutboxEmail>();

    public DbSet<SteamGame> SteamGames => Set<SteamGame>();

    public DbSet<SteamGameImage> SteamGameImages => Set<SteamGameImage>();

    public DbSet<CatalogTestCreator> CatalogTestCreators => Set<CatalogTestCreator>();

    public DbSet<SteamPlayerSample> SteamPlayerSamples => Set<SteamPlayerSample>();

    public DbSet<SteamReviewCount> SteamReviewCounts => Set<SteamReviewCount>();

    /// <summary>Konten von Entwicklern mit Steam-Login (Schritt 13.2, E-087).</summary>
    public DbSet<DeveloperAccount> DeveloperAccounts => Set<DeveloperAccount>();

    public DbSet<DeveloperEmailConfirmation> DeveloperEmailConfirmations => Set<DeveloperEmailConfirmation>();

    /// <summary>Nachgewiesene Spiele und verschickte Codes (Schritt 13.3, E-088).</summary>
    public DbSet<DeveloperGame> DeveloperGames => Set<DeveloperGame>();

    public DbSet<DeveloperGameClaim> DeveloperGameClaims => Set<DeveloperGameClaim>();

    /// <summary>Anträge auf Freigabe von Hand (Schritt 13.4, E-089).</summary>
    public DbSet<DeveloperGameRequest> DeveloperGameRequests => Set<DeveloperGameRequest>();

    /// <summary>
    /// Schlüssel von ASP.NET Data Protection (Antiforgery, Formular-Zeitstempel, später Admin-Login).
    /// In der Datenbank statt im Container, damit sie Neustarts und Deploys überleben.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Signup>(e =>
        {
            e.ToTable("signups");
            e.HasDiscriminator(s => s.Kind)
                .HasValue<DeveloperSignup>(SignupKind.Developer)
                .HasValue<CreatorSignup>(SignupKind.Creator);
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);

            e.Property(s => s.Email).HasMaxLength(254);
            e.Property(s => s.NormalizedEmail).HasMaxLength(254);
            e.Property(s => s.Name).HasMaxLength(100);
            e.Property(s => s.Language).HasMaxLength(5);
            e.Property(s => s.Message).HasMaxLength(2000);
            e.Property(s => s.ConsentVersion).HasMaxLength(20);
            e.Property(s => s.PipelineStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.AdminNote).HasMaxLength(AdminNoteMaxLength);

            // Zusammenführen statt doppelt speichern: pro E-Mail und Rolle höchstens eine Anmeldung.
            e.HasIndex(s => new { s.Kind, s.NormalizedEmail }).IsUnique();
            // Für den Aufräum-Job: unbestätigt und letzte Einreichung älter als 30 Tage.
            e.HasIndex(s => new { s.ConfirmedAt, s.UpdatedAt });
            e.Property(s => s.RetentionTokenHash).HasMaxLength(32);
            e.HasIndex(s => s.RetentionTokenHash).IsUnique();
            e.Ignore(s => s.IsConfirmed);
        });

        modelBuilder.Entity<DeveloperSignup>(e =>
        {
            e.Property(s => s.Studio).HasMaxLength(100);
            e.Property(s => s.GameTitle).HasMaxLength(150);
            e.Ignore(s => s.SteamUrl);
        });

        modelBuilder.Entity<CreatorSignup>(e =>
        {
            e.Property(s => s.Channel).HasMaxLength(200);
            e.Property(s => s.Genres).HasMaxLength(200);
            e.Property(s => s.AudienceSize).HasConversion<string>().HasMaxLength(20);
            // Twitch-IDs sind Zahlen als Text, Login-Namen höchstens 25 Zeichen. Etwas Luft für Änderungen bei Twitch.
            e.Property(s => s.TwitchUserId).HasMaxLength(32);
            e.Property(s => s.TwitchLogin).HasMaxLength(50);
            // NULL zählt in PostgreSQL nie als doppelt: Beliebig viele Anmeldungen ohne Twitch, jedes Konto nur einmal.
            e.HasIndex(s => s.TwitchUserId).IsUnique();
            e.Ignore(s => s.IsTwitchVerified);
        });

        modelBuilder.Entity<SignupConfirmation>(e =>
        {
            e.ToTable("signup_confirmations");
            e.HasOne(c => c.Signup).WithMany().HasForeignKey(c => c.SignupId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.TokenHash).HasMaxLength(32);
            e.HasIndex(c => c.TokenHash).IsUnique();
            e.Property(c => c.PendingChanges).HasColumnType("jsonb");
        });

        modelBuilder.Entity<DataProtectionKey>(e => e.ToTable("data_protection_keys"));

        modelBuilder.Entity<OutboxEmail>(e =>
        {
            e.ToTable("outbox_emails");
            e.Property(m => m.To).HasMaxLength(254);
            e.Property(m => m.Subject).HasMaxLength(200);
            e.Property(m => m.LastError).HasMaxLength(1000);
            // Der Versanddienst sucht "noch nicht versendet und fällig".
            e.HasIndex(m => new { m.SentAt, m.NextAttemptAt });
        });

        // Spiele von Steam (Schritt 8.4, E-065). Die App-ID kommt von Steam, nicht aus der Datenbank.
        modelBuilder.Entity<SteamGame>(e =>
        {
            e.ToTable("steam_games");
            e.HasKey(g => g.AppId);
            e.Property(g => g.AppId).ValueGeneratedNever();
            e.Property(g => g.Name).HasMaxLength(200);
            e.Property(g => g.ShortDescriptionDe).HasMaxLength(2000);
            e.Property(g => g.ShortDescriptionEn).HasMaxLength(2000);
            e.Property(g => g.GenresDe).HasMaxLength(500);
            e.Property(g => g.GenresEn).HasMaxLength(500);
            e.Property(g => g.Developers).HasMaxLength(500);
            e.Property(g => g.Publishers).HasMaxLength(500);
            e.Property(g => g.ReleaseDate).HasMaxLength(100);
            e.Property(g => g.Currency).HasMaxLength(3);
            e.Property(g => g.Website).HasMaxLength(500);
            e.Property(g => g.TwitchCategoryId).HasMaxLength(32);
            e.Property(g => g.TwitchCategoryName).HasMaxLength(200);
            e.Ignore(g => g.StoreUrl);
            e.HasMany(g => g.Images).WithOne().HasForeignKey(i => i.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SteamGameImage>(e =>
        {
            e.ToTable("steam_game_images");
            e.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.ContentType).HasMaxLength(50);
            e.HasIndex(i => new { i.AppId, i.Kind, i.Position }).IsUnique();
        });

        // Test-Creator im Katalog-Entwurf (Schritt 10.1, E-070). Ein Kanal höchstens einmal pro Spiel.
        modelBuilder.Entity<CatalogTestCreator>(e =>
        {
            e.ToTable("catalog_test_creators");
            e.HasKey(c => new { c.AppId, c.TwitchUserId });
            e.Property(c => c.TwitchUserId).HasMaxLength(32);
            e.Property(c => c.TwitchLogin).HasMaxLength(50);
            e.HasOne<SteamGame>().WithMany().HasForeignKey(c => c.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        // Spielerzahlen und Reviews von Steam (Schritt 11.1, E-075). Der Schlüssel dient auch als Index für den Verlauf
        // eines Spiels. Löschen eines Spiels löscht seine Werte mit.
        modelBuilder.Entity<SteamPlayerSample>(e =>
        {
            e.ToTable("steam_player_samples");
            e.HasKey(p => new { p.AppId, p.TakenAt });
            e.HasOne<SteamGame>().WithMany().HasForeignKey(p => p.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SteamReviewCount>(e =>
        {
            e.ToTable("steam_review_counts");
            e.HasKey(r => new { r.AppId, r.Day });
            e.HasOne<SteamGame>().WithMany().HasForeignKey(r => r.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        // Entwickler-Konten (Schritt 13.2, E-087). Ein Steam-Konto höchstens einmal.
        modelBuilder.Entity<DeveloperAccount>(e =>
        {
            e.ToTable("developer_accounts");
            e.Property(a => a.SteamId).HasMaxLength(17);
            e.HasIndex(a => a.SteamId).IsUnique();
            e.Property(a => a.Name).HasMaxLength(100);
            e.Property(a => a.Email).HasMaxLength(254);
            e.Property(a => a.Language).HasMaxLength(5);
            // Für den Aufräum-Job: lange nicht da, gewarnt oder nie bestätigt.
            e.HasIndex(a => a.LastActivityAt);
            e.HasIndex(a => a.RetentionWarningSentAt);
            e.Ignore(a => a.IsEmailConfirmed);
        });

        modelBuilder.Entity<DeveloperEmailConfirmation>(e =>
        {
            e.ToTable("developer_email_confirmations");
            e.HasOne(c => c.Account).WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.Email).HasMaxLength(254);
            e.Property(c => c.TokenHash).HasMaxLength(32);
            e.HasIndex(c => c.TokenHash).IsUnique();
        });

        // Nachgewiesene Spiele (Schritt 13.3, E-088): ein Spiel höchstens einmal pro Konto. Löschen des Kontos oder des
        // Spiels im Admin-Bereich löscht die Zuordnung mit.
        modelBuilder.Entity<DeveloperGame>(e =>
        {
            e.ToTable("developer_games");
            e.HasKey(g => new { g.AccountId, g.AppId });
            e.Property(g => g.Method).HasConversion<string>().HasMaxLength(20);
            e.HasOne<DeveloperAccount>().WithMany().HasForeignKey(g => g.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SteamGame>().WithMany().HasForeignKey(g => g.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        // Verschickte Codes. Kein Fremdschlüssel aufs Spiel: Es wird erst mit dem richtigen Code in den Katalog geladen.
        modelBuilder.Entity<DeveloperGameClaim>(e =>
        {
            e.ToTable("developer_game_claims");
            e.Property(c => c.GameName).HasMaxLength(200);
            e.Property(c => c.SentTo).HasMaxLength(254);
            e.Property(c => c.CodeHash).HasMaxLength(32);
            e.HasOne<DeveloperAccount>().WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Cascade);
            // Für die Limits: Codes pro Spiel und pro Konto in den letzten 24 Stunden.
            e.HasIndex(c => new { c.AppId, c.CreatedAt });
            e.HasIndex(c => new { c.AccountId, c.CreatedAt });
        });

        // Anträge auf Freigabe von Hand. Wie bei den Codes kein Fremdschlüssel aufs Spiel: Es kommt erst mit der
        // Freigabe in den Katalog.
        modelBuilder.Entity<DeveloperGameRequest>(e =>
        {
            e.ToTable("developer_game_requests");
            e.Property(r => r.GameName).HasMaxLength(200);
            e.Property(r => r.Reason).HasMaxLength(GameRequestReasonMaxLength);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne<DeveloperAccount>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => new { r.Status, r.CreatedAt });
        });
    }
}
