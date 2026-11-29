using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Creators;
using PubPot.Web.Localization;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Me;

/// <summary>
/// „Mein Bereich“ für Creator (Schritt 8.1: Login-Status und Abmelden, ab 8.3 die eigenen Daten).
/// Ohne Twitch-Zugangsdaten gibt es die Seite nicht (404).
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class IndexModel(IOptions<TwitchLoginOptions> twitch, CurrentLanguage language) : PageModel
{
    public enum Notice
    {
        None,
        LoginFailed,
        LoginCancelled,
        LoggedOut,
    }

    /// <summary>Hinweis nach einer Weiterleitung, z. B. <c>?login=failed</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Login { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    public CreatorIdentity? Creator { get; private set; }

    public Notice Message { get; private set; }

    public string LoginUrl => $"/{language.Code}/login/twitch";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!twitch.Value.IsEnabled)
        {
            return NotFound();
        }

        // Persönliche Daten: nicht zwischenspeichern, auch nicht im Browser-Verlauf.
        Response.Headers.CacheControl = "no-store";
        Creator = CreatorIdentity.From((await HttpContext.AuthenticateAsync(CreatorAuth.Scheme)).Principal);
        Message = (Login, Status) switch
        {
            ("failed", _) => Notice.LoginFailed,
            ("cancelled", _) => Notice.LoginCancelled,
            (_, "loggedout") when Creator is null => Notice.LoggedOut,
            _ => Notice.None,
        };
        return Page();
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
}
