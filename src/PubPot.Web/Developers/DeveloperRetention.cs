using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using PubPot.Web.Admin;
using PubPot.Web.Data;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Developers;

public sealed record DeveloperRetentionResult(int Unconfirmed, int Warned, int Deleted, int ExpiredLinks);

/// <summary>
/// Aufbewahrungsfrist der Entwickler-Konten (Schritt 13.2, E-087), nach denselben Fristen wie bei Anmeldungen (E-023):
/// <list type="number">
/// <item>Adresse nie bestätigt und 30 Tage nicht da → gelöscht.</item>
/// <item>12 Monate nicht im Entwickler-Bereich → Warnmail. Einmal mit Steam anmelden reicht, dann beginnt die Frist neu.</item>
/// <item>30 Tage nach der Warnmail ohne Besuch → gelöscht.</item>
/// </list>
/// Anders als bei Anmeldungen braucht die Warnmail keinen eigenen Link: Der Entwickler hat einen Login, und jeder
/// Besuch zählt als Aktivität. Läuft im Aufräum-Dienst mit (stündlich).
/// </summary>
public sealed class DeveloperRetention(
    AppDbContext db,
    DeveloperAccounts accounts,
    TimeProvider time,
    LinkBuilder links,
    IStringLocalizer<SharedResource> text,
    IOptions<CleanupOptions> options,
    PubPotMetrics metrics,
    ILogger<DeveloperRetention> log)
{
    public async Task<DeveloperRetentionResult> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var o = options.Value;

        var expiredLinks = await db.DeveloperEmailConfirmations.Where(c => c.ExpiresAt < now).ExecuteDeleteAsync(ct);
        // Verschickte Codes für Spiele (13.3) zählen einen Tag lang für die Limits, danach braucht sie niemand mehr.
        var claimsBefore = now.AddDays(-2);
        await db.DeveloperGameClaims.Where(c => c.CreatedAt < claimsBefore).ExecuteDeleteAsync(ct);
        // Entschiedene Anträge (13.4) mit ihrer Begründung 30 Tage nach der Entscheidung löschen. Offene bleiben.
        var decidedBefore = now - o.UnconfirmedRetention;
        await db.DeveloperGameRequests.Where(r => r.DecidedAt != null && r.DecidedAt < decidedBefore).ExecuteDeleteAsync(ct);

        var unconfirmedBefore = now - o.UnconfirmedRetention;
        var unconfirmed = await DeleteAllAsync(
            db.DeveloperAccounts.Where(a => a.EmailConfirmedAt == null && a.LastActivityAt < unconfirmedBefore), ct);

        var deleteBefore = now - o.DeletionNotice;
        var deleted = await DeleteAllAsync(
            db.DeveloperAccounts.Where(a => a.RetentionWarningSentAt != null && a.RetentionWarningSentAt <= deleteBefore), ct);

        var inactiveBefore = now - o.InactiveRetention;
        var inactive = await db.DeveloperAccounts
            .Where(a => a.Email != null && a.RetentionWarningSentAt == null && a.LastActivityAt <= inactiveBefore)
            .OrderBy(a => a.LastActivityAt)
            .Take(o.MaxWarningsPerRun)
            .ToListAsync(ct);
        foreach (var account in inactive)
        {
            account.RetentionWarningSentAt = now;
            db.OutboxEmails.Add(WarningEmail(account, now + o.DeletionNotice, now));
        }

        await db.SaveChangesAsync(ct);
        metrics.Deleted(CleanupType.ExpiredLinks, expiredLinks);
        metrics.Deleted(CleanupType.UnconfirmedDevelopers, unconfirmed);
        metrics.Deleted(CleanupType.InactiveDevelopers, deleted);

        // Abgelaufene Links stehen nur im Zähler, nicht im Log: CodeQL stuft jede Zahl aus einer Tabelle mit
        // E-Mail-Spalte als privat ein (cs/exposure-of-sensitive-information), auch wenn es nur eine Anzahl ist.
        if (unconfirmed + inactive.Count + deleted > 0)
        {
            log.LogInformation(
                "Entwickler-Konten: {Unconfirmed} unbestätigte gelöscht, {Warned} Warnmails eingereiht, {Deleted} inaktive gelöscht.",
                unconfirmed, inactive.Count, deleted);
        }

        return new DeveloperRetentionResult(unconfirmed, inactive.Count, deleted, expiredLinks);
    }

    private async Task<int> DeleteAllAsync(IQueryable<DeveloperAccount> query, CancellationToken ct)
    {
        var ids = await query.Select(a => a.Id).ToListAsync(ct);
        var deleted = 0;
        foreach (var id in ids)
        {
            if (await accounts.DeleteAsync(id, ct))
            {
                deleted++;
            }
        }

        return deleted;
    }

    private OutboxEmail WarningEmail(DeveloperAccount account, DateTimeOffset deleteOn, DateTimeOffset now) =>
        CurrentLanguage.InCulture(account.Language, () => new OutboxEmail
        {
            To = account.Email!,
            Subject = text["Mail.Dev.Retention.Subject"],
            TextBody = string.Join("\n",
                text["Mail.Greeting", account.Name],
                "",
                text["Mail.Dev.Retention.Intro", AdminText.InBerlin(deleteOn).ToString("D", CultureInfo.GetCultureInfo(account.Language))],
                "",
                text["Mail.Dev.Retention.Action"],
                "",
                links.Absolute($"/{account.Language}/dev"),
                "",
                text["Mail.Dev.Retention.Note"],
                "",
                text["Mail.SignOff"],
                "PubPot"),
            CreatedAt = now,
            NextAttemptAt = now,
        });
}
