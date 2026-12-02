using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Developers;
using PubPot.Web.Localization;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Dev;

/// <summary>
/// Entwickler-Bereich (Schritt 13.1, E-086): Anmelden mit Steam, angemeldetes Konto sehen, Abmelden. Konto, E-Mail
/// und Spiele folgen in 13.2 bis 13.4. Ohne <c>SteamLogin:Enabled</c> gibt es die Seite nicht (404).
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class IndexModel(IOptions<SteamLoginOptions> steam, CurrentLanguage language) : PageModel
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

    public DeveloperIdentity? Developer { get; private set; }

    public Notice Message { get; private set; }

    public string LoginUrl => $"/{language.Code}/login/steam";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        // Persönliche Daten: nicht zwischenspeichern, auch nicht im Browser-Verlauf.
        Response.Headers.CacheControl = "no-store";
        Developer = DeveloperIdentity.From((await HttpContext.AuthenticateAsync(DeveloperAuth.Scheme)).Principal);
        Message = (Login, Status) switch
        {
            ("failed", _) => Notice.LoginFailed,
            ("cancelled", _) => Notice.LoginCancelled,
            (_, "loggedout") when Developer is null => Notice.LoggedOut,
            _ => Notice.None,
        };
        return Page();
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        await HttpContext.SignOutAsync(DeveloperAuth.Scheme);
        return RedirectToPage("/Dev/Index", new { culture = language.Code, status = "loggedout" });
    }
}
