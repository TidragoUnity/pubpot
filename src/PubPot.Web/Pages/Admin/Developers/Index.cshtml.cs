using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;

namespace PubPot.Web.Pages.Admin.Developers;

/// <summary>
/// Liste der Entwickler-Konten mit Steam-Login (Schritt 13.2, E-087), neueste zuerst. Nur ansehen: Ändern und Löschen
/// macht der Entwickler selbst, Spiele zuordnen kommt in 13.4.
/// </summary>
public sealed class IndexModel(AppDbContext db, TimeProvider time) : PageModel
{
    public sealed record Row(
        string SteamId, string Name, string? Email, string? PendingEmail, string Language,
        DateTimeOffset CreatedAt, DateTimeOffset? EmailConfirmedAt, DateTimeOffset LastActivityAt, DateTimeOffset? RetentionWarningSentAt)
    {
        public string ProfileUrl => $"https://steamcommunity.com/profiles/{SteamId}";
    }

    public IReadOnlyList<Row> Rows { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        // Personenbezogene Daten: nicht zwischenspeichern.
        Response.Headers.CacheControl = "no-store";
        var now = time.GetUtcNow();
        Rows = await db.DeveloperAccounts.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new Row(
                a.SteamId, a.Name, a.Email,
                db.DeveloperEmailConfirmations.Where(c => c.AccountId == a.Id && c.ExpiresAt > now)
                    .OrderByDescending(c => c.CreatedAt).Select(c => c.Email).FirstOrDefault(),
                a.Language, a.CreatedAt, a.EmailConfirmedAt, a.LastActivityAt, a.RetentionWarningSentAt))
            .ToListAsync(ct);
    }
}
