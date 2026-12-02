using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Developers;
using PubPot.Web.Localization;
using PubPot.Web.Signups;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Dev;

/// <summary>
/// Bestätigung der E-Mail-Adresse eines Entwickler-Kontos (Schritt 13.2, E-087), wie bei Anmeldungen: GET prüft nur
/// und zeigt einen Button, erst der Klick (POST) bestätigt. Mail-Programme öffnen Links oft automatisch vorab.
/// Ein Login ist nicht nötig: Der Link beweist, dass die Person das Postfach liest, und gehört zu genau einem Konto.
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class ConfirmModel(IOptions<SteamLoginOptions> steam, DeveloperAccounts accounts, CurrentLanguage language) : PageModel
{
    public enum View
    {
        Prompt,
        Confirmed,
        Invalid,
        Expired,
    }

    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    public View Result { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        Result = Status switch
        {
            "confirmed" => View.Confirmed,
            "expired" => View.Expired,
            "invalid" => View.Invalid,
            _ => await accounts.CheckAsync(Token, ct) switch
            {
                ConfirmationStatus.Valid => View.Prompt,
                ConfirmationStatus.Expired => View.Expired,
                _ => View.Invalid,
            },
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        var status = await accounts.ConfirmAsync(Token, ct) switch
        {
            ConfirmationStatus.Valid => "confirmed",
            ConfirmationStatus.Expired => "expired",
            _ => "invalid",
        };

        // Post/Redirect/Get – ohne Token in der neuen URL.
        return RedirectToPage("/Dev/Confirm", new { culture = language.Code, status });
    }
}
