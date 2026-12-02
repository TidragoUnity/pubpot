using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Npgsql;
using PubPot.Web.Data;
using PubPot.Web.Localization;
using PubPot.Web.Signups;
using PubPot.Web.Spam;

namespace PubPot.Web.Developers;

/// <summary>Ergebnis von „Speichern“ im Entwickler-Bereich.</summary>
public enum DeveloperSaveResult
{
    /// <summary>Gespeichert, die Adresse ist schon bestätigt.</summary>
    Saved,

    /// <summary>Gespeichert, für die (neue) Adresse ist eine Bestätigungsmail unterwegs.</summary>
    ConfirmationSent,

    /// <summary>Gespeichert, aber gerade erst eine Mail geschickt: keine weitere (Schutz vor Mail-Fluten).</summary>
    ConfirmationCooldown,
}

/// <summary>
/// Entwickler-Konten (Schritt 13.2, E-087): anlegen, E-Mail-Adresse per Double-Opt-in bestätigen, ansehen,
/// herunterladen, löschen. Gefunden wird ein Konto nur über die Steam-ID aus dem Login-Cookie.
/// </summary>
/// <remarks>
/// Den Namen übernimmt PubPot sofort, der Entwickler ist ja über Steam angemeldet. Eine neue E-Mail-Adresse gilt erst,
/// wenn der Link in der Mail an diese Adresse angeklickt wurde. Bis dahin bleibt die alte Adresse gültig. So kann
/// niemand mit einer fremden Adresse Mails von PubPot an Dritte auslösen, die als „bestätigt“ gelten.
/// </remarks>
public sealed class DeveloperAccounts(
    AppDbContext db,
    TimeProvider time,
    LinkBuilder links,
    IStringLocalizer<SharedResource> text,
    IOptions<SpamOptions> spam,
    ILogger<DeveloperAccounts> log)
{
    /// <summary>Besuche zählen höchstens so oft als Aktivität, damit nicht jeder Seitenaufruf in die Datenbank schreibt.</summary>
    public static readonly TimeSpan ActivityResolution = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public Task<DeveloperAccount?> FindAsync(DeveloperIdentity developer, CancellationToken ct) =>
        db.DeveloperAccounts.SingleOrDefaultAsync(a => a.SteamId == developer.SteamId, ct);

    /// <summary>Die Adresse, deren Bestätigung noch aussteht, oder <c>null</c>.</summary>
    public Task<string?> PendingEmailAsync(Guid accountId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.DeveloperEmailConfirmations.AsNoTracking()
            .Where(c => c.AccountId == accountId && c.ExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => c.Email)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Besuch im Entwickler-Bereich: zählt für die Aufbewahrungsfrist, eine laufende Warnung ist erledigt.</summary>
    public async Task TouchAsync(DeveloperAccount account, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (account.RetentionWarningSentAt is null && now - account.LastActivityAt < ActivityResolution)
        {
            return;
        }

        account.RecordActivity(now);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Konto anlegen oder Name und Adresse ändern. Eine neue Adresse bekommt eine Bestätigungsmail.</summary>
    public async Task<DeveloperSaveResult> SaveAsync(
        DeveloperIdentity developer, string name, string email, string language, CancellationToken ct)
    {
        try
        {
            return await SaveCoreAsync(developer, name, email, language, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Zweimal gleichzeitig „Konto anlegen“ (Doppelklick): Der zweite trifft auf den eindeutigen Index.
            db.ChangeTracker.Clear();
            return await SaveCoreAsync(developer, name, email, language, ct);
        }
    }

    private async Task<DeveloperSaveResult> SaveCoreAsync(
        DeveloperIdentity developer, string name, string email, string language, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        name = name.Trim();
        email = email.Trim();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await FindAsync(developer, ct);
        var isNew = account is null;
        if (account is null)
        {
            account = new DeveloperAccount
            {
                SteamId = developer.SteamId,
                Name = name,
                Language = language,
                CreatedAt = now,
            };
            db.DeveloperAccounts.Add(account);
        }

        account.Name = name;
        account.Language = language;
        account.UpdatedAt = now;
        account.RecordActivity(now);

        DeveloperSaveResult result;
        if (account.Email is not null && SameAddress(account.Email, email))
        {
            // Zurück zur bestätigten Adresse: Eine noch offene Änderung ist damit hinfällig.
            await db.DeveloperEmailConfirmations.Where(c => c.AccountId == account.Id).ExecuteDeleteAsync(ct);
            result = DeveloperSaveResult.Saved;
        }
        else
        {
            var lastLinkAt = await db.DeveloperEmailConfirmations.Where(c => c.AccountId == account.Id)
                .MaxAsync(c => (DateTimeOffset?)c.CreatedAt, ct);
            if (lastLinkAt is not null && now - lastLinkAt < spam.Value.MailCooldown)
            {
                result = DeveloperSaveResult.ConfirmationCooldown;
            }
            else
            {
                // Gültig ist nur der neueste Link.
                await db.DeveloperEmailConfirmations.Where(c => c.AccountId == account.Id).ExecuteDeleteAsync(ct);
                var (token, hash) = ConfirmationToken.Create();
                db.DeveloperEmailConfirmations.Add(new DeveloperEmailConfirmation
                {
                    Account = account,
                    Email = email,
                    TokenHash = hash,
                    CreatedAt = now,
                    ExpiresAt = now + ConfirmationToken.Lifetime,
                });
                db.OutboxEmails.Add(ConfirmationEmail(name, email, language, token, now));
                result = DeveloperSaveResult.ConfirmationSent;
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        // Ohne Name, Adresse oder Steam-ID im Log.
        log.LogInformation("Entwickler-Konto {AccountId} {Action}. {Mail}", account.Id, isNew ? "angelegt" : "geändert",
            result switch
            {
                DeveloperSaveResult.ConfirmationSent => "Bestätigungsmail eingereiht.",
                DeveloperSaveResult.ConfirmationCooldown => "Keine neue Mail (Sperrfrist gegen Mail-Fluten).",
                _ => "Adresse unverändert.",
            });
        return result;
    }

    /// <summary>Vorprüfung für die Bestätigungsseite (ändert nichts).</summary>
    public async Task<ConfirmationStatus> CheckAsync(string? token, CancellationToken ct)
    {
        var confirmation = await FindConfirmationAsync(token, ct);
        return confirmation is null ? ConfirmationStatus.Invalid
            : confirmation.ExpiresAt <= time.GetUtcNow() ? ConfirmationStatus.Expired
            : ConfirmationStatus.Valid;
    }

    /// <summary>Übernimmt die Adresse aus dem Link. Der Link ist danach verbraucht.</summary>
    public async Task<ConfirmationStatus> ConfirmAsync(string? token, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var confirmation = await FindConfirmationAsync(token, ct);
        if (confirmation is null)
        {
            return ConfirmationStatus.Invalid;
        }

        if (confirmation.ExpiresAt <= now)
        {
            return ConfirmationStatus.Expired;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = confirmation.Account;
        account.Email = confirmation.Email;
        account.EmailConfirmedAt = now;
        account.UpdatedAt = now;
        account.RecordActivity(now);
        await db.SaveChangesAsync(ct);
        await db.DeveloperEmailConfirmations.Where(c => c.AccountId == account.Id).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);

        log.LogInformation("E-Mail-Adresse von Entwickler-Konto {AccountId} bestätigt.", account.Id);
        return ConfirmationStatus.Valid;
    }

    /// <summary>
    /// Löscht das Konto samt offener Links. Mails im Mail-Ausgang an seine Adressen gehen mit, solange keine Anmeldung
    /// und kein anderes Konto dieselbe Adresse nutzt. <c>false</c>, wenn es das Konto nicht (mehr) gibt.
    /// </summary>
    public async Task<bool> DeleteAsync(Guid accountId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await db.DeveloperAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null)
        {
            return false;
        }

        var pending = await db.DeveloperEmailConfirmations.Where(c => c.AccountId == accountId).Select(c => c.Email).ToListAsync(ct);
        var addresses = pending.Append(account.Email).OfType<string>().Select(Signup.NormalizeEmail).Distinct().ToList();

        // Links hängen per ON DELETE CASCADE dran.
        await db.DeveloperAccounts.Where(a => a.Id == accountId).ExecuteDeleteAsync(ct);
        foreach (var address in addresses)
        {
            var stillUsed = await db.Signups.AnyAsync(s => s.NormalizedEmail == address, ct)
                || await db.DeveloperAccounts.AnyAsync(a => a.Email != null && a.Email.ToLower() == address, ct)
                || await db.DeveloperEmailConfirmations.AnyAsync(c => c.Email.ToLower() == address, ct);
            if (!stillUsed)
            {
                // Auch schon versendete Mails: Sie enthalten die Adresse und würden sonst noch 7 Tage gespeichert.
                await db.OutboxEmails.Where(m => m.To.ToLower() == address).ExecuteDeleteAsync(ct);
            }
        }

        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Alles, was PubPot zu diesem Entwickler speichert, als JSON (Auskunft, Art. 15 DSGVO, und Mitnahme, Art. 20).
    /// TODO: anwaltlich prüfen lassen.
    /// </summary>
    public byte[] Export(DeveloperIdentity developer, DeveloperAccount? account, string? pendingEmail, IReadOnlyList<OwnedGame> games,
        IReadOnlyList<DeveloperGameRequest> requests) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            exportedAt = time.GetUtcNow(),
            steamLogin = new
            {
                steamId = developer.SteamId,
                note = "Die Steam-ID steht im Login-Cookie in deinem Browser und, wenn du ein Konto angelegt hast, im Konto.",
            },
            account = account is null ? null : new
            {
                id = account.Id,
                steamId = account.SteamId,
                name = account.Name,
                email = account.Email,
                emailConfirmedAt = account.EmailConfirmedAt,
                pendingEmail,
                language = account.Language,
                createdAt = account.CreatedAt,
                updatedAt = account.UpdatedAt,
                lastActivityAt = account.LastActivityAt,
                retentionWarningSentAt = account.RetentionWarningSentAt,
                games = games.Select(g => new { appId = g.AppId, name = g.Name, method = g.Method.ToString(), verifiedAt = g.VerifiedAt }),
                gameRequests = requests.Select(r => new
                {
                    appId = r.AppId,
                    name = r.GameName,
                    reason = r.Reason,
                    status = r.Status.ToString(),
                    createdAt = r.CreatedAt,
                    decidedAt = r.DecidedAt,
                }),
            },
        }, Json);

    private static bool SameAddress(string a, string b) => Signup.NormalizeEmail(a) == Signup.NormalizeEmail(b);

    private async Task<DeveloperEmailConfirmation?> FindConfirmationAsync(string? token, CancellationToken ct)
    {
        if (!ConfirmationToken.LooksValid(token))
        {
            return null;
        }

        var hash = ConfirmationToken.Hash(token!);
        return await db.DeveloperEmailConfirmations.Include(c => c.Account).SingleOrDefaultAsync(c => c.TokenHash == hash, ct);
    }

    /// <summary>Text-Mail in der gewählten Sprache, wie die Bestätigungsmail der Anmeldung (E-021).</summary>
    private OutboxEmail ConfirmationEmail(string name, string email, string language, string token, DateTimeOffset now)
    {
        var link = links.Absolute($"/{language}/dev/confirm?token={token}");
        return CurrentLanguage.InCulture(language, () => new OutboxEmail
        {
            To = email,
            Subject = text["Mail.Dev.Confirm.Subject"],
            TextBody = string.Join("\n",
                text["Mail.Greeting", name],
                "",
                text["Mail.Dev.Confirm.Intro"],
                "",
                link,
                "",
                text["Mail.Dev.Confirm.Note"],
                "",
                text["Mail.Dev.NotYou"],
                "",
                text["Mail.SignOff"],
                "PubPot"),
            CreatedAt = now,
            NextAttemptAt = now,
        });
    }
}
