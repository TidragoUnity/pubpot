using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Npgsql;
using PubPot.Web.Data;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;
using PubPot.Web.Notifications;
using PubPot.Web.Spam;

namespace PubPot.Web.Signups;

public enum ConfirmationStatus
{
    /// <summary>Link ist gültig (nur bei der Vorprüfung) bzw. Anmeldung wurde bestätigt.</summary>
    Valid,
    Invalid,
    Expired,
}

/// <summary>
/// Anmeldungen speichern und per Double-Opt-in bestätigen (siehe docs/ENTSCHEIDUNGEN.md, E-020).
/// <list type="number">
/// <item>Neue E-Mail → neue, unbestätigte Anmeldung.</item>
/// <item>Bekannte, noch unbestätigte E-Mail → Angaben überschreiben (Zusammenführen).</item>
/// <item>Bekannte, bestätigte E-Mail → neue Angaben warten am Bestätigungslink, bis er bestätigt wird.</item>
/// </list>
/// In jedem Fall: neuer Bestätigungslink (ältere verfallen) und eine Mail im Mail-Ausgang – alles in einer Transaktion.
/// </summary>
public sealed class SignupService(
    AppDbContext db,
    TimeProvider time,
    LinkBuilder links,
    IStringLocalizer<SharedResource> text,
    IOptions<SpamOptions> spam,
    SignupNotifier notifier,
    PubPotMetrics metrics,
    ILogger<SignupService> log)
{
    public async Task SubmitAsync(SignupSubmission submission, CancellationToken ct)
    {
        try
        {
            await SaveAsync(submission, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Zwei Einreichungen derselben E-Mail gleichzeitig: Die zweite trifft auf den eindeutigen Index.
            // Dann einfach noch einmal – jetzt wird der inzwischen vorhandene Eintrag gefunden.
            db.ChangeTracker.Clear();
            log.LogInformation("Gleichzeitige Anmeldung mit derselben E-Mail erkannt, wird zusammengeführt.");
            await SaveAsync(submission, ct);
        }
    }

    private async Task SaveAsync(SignupSubmission submission, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var normalized = Signup.NormalizeEmail(submission.Email);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var signup = await FindForTwitchAsync(submission, normalized, ct)
            ?? await db.Signups.SingleOrDefaultAsync(s => s.Kind == submission.Kind && s.NormalizedEmail == normalized, ct);

        var isUpdateOfConfirmed = signup is { IsConfirmed: true };
        var sendMail = true;
        if (signup is null)
        {
            signup = submission.CreateEntity();
            signup.CreatedAt = now;
            db.Signups.Add(signup);
        }
        else
        {
            // Schutz vor Mail-Fluten: Gerade erst eine Mail geschickt? Dann keine weitere.
            var lastLinkAt = await db.SignupConfirmations.Where(c => c.SignupId == signup.Id)
                .MaxAsync(c => (DateTimeOffset?)c.CreatedAt, ct);
            sendMail = lastLinkAt is null || now - lastLinkAt >= spam.Value.MailCooldown;

            if (sendMail)
            {
                // Ältere, noch offene Links für diese Anmeldung verfallen – gültig ist nur der neueste.
                await db.SignupConfirmations.Where(c => c.SignupId == signup.Id).ExecuteDeleteAsync(ct);
            }
        }

        if (!isUpdateOfConfirmed)
        {
            submission.ApplyTo(signup);
            signup.ConsentVersion = ConsentText.Version;
            signup.ConsentGivenAt = now;
            signup.UpdatedAt = now;
            await ReleaseTwitchAccountAsync(signup, ct);
        }

        if (sendMail)
        {
            var (token, hash) = ConfirmationToken.Create();
            db.SignupConfirmations.Add(new SignupConfirmation
            {
                Signup = signup,
                TokenHash = hash,
                CreatedAt = now,
                ExpiresAt = now + ConfirmationToken.Lifetime,
                PendingChanges = isUpdateOfConfirmed ? PendingChanges.Serialize(submission, now) : null,
            });

            db.OutboxEmails.Add(ConfirmationEmail(submission, token, isUpdateOfConfirmed, now));
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        metrics.SignupSaved(signup.Kind);

        // Bewusst ohne E-Mail oder Namen im Log (keine personenbezogenen Daten in Logs).
        log.LogInformation("Anmeldung {SignupId} ({Kind}) gespeichert. {MailStatus}",
            signup.Id, signup.Kind,
            !sendMail ? "Keine neue Mail (Sperrfrist gegen Mail-Fluten)."
            : isUpdateOfConfirmed ? "Bestätigungsmail eingereiht, Änderung wartet auf Bestätigung."
            : "Bestätigungsmail eingereiht.");
    }

    /// <summary>Vorprüfung für die Bestätigungsseite (ändert nichts).</summary>
    public async Task<ConfirmationStatus> CheckAsync(string? token, CancellationToken ct)
    {
        var confirmation = await FindAsync(token, ct);
        return confirmation is null ? ConfirmationStatus.Invalid
            : confirmation.ExpiresAt <= time.GetUtcNow() ? ConfirmationStatus.Expired
            : ConfirmationStatus.Valid;
    }

    /// <summary>Bestätigt die Anmeldung bzw. übernimmt die wartenden Änderungen. Der Link ist danach verbraucht.</summary>
    public async Task<ConfirmationStatus> ConfirmAsync(string? token, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var confirmation = await FindAsync(token, ct);
        if (confirmation is null)
        {
            return ConfirmationStatus.Invalid;
        }

        if (confirmation.ExpiresAt <= now)
        {
            return ConfirmationStatus.Expired;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var signup = confirmation.Signup;
        if (confirmation.PendingChanges is not null)
        {
            PendingChanges.Apply(signup, confirmation.PendingChanges);
            await ReleaseTwitchAccountAsync(signup, ct);
        }

        var firstConfirmation = signup.ConfirmedAt is null;
        signup.ConfirmedAt ??= now;
        signup.UpdatedAt = now;
        db.SignupConfirmations.Remove(confirmation);
        if (firstConfirmation)
        {
            // Ab hier läuft die Aufbewahrungsfrist (E-023). Bestätigte Änderungen zählen nicht als Aktivität (F-013).
            signup.RecordActivity(now);
            // Hinweis ans Team nur bei der ersten Bestätigung, nicht bei bestätigten Änderungen (E-030).
            notifier.AddEmail(signup, now);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (firstConfirmation)
        {
            notifier.QueueDiscord(signup);
            metrics.SignupConfirmed(signup.Kind);
        }

        log.LogInformation("Anmeldung {SignupId} bestätigt{Kind}.", signup.Id,
            firstConfirmation ? "" : " (Änderungen übernommen)");
        return ConfirmationStatus.Valid;
    }

    /// <summary>
    /// Mit Twitch angemeldet und schon eine Anmeldung mit diesem Konto? Dann ist das dieselbe Person, auch wenn sie
    /// jetzt eine andere E-Mail-Adresse angibt („Angaben ändern“ in „Mein Bereich“, E-064). Die neue Adresse wird
    /// wie jede Änderung erst mit dem Link in der Mail an diese Adresse wirksam.
    /// </summary>
    /// <remarks>
    /// Gehört die neue Adresse schon zu einer anderen Creator-Anmeldung, gewinnt diese (wie bisher über die Adresse),
    /// und der Twitch-Nachweis wandert dorthin. Sonst entstünden zwei Anmeldungen mit derselben Adresse.
    /// </remarks>
    private async Task<Signup?> FindForTwitchAsync(SignupSubmission submission, string normalizedEmail, CancellationToken ct)
    {
        if (submission is not CreatorSubmission { Twitch: { } twitch })
        {
            return null;
        }

        var byTwitch = await db.Signups.OfType<CreatorSignup>().SingleOrDefaultAsync(c => c.TwitchUserId == twitch.UserId, ct);
        if (byTwitch is null || byTwitch.NormalizedEmail == normalizedEmail)
        {
            return byTwitch;
        }

        var emailTaken = await db.Signups.AnyAsync(
            s => s.Kind == SignupKind.Creator && s.NormalizedEmail == normalizedEmail && s.Id != byTwitch.Id, ct);
        return emailTaken ? null : byTwitch;
    }

    /// <summary>
    /// Ein Twitch-Konto gehört zu höchstens einer Creator-Anmeldung (E-063). Meldet sich jemand mit demselben Konto
    /// unter einer anderen E-Mail-Adresse an, wandert der Nachweis zur neuen Anmeldung. Wer sich bei Twitch anmelden
    /// kann, dem gehört der Kanal. Die alte Anmeldung bleibt, ihr Kanal gilt aber nicht mehr als nachgewiesen.
    /// </summary>
    private async Task ReleaseTwitchAccountAsync(Signup signup, CancellationToken ct)
    {
        if (signup is not CreatorSignup { TwitchUserId: { } twitchId })
        {
            return;
        }

        var moved = await db.Signups.OfType<CreatorSignup>()
            .Where(c => c.TwitchUserId == twitchId && c.Id != signup.Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(c => c.TwitchUserId, (string?)null)
                .SetProperty(c => c.TwitchLogin, (string?)null)
                .SetProperty(c => c.TwitchVerifiedAt, (DateTimeOffset?)null), ct);
        if (moved > 0)
        {
            log.LogInformation("Twitch-Nachweis zur Anmeldung {SignupId} verschoben.", signup.Id);
        }
    }

    private async Task<SignupConfirmation?> FindAsync(string? token, CancellationToken ct)
    {
        if (!ConfirmationToken.LooksValid(token))
        {
            return null;
        }

        var hash = ConfirmationToken.Hash(token!);
        return await db.SignupConfirmations.Include(c => c.Signup).SingleOrDefaultAsync(c => c.TokenHash == hash, ct);
    }

    /// <summary>Text-Mail in der Sprache der Anmeldung. Bewusst nur Text: kein HTML, das jemand manipulieren könnte.</summary>
    private OutboxEmail ConfirmationEmail(SignupSubmission submission, string token, bool isUpdate, DateTimeOffset now)
    {
        var link = links.Absolute($"/{submission.Language}/signup/confirm?token={token}");

        return CurrentLanguage.InCulture(submission.Language, () =>
        {
            var role = text[submission.Kind == SignupKind.Developer ? "Mail.Role.Developer" : "Mail.Role.Creator"];
            var intro = isUpdate ? text["Mail.Update.Intro"].Value : text["Mail.Confirm.Intro", role].Value;
            var note = isUpdate ? text["Mail.Update.Note"] : text["Mail.Confirm.Note"];

            var body = string.Join("\n",
                text["Mail.Greeting", submission.Name.Trim()],
                "",
                intro,
                "",
                link,
                "",
                note,
                "",
                text["Mail.NotYou"],
                "",
                text["Mail.SignOff"],
                "PubPot");

            return new OutboxEmail
            {
                To = submission.Email.Trim(),
                Subject = isUpdate ? text["Mail.Update.Subject"] : text["Mail.Confirm.Subject"],
                TextBody = body,
                CreatedAt = now,
                NextAttemptAt = now,
            };
        });
    }
}
