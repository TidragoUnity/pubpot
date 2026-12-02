using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Developers;

namespace PubPot.Web.Pages.Admin.Developers;

/// <summary>
/// Entwickler im Admin-Bereich (Schritte 13.2 und 13.4, E-087, E-089): Konten ansehen, Anträge auf Freigabe von Hand
/// annehmen oder ablehnen, Zuordnungen von Spielen ansehen und entziehen. Ändern und Löschen des Kontos macht der
/// Entwickler selbst.
/// </summary>
public sealed class IndexModel(AppDbContext db, GameRequests requests, TimeProvider time) : PageModel
{
    public sealed record Row(
        string SteamId, string Name, string? Email, string? PendingEmail, string Language,
        DateTimeOffset CreatedAt, DateTimeOffset? EmailConfirmedAt, DateTimeOffset LastActivityAt, DateTimeOffset? RetentionWarningSentAt)
    {
        public string ProfileUrl => SteamProfile(SteamId);
    }

    /// <summary>Ergebnis der letzten Aktion, z. B. <c>?done=approved</c>. Nur bekannte Werte werden angezeigt.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Done { get; set; }

    public IReadOnlyList<Row> Rows { get; private set; } = [];

    public IReadOnlyList<AdminGameRequest> Requests { get; private set; } = [];

    public IReadOnlyList<AdminGameOwnership> Ownerships { get; private set; } = [];

    public string? Notice => Done switch
    {
        "approved" => "Antrag angenommen. Das Spiel gehört jetzt zum Konto, der Entwickler bekommt eine Mail.",
        "rejected" => "Antrag abgelehnt. Der Entwickler bekommt eine Mail.",
        "revoked" => "Zuordnung entzogen. Der Entwickler bekommt eine Mail.",
        "steam" => "Steam ist gerade nicht erreichbar, das Spiel konnte nicht geladen werden. Bitte gleich noch einmal versuchen.",
        "missing" => "Das gibt es nicht mehr (schon entschieden oder gelöscht).",
        _ => null,
    };

    public static string SteamProfile(string steamId) => $"https://steamcommunity.com/profiles/{steamId}";

    public static string StoreUrl(long appId) => $"https://store.steampowered.com/app/{appId}/";

    public async Task OnGetAsync(CancellationToken ct)
    {
        // Personenbezogene Daten: nicht zwischenspeichern.
        Response.Headers.CacheControl = "no-store";
        var now = time.GetUtcNow();
        Requests = await requests.OpenForAdminAsync(ct);
        Ownerships = await requests.OwnershipsAsync(ct);
        Rows = await db.DeveloperAccounts.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new Row(
                a.SteamId, a.Name, a.Email,
                db.DeveloperEmailConfirmations.Where(c => c.AccountId == a.Id && c.ExpiresAt > now)
                    .OrderByDescending(c => c.CreatedAt).Select(c => c.Email).FirstOrDefault(),
                a.Language, a.CreatedAt, a.EmailConfirmedAt, a.LastActivityAt, a.RetentionWarningSentAt))
            .ToListAsync(ct);
    }

    public async Task<IActionResult> OnPostApproveAsync(Guid id, CancellationToken ct) =>
        Result(await requests.ApproveAsync(id, ct), "approved");

    public async Task<IActionResult> OnPostRejectAsync(Guid id, CancellationToken ct) =>
        Result(await requests.RejectAsync(id, ct), "rejected");

    public async Task<IActionResult> OnPostRevokeAsync(Guid accountId, long appId, CancellationToken ct) =>
        Result(await requests.RevokeAsync(accountId, appId, ct), "revoked");

    private RedirectResult Result(GameDecisionResult result, string done) => Redirect("/admin/developers?done=" + result switch
    {
        GameDecisionResult.Done => done,
        GameDecisionResult.SteamFailed => "steam",
        _ => "missing",
    });
}
