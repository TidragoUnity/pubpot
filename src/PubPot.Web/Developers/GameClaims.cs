using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Games;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Developers;

/// <summary>Grenzen für den Nachweis eines Spiels (Abschnitt "GameClaims", Schritt 13.3, E-088).</summary>
public sealed class GameClaimOptions
{
    public const string SectionName = "GameClaims";

    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Eingaben pro Code, die richtige mitgezählt. Danach ist der Code gesperrt.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Codes pro Spiel in 24 Stunden, über alle Konten. Schützt das Support-Postfach vor einer Mail-Flut.</summary>
    public int MaxCodesPerGamePerDay { get; set; } = 3;

    /// <summary>Codes pro Konto in 24 Stunden.</summary>
    public int MaxCodesPerAccountPerDay { get; set; } = 10;

    public static bool IsValid(GameClaimOptions o) =>
        o.CodeLifetime > TimeSpan.Zero && o.MaxAttempts >= 1 && o.MaxCodesPerGamePerDay >= 1 && o.MaxCodesPerAccountPerDay >= 1;
}

public enum ClaimStartResult
{
    Sent,
    AlreadyYours,
    NotFound,
    NotAGame,
    NoSupportEmail,
    LimitReached,
    SteamFailed,
}

public enum ClaimVerifyResult
{
    Verified,
    WrongCode,
    Locked,
    Expired,
    NotFound,
    SteamFailed,
}

/// <summary>Ein offener Code, wie ihn der Entwickler-Bereich anzeigt.</summary>
public sealed record OpenClaim(Guid Id, long AppId, string GameName, string SentTo, DateTimeOffset ExpiresAt, int AttemptsLeft);

/// <summary>Ein nachgewiesenes Spiel, wie es der Entwickler-Bereich anzeigt.</summary>
public sealed record OwnedGame(long AppId, string Name, GameVerification Method, DateTimeOffset VerifiedAt)
{
    public string StoreUrl => $"https://store.steampowered.com/app/{AppId.ToString(CultureInfo.InvariantCulture)}/";
}

/// <summary>
/// Nachweis, dass ein Spiel zu einem Entwickler-Konto gehört, über die Support-Adresse aus dem Steam-Shop
/// (Weg A, Schritt 13.3, E-088). Der Steam-Login sagt nur, wer jemand ist. Wer den Code aus dem Support-Postfach
/// kennt, hat Zugriff auf eine Adresse, die nur der Entwickler in Steamworks eintragen kann.
/// </summary>
/// <remarks>
/// Weil PubPot dabei Mails an fremde Postfächer schickt, gibt es Limits pro Spiel und pro Konto. Der Code hat 8 Ziffern,
/// gilt 30 Minuten und erlaubt 5 Eingaben. Gespeichert ist nur ein Hash. Erst mit dem richtigen Code wird das Spiel in
/// den Katalog geladen, unbestätigte Anfragen hinterlassen dort nichts.
/// </remarks>
public sealed class GameClaims(
    AppDbContext db,
    SteamStoreClient steam,
    SteamImporter importer,
    TimeProvider time,
    IStringLocalizer<SharedResource> text,
    IOptions<GameClaimOptions> options,
    PubPotMetrics metrics,
    ILogger<GameClaims> log)
{
    public async Task<IReadOnlyList<OwnedGame>> OwnedAsync(Guid accountId, CancellationToken ct) =>
        // Erst sortieren, dann ins Record: Nach einer Eigenschaft des Records kann EF nicht mehr sortieren.
        await (from g in db.DeveloperGames.AsNoTracking()
               where g.AccountId == accountId
               join s in db.SteamGames on g.AppId equals s.AppId
               orderby s.Name
               select new OwnedGame(g.AppId, s.Name, g.Method, g.VerifiedAt))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<OpenClaim>> OpenAsync(Guid accountId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var max = options.Value.MaxAttempts;
        return await db.DeveloperGameClaims.AsNoTracking()
            .Where(c => c.AccountId == accountId && c.CompletedAt == null && c.ExpiresAt > now && c.Attempts < max)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new OpenClaim(c.Id, c.AppId, c.GameName, c.SentTo, c.ExpiresAt, max - c.Attempts))
            .ToListAsync(ct);
    }

    /// <summary>Holt die Support-Adresse bei Steam und schickt einen Code dorthin.</summary>
    public async Task<(ClaimStartResult Result, string? GameName)> StartAsync(Guid accountId, long appId, CancellationToken ct)
    {
        var result = await StartCoreAsync(accountId, appId, ct);
        metrics.GameClaim(result.Result switch
        {
            ClaimStartResult.Sent => GameClaimEvent.Sent,
            ClaimStartResult.NoSupportEmail => GameClaimEvent.NoSupportEmail,
            ClaimStartResult.LimitReached => GameClaimEvent.Limited,
            ClaimStartResult.SteamFailed => GameClaimEvent.SteamFailed,
            ClaimStartResult.NotFound or ClaimStartResult.NotAGame => GameClaimEvent.NotFound,
            _ => GameClaimEvent.AlreadyYours,
        });
        return result;
    }

    private async Task<(ClaimStartResult Result, string? GameName)> StartCoreAsync(Guid accountId, long appId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var o = options.Value;
        if (await db.DeveloperGames.AnyAsync(g => g.AccountId == accountId && g.AppId == appId, ct))
        {
            return (ClaimStartResult.AlreadyYours, null);
        }

        var dayAgo = now.AddDays(-1);
        if (await db.DeveloperGameClaims.CountAsync(c => c.AccountId == accountId && c.CreatedAt > dayAgo, ct) >= o.MaxCodesPerAccountPerDay
            || await db.DeveloperGameClaims.CountAsync(c => c.AppId == appId && c.CreatedAt > dayAgo, ct) >= o.MaxCodesPerGamePerDay)
        {
            return (ClaimStartResult.LimitReached, null);
        }

        (SteamLookup Status, SteamSupportInfo? Info) lookup;
        try
        {
            lookup = await steam.GetSupportInfoAsync(appId, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Support-Adresse von {AppId} nicht abrufbar ({Error}).", appId, ex.GetType().Name);
            return (ClaimStartResult.SteamFailed, null);
        }

        switch (lookup)
        {
            case (SteamLookup.Failed, _):
                return (ClaimStartResult.SteamFailed, null);
            case (SteamLookup.NotFound, _) or (_, null):
                return (ClaimStartResult.NotFound, null);
        }

        var info = lookup.Info!;
        if (info.Type != "game")
        {
            return (ClaimStartResult.NotAGame, info.Name);
        }

        if (info.Email is not { } email)
        {
            return (ClaimStartResult.NoSupportEmail, info.Name);
        }

        // Ein neuer Code ersetzt einen noch offenen für dasselbe Spiel.
        await db.DeveloperGameClaims
            .Where(c => c.AccountId == accountId && c.AppId == appId && c.CompletedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, now), ct);

        var code = RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8", CultureInfo.InvariantCulture);
        var claim = new DeveloperGameClaim
        {
            AccountId = accountId,
            AppId = appId,
            GameName = info.Name.Length > 200 ? info.Name[..200] : info.Name,
            SentTo = Mask(email),
            CodeHash = [],
            CreatedAt = now,
            ExpiresAt = now + o.CodeLifetime,
        };
        claim.CodeHash = Hash(claim.Id, code);
        db.DeveloperGameClaims.Add(claim);
        db.OutboxEmails.Add(CodeEmail(email, claim.GameName, appId, code, now));
        await db.SaveChangesAsync(ct);

        // Ohne Adresse und ohne Code im Log.
        log.LogInformation("Code für Spiel {AppId} an die Support-Adresse eingereiht (Konto {AccountId}).", appId, accountId);
        return (ClaimStartResult.Sent, claim.GameName);
    }

    /// <summary>Prüft den eingegebenen Code. Richtig: Spiel in den Katalog laden (falls nötig) und dem Konto zuordnen.</summary>
    public async Task<ClaimVerifyResult> VerifyAsync(Guid accountId, Guid claimId, string? input, CancellationToken ct)
    {
        var result = await VerifyCoreAsync(accountId, claimId, input, ct);
        metrics.GameClaim(result switch
        {
            ClaimVerifyResult.Verified => GameClaimEvent.Verified,
            ClaimVerifyResult.WrongCode => GameClaimEvent.WrongCode,
            ClaimVerifyResult.Locked => GameClaimEvent.Locked,
            ClaimVerifyResult.Expired => GameClaimEvent.Expired,
            ClaimVerifyResult.SteamFailed => GameClaimEvent.SteamFailed,
            _ => GameClaimEvent.NotFound,
        });
        return result;
    }

    private async Task<ClaimVerifyResult> VerifyCoreAsync(Guid accountId, Guid claimId, string? input, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var max = options.Value.MaxAttempts;
        var claim = await db.DeveloperGameClaims.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == claimId && c.AccountId == accountId && c.CompletedAt == null, ct);
        if (claim is null)
        {
            return ClaimVerifyResult.NotFound;
        }

        if (claim.ExpiresAt <= now)
        {
            return ClaimVerifyResult.Expired;
        }

        // Erst einen Versuch verbrauchen, dann vergleichen. So helfen auch viele gleichzeitige Anfragen nicht beim Raten.
        var reserved = await db.DeveloperGameClaims
            .Where(c => c.Id == claimId && c.CompletedAt == null && c.Attempts < max)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts + 1), ct);
        if (reserved == 0)
        {
            return ClaimVerifyResult.Locked;
        }

        var code = new string((input ?? "").Where(char.IsAsciiDigit).ToArray());
        if (code.Length != 8 || !CryptographicOperations.FixedTimeEquals(Hash(claim.Id, code), claim.CodeHash))
        {
            return claim.Attempts + 1 >= max ? ClaimVerifyResult.Locked : ClaimVerifyResult.WrongCode;
        }

        if (!await db.SteamGames.AnyAsync(g => g.AppId == claim.AppId, ct)
            && await importer.ImportAsync(claim.AppId, ct) is not (SteamImportResult.Imported or SteamImportResult.Updated))
        {
            // Der Code war richtig, nur Steam hakt: Versuch zurückgeben, damit es gleich noch einmal geht.
            await db.DeveloperGameClaims.Where(c => c.Id == claimId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts - 1), ct);
            return ClaimVerifyResult.SteamFailed;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.DeveloperGameClaims.Where(c => c.Id == claimId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CompletedAt, now), ct);
        if (!await db.DeveloperGames.AnyAsync(g => g.AccountId == accountId && g.AppId == claim.AppId, ct))
        {
            db.DeveloperGames.Add(new DeveloperGame
            {
                AccountId = accountId,
                AppId = claim.AppId,
                Method = GameVerification.SupportEmail,
                VerifiedAt = now,
            });
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        log.LogInformation("Spiel {AppId} über die Support-Adresse nachgewiesen (Konto {AccountId}).", claim.AppId, accountId);
        return ClaimVerifyResult.Verified;
    }

    /// <summary>Der Entwickler nimmt ein Spiel selbst aus seinem Konto.</summary>
    public async Task<bool> RemoveAsync(Guid accountId, long appId, CancellationToken ct) =>
        await db.DeveloperGames.Where(g => g.AccountId == accountId && g.AppId == appId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>„support@stardewvalley.net“ wird zu „s•••@stardewvalley.net“. Genug, um die Adresse wiederzuerkennen.</summary>
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? "•••" : $"{email[0]}•••{email[at..]}";
    }

    private static byte[] Hash(Guid claimId, string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{claimId:N}:{code}"));

    /// <summary>
    /// Zweisprachige Text-Mail an die Support-Adresse: Wir wissen nicht, wer sie liest. Ohne Namen oder Steam-Konto der
    /// anfragenden Person, die gehen das Postfach nichts an.
    /// </summary>
    private OutboxEmail CodeEmail(string email, string gameName, long appId, string code, DateTimeOffset now)
    {
        var minutes = (int)options.Value.CodeLifetime.TotalMinutes;
        var id = appId.ToString(CultureInfo.InvariantCulture);
        var spaced = $"{code[..4]} {code[4..]}";
        string Part(string language) => CurrentLanguage.InCulture(language, () => string.Join("\n",
            text["Mail.Claim.Hello"],
            "",
            text["Mail.Claim.Intro", gameName, id],
            "",
            "    " + spaced,
            "",
            text["Mail.Claim.Note", minutes],
            "",
            text["Mail.SignOff"],
            "PubPot"));
        var subject = CurrentLanguage.InCulture("de", () => text["Mail.Claim.Subject", gameName].Value)
            + " / " + CurrentLanguage.InCulture("en", () => text["Mail.Claim.Subject", gameName].Value);
        return new OutboxEmail
        {
            To = email,
            Subject = subject.Length > 200 ? subject[..200] : subject,
            TextBody = Part("de") + "\n\n---\n\n" + Part("en"),
            CreatedAt = now,
            NextAttemptAt = now,
        };
    }
}
