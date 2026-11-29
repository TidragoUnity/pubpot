using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Localization;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Me;

/// <summary>
/// „Mein Bereich“ für Creator (Schritt 8.1 Login, 8.3 eigene Daten, E-064): Anmeldung und Status sehen, über das
/// Formular ändern, als Datei herunterladen und alles löschen. Ohne Twitch-Zugangsdaten gibt es die Seite nicht (404).
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class IndexModel(
    IOptions<TwitchLoginOptions> twitch,
    CreatorAccount account,
    CreatorStats stats,
    CurrentLanguage language,
    TimeProvider time) : PageModel
{
    public enum Notice
    {
        None,
        LoginFailed,
        LoginCancelled,
        LoggedOut,
        Deleted,
    }

    /// <summary>Hinweis nach einer Weiterleitung, z. B. <c>?login=failed</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Login { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    /// <summary>Häkchen „Ja, endgültig löschen“. Ohne Häkchen wird nichts gelöscht.</summary>
    [BindProperty]
    public bool ConfirmDelete { get; set; }

    public CreatorIdentity? Creator { get; private set; }

    public CreatorSignup? Signup { get; private set; }

    public bool HasPendingChanges { get; private set; }

    /// <summary>Zuschauerzahlen pro Spiel aus den Worker-Daten (Schritt 8.6).</summary>
    public ChannelStats? Stats { get; private set; }

    public StatsStatus StatsStatus { get; private set; } = StatsStatus.Unavailable;

    public bool DeleteNotConfirmed { get; private set; }

    public Notice Message { get; private set; }

    public string LoginUrl => $"/{language.Code}/login/twitch";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!twitch.Value.IsEnabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        Message = (Login, Status) switch
        {
            ("failed", _) => Notice.LoginFailed,
            ("cancelled", _) => Notice.LoginCancelled,
            (_, "loggedout") when Creator is null => Notice.LoggedOut,
            (_, "deleted") when Signup is null => Notice.Deleted,
            _ => Notice.None,
        };
        return Page();
    }

    /// <summary>Eigene Daten als JSON-Datei (Auskunft und Mitnahme).</summary>
    public async Task<IActionResult> OnGetDownloadAsync(CancellationToken ct)
    {
        if (!twitch.Value.IsEnabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Creator is null)
        {
            return RedirectToMyArea();
        }

        var date = time.GetUtcNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return File(account.Export(Creator, Signup), "application/json; charset=utf-8", $"pubpot-{date}.json");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!twitch.Value.IsEnabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Creator is null)
        {
            return RedirectToMyArea();
        }

        if (!ConfirmDelete)
        {
            DeleteNotConfirmed = true;
            return Page();
        }

        await account.DeleteAsync(Creator, ct);
        // Alles weg, auch der Login: Sonst stünden Twitch-ID und E-Mail noch im Cookie.
        await HttpContext.SignOutAsync(CreatorAuth.Scheme);
        return RedirectToPage("/Me/Index", new { culture = language.Code, status = "deleted" });
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        if (!twitch.Value.IsEnabled)
        {
            return NotFound();
        }

        await HttpContext.SignOutAsync(CreatorAuth.Scheme);
        return RedirectToPage("/Me/Index", new { culture = language.Code, status = "loggedout" });
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        // Persönliche Daten: nicht zwischenspeichern, auch nicht im Browser-Verlauf.
        Response.Headers.CacheControl = "no-store";
        Creator = CreatorIdentity.From((await HttpContext.AuthenticateAsync(CreatorAuth.Scheme)).Principal);
        if (Creator is not null)
        {
            Signup = await account.FindAsync(Creator, ct);
            HasPendingChanges = Signup is not null && await account.HasPendingChangesAsync(Signup.Id, ct);
            (StatsStatus, Stats) = await stats.ForUserIdAsync(Creator.TwitchId, ct);
        }
    }

    private RedirectToPageResult RedirectToMyArea() => RedirectToPage("/Me/Index", new { culture = language.Code });
}
