using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;

namespace PubPot.Web.Creators;

/// <summary>
/// „Mein Bereich“ (Schritt 8.3, E-064): die eigene Creator-Anmeldung finden, als Datei herausgeben und löschen.
/// Gefunden wird sie nur über die Twitch-ID aus dem Login-Cookie. Wer angemeldet ist, sieht nie eine fremde Anmeldung.
/// </summary>
public sealed class CreatorAccount(AppDbContext db, SignupDeletion deletion, TimeProvider time, ILogger<CreatorAccount> log)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public Task<CreatorSignup?> FindAsync(CreatorIdentity creator, CancellationToken ct) =>
        db.Signups.OfType<CreatorSignup>().AsNoTracking()
            .SingleOrDefaultAsync(c => c.TwitchUserId == creator.TwitchId, ct);

    /// <summary>Wartet eine abgeschickte Änderung noch auf den Klick in der Bestätigungsmail?</summary>
    public Task<bool> HasPendingChangesAsync(Guid signupId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.SignupConfirmations.AnyAsync(
            c => c.SignupId == signupId && c.PendingChanges != null && c.ExpiresAt > now, ct);
    }

    /// <summary>Löscht die eigene Anmeldung samt Mails im Mail-Ausgang. <c>false</c>, wenn es keine gibt.</summary>
    public async Task<bool> DeleteAsync(CreatorIdentity creator, CancellationToken ct)
    {
        if (await FindAsync(creator, ct) is not { } signup)
        {
            return false;
        }

        await deletion.DeleteAsync(signup.Id, ct);
        log.LogInformation("Anmeldung {SignupId} vom Creator selbst gelöscht.", signup.Id);
        return true;
    }

    /// <summary>
    /// Alles, was wir zu dieser Person gespeichert haben, als JSON (Auskunft, Art. 15 DSGVO, und Mitnahme, Art. 20).
    /// Dazu die Angaben aus dem Twitch-Login, die nur im Cookie stehen.
    /// </summary>
    /// <remarks>
    /// Nicht enthalten: Akquise-Status, interne Notiz und Termin aus dem Admin-Bereich. TODO: anwaltlich prüfen lassen,
    /// ob die Auskunft diese internen Angaben umfassen muss (steht in der Checkliste).
    /// </remarks>
    public byte[] Export(CreatorIdentity creator, CreatorSignup? signup) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            exportedAt = time.GetUtcNow(),
            twitchLogin = new
            {
                twitchId = creator.TwitchId,
                login = creator.Login,
                displayName = creator.DisplayName,
                email = creator.Email,
                emailVerifiedByTwitch = creator.EmailVerified,
                note = "Nur im Login-Cookie in deinem Browser gespeichert, bis du dich abmeldest.",
            },
            signup = signup is null ? null : new
            {
                id = signup.Id,
                kind = signup.Kind.ToString(),
                name = signup.Name,
                email = signup.Email,
                language = signup.Language,
                platforms = signup.Platforms.ToString(),
                channel = signup.Channel,
                audienceSize = signup.AudienceSize.ToString(),
                genres = signup.Genres,
                confirmedAdult = signup.ConfirmedAdult,
                message = signup.Message,
                consentVersion = signup.ConsentVersion,
                consentGivenAt = signup.ConsentGivenAt,
                createdAt = signup.CreatedAt,
                updatedAt = signup.UpdatedAt,
                confirmedAt = signup.ConfirmedAt,
                lastActivityAt = signup.LastActivityAt,
                retentionWarningSentAt = signup.RetentionWarningSentAt,
                twitch = new
                {
                    twitchId = signup.TwitchUserId,
                    login = signup.TwitchLogin,
                    verifiedAt = signup.TwitchVerifiedAt,
                },
            },
        }, Json);
}
