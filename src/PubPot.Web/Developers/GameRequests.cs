using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PubPot.Web.Data;
using PubPot.Web.Games;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;
using PubPot.Web.Notifications;

namespace PubPot.Web.Developers;

public enum GameRequestResult
{
    Requested,
    AlreadyYours,
    AlreadyRequested,
    TooMany,
    EmailNotConfirmed,
    NotFound,
    NotAGame,
    SteamFailed,
}

public enum GameDecisionResult
{
    Done,
    NotFound,
    SteamFailed,
}

/// <summary>Ein offener Antrag, wie ihn der Entwickler sieht.</summary>
public sealed record PendingGameRequest(Guid Id, long AppId, string GameName, DateTimeOffset CreatedAt);

/// <summary>Ein offener Antrag, wie ihn der Admin sieht: mit Begründung und Angaben zum Konto.</summary>
public sealed record AdminGameRequest(
    Guid Id, long AppId, string GameName, string Reason, DateTimeOffset CreatedAt, string DeveloperName, string? DeveloperEmail, string SteamId);

/// <summary>Eine Zuordnung Konto ↔ Spiel für die Admin-Liste.</summary>
public sealed record AdminGameOwnership(
    Guid AccountId, string DeveloperName, string SteamId, long AppId, string GameName, GameVerification Method, DateTimeOffset VerifiedAt);

/// <summary>
/// Spiel nachweisen von Hand (Weg C, Schritt 13.4, E-089): Der Entwickler stellt einen Antrag mit Begründung, das Team
/// bekommt einen Hinweis ohne persönliche Daten, der Admin nimmt an oder lehnt ab. Dazu kann der Admin jede Zuordnung
/// wieder entziehen. Der Entwickler bekommt jedes Mal eine Mail an seine bestätigte Adresse.
/// </summary>
public sealed class GameRequests(
    AppDbContext db,
    SteamStoreClient steam,
    SteamImporter importer,
    TimeProvider time,
    LinkBuilder links,
    IStringLocalizer<SharedResource> text,
    SignupNotifier notifier,
    PubPotMetrics metrics,
    ILogger<GameRequests> log)
{
    /// <summary>Mehr offene Anträge pro Konto braucht niemand, der ehrlich ist.</summary>
    public const int MaxPendingPerAccount = 5;

    public async Task<IReadOnlyList<PendingGameRequest>> PendingAsync(Guid accountId, CancellationToken ct) =>
        await db.DeveloperGameRequests.AsNoTracking()
            .Where(r => r.AccountId == accountId && r.Status == GameRequestStatus.Pending)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new PendingGameRequest(r.Id, r.AppId, r.GameName, r.CreatedAt))
            .ToListAsync(ct);

    /// <summary>Alle Anträge des Kontos samt Begründung, für den Datei-Export.</summary>
    public async Task<IReadOnlyList<DeveloperGameRequest>> AllAsync(Guid accountId, CancellationToken ct) =>
        await db.DeveloperGameRequests.AsNoTracking().Where(r => r.AccountId == accountId).OrderBy(r => r.CreatedAt).ToListAsync(ct);

    /// <summary>Antrag stellen. Nur mit bestätigter Adresse, sonst erreicht die Entscheidung niemanden.</summary>
    public async Task<GameRequestResult> CreateAsync(DeveloperAccount account, long appId, string reason, CancellationToken ct)
    {
        if (!account.IsEmailConfirmed)
        {
            return GameRequestResult.EmailNotConfirmed;
        }

        if (await db.DeveloperGames.AnyAsync(g => g.AccountId == account.Id && g.AppId == appId, ct))
        {
            return GameRequestResult.AlreadyYours;
        }

        var pending = db.DeveloperGameRequests.Where(r => r.AccountId == account.Id && r.Status == GameRequestStatus.Pending);
        if (await pending.AnyAsync(r => r.AppId == appId, ct))
        {
            return GameRequestResult.AlreadyRequested;
        }

        if (await pending.CountAsync(ct) >= MaxPendingPerAccount)
        {
            return GameRequestResult.TooMany;
        }

        (SteamLookup Status, SteamSupportInfo? Info) lookup;
        try
        {
            lookup = await steam.GetSupportInfoAsync(appId, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Spiel {AppId} für einen Antrag nicht abrufbar ({Error}).", appId, ex.GetType().Name);
            return GameRequestResult.SteamFailed;
        }

        switch (lookup)
        {
            case (SteamLookup.Failed, _):
                return GameRequestResult.SteamFailed;
            case (SteamLookup.NotFound, _) or (_, null):
                return GameRequestResult.NotFound;
            case (_, { Type: not "game" }):
                return GameRequestResult.NotAGame;
        }

        var now = time.GetUtcNow();
        var name = lookup.Info!.Name;
        var request = new DeveloperGameRequest
        {
            AccountId = account.Id,
            AppId = appId,
            GameName = name.Length > 200 ? name[..200] : name,
            Reason = reason.Trim(),
            CreatedAt = now,
        };
        db.DeveloperGameRequests.Add(request);
        // Hinweis ans Team im selben SaveChanges wie der Antrag: beides oder nichts.
        notifier.AddGameRequestEmail(request, now);
        await db.SaveChangesAsync(ct);
        notifier.QueueGameRequestDiscord(request);
        metrics.GameClaim(GameClaimEvent.Requested);

        log.LogInformation("Antrag auf Freigabe von Spiel {AppId} eingegangen.", appId);
        return GameRequestResult.Requested;
    }

    public async Task<IReadOnlyList<AdminGameRequest>> OpenForAdminAsync(CancellationToken ct) =>
        await (from r in db.DeveloperGameRequests.AsNoTracking()
               where r.Status == GameRequestStatus.Pending
               join a in db.DeveloperAccounts on r.AccountId equals a.Id
               orderby r.CreatedAt
               select new AdminGameRequest(r.Id, r.AppId, r.GameName, r.Reason, r.CreatedAt, a.Name, a.Email, a.SteamId))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AdminGameOwnership>> OwnershipsAsync(CancellationToken ct) =>
        await (from g in db.DeveloperGames.AsNoTracking()
               join a in db.DeveloperAccounts on g.AccountId equals a.Id
               join s in db.SteamGames on g.AppId equals s.AppId
               orderby s.Name, a.Name
               select new AdminGameOwnership(a.Id, a.Name, a.SteamId, g.AppId, s.Name, g.Method, g.VerifiedAt))
            .ToListAsync(ct);

    /// <summary>Annehmen: Spiel in den Katalog laden (falls nötig), dem Konto zuordnen, Mail an den Entwickler.</summary>
    public async Task<GameDecisionResult> ApproveAsync(Guid requestId, CancellationToken ct)
    {
        var request = await db.DeveloperGameRequests.SingleOrDefaultAsync(r => r.Id == requestId && r.Status == GameRequestStatus.Pending, ct);
        var account = request is null ? null : await db.DeveloperAccounts.SingleOrDefaultAsync(a => a.Id == request.AccountId, ct);
        if (request is null || account is null)
        {
            return GameDecisionResult.NotFound;
        }

        if (!await db.SteamGames.AnyAsync(g => g.AppId == request.AppId, ct)
            && await importer.ImportAsync(request.AppId, ct) is not (SteamImportResult.Imported or SteamImportResult.Updated))
        {
            return GameDecisionResult.SteamFailed;
        }

        var now = time.GetUtcNow();
        request.Status = GameRequestStatus.Approved;
        request.DecidedAt = now;
        if (!await db.DeveloperGames.AnyAsync(g => g.AccountId == account.Id && g.AppId == request.AppId, ct))
        {
            db.DeveloperGames.Add(new DeveloperGame
            {
                AccountId = account.Id,
                AppId = request.AppId,
                Method = GameVerification.Manual,
                VerifiedAt = now,
            });
        }

        AddMail(account, "Approved", request.GameName, now);
        await db.SaveChangesAsync(ct);
        metrics.GameClaim(GameClaimEvent.Approved);
        log.LogInformation("Antrag für Spiel {AppId} angenommen.", request.AppId);
        return GameDecisionResult.Done;
    }

    public async Task<GameDecisionResult> RejectAsync(Guid requestId, CancellationToken ct)
    {
        var request = await db.DeveloperGameRequests.SingleOrDefaultAsync(r => r.Id == requestId && r.Status == GameRequestStatus.Pending, ct);
        var account = request is null ? null : await db.DeveloperAccounts.SingleOrDefaultAsync(a => a.Id == request.AccountId, ct);
        if (request is null || account is null)
        {
            return GameDecisionResult.NotFound;
        }

        var now = time.GetUtcNow();
        request.Status = GameRequestStatus.Rejected;
        request.DecidedAt = now;
        AddMail(account, "Rejected", request.GameName, now);
        await db.SaveChangesAsync(ct);
        metrics.GameClaim(GameClaimEvent.Rejected);
        log.LogInformation("Antrag für Spiel {AppId} abgelehnt.", request.AppId);
        return GameDecisionResult.Done;
    }

    /// <summary>Zuordnung entziehen, egal wie sie entstanden ist. Der Entwickler bekommt eine Mail.</summary>
    public async Task<GameDecisionResult> RevokeAsync(Guid accountId, long appId, CancellationToken ct)
    {
        var owned = await db.DeveloperGames.SingleOrDefaultAsync(g => g.AccountId == accountId && g.AppId == appId, ct);
        var account = await db.DeveloperAccounts.SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (owned is null || account is null)
        {
            return GameDecisionResult.NotFound;
        }

        var name = await db.SteamGames.Where(g => g.AppId == appId).Select(g => g.Name).SingleAsync(ct);
        var now = time.GetUtcNow();
        db.DeveloperGames.Remove(owned);
        AddMail(account, "Revoked", name, now);
        await db.SaveChangesAsync(ct);
        metrics.GameClaim(GameClaimEvent.Revoked);
        log.LogInformation("Zuordnung von Spiel {AppId} entzogen.", appId);
        return GameDecisionResult.Done;
    }

    /// <summary>Mail an die bestätigte Adresse des Entwicklers, in seiner Sprache. Ohne bestätigte Adresse keine Mail.</summary>
    private void AddMail(DeveloperAccount account, string kind, string gameName, DateTimeOffset now)
    {
        if (account.Email is not { } email)
        {
            return;
        }

        var link = links.Absolute($"/{account.Language}/dev/games");
        db.OutboxEmails.Add(CurrentLanguage.InCulture(account.Language, () => new OutboxEmail
        {
            To = email,
            Subject = Limit(text[$"Mail.Dev.{kind}.Subject", gameName]),
            TextBody = string.Join("\n",
                text["Mail.Greeting", account.Name],
                "",
                text[$"Mail.Dev.{kind}.Intro", gameName],
                "",
                link,
                "",
                text["Mail.SignOff"],
                "PubPot"),
            CreatedAt = now,
            NextAttemptAt = now,
        }));
    }

    private static string Limit(string subject) => subject.Length > 200 ? subject[..200] : subject;
}

/// <summary>Kurze Texte zu Anträgen für Hinweise und Admin-Seiten.</summary>
public static class GameRequestText
{
    public static string AppLabel(long appId, string name) => $"{name} ({appId.ToString(CultureInfo.InvariantCulture)})";
}
