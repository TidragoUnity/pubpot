using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Developers;
using PubPot.Web.Forms;
using PubPot.Web.Localization;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Dev;

/// <summary>
/// Entwickler-Bereich (Schritte 13.1 und 13.2, E-086, E-087): mit Steam anmelden, Konto mit Name und E-Mail anlegen,
/// Angaben ändern, als Datei herunterladen, löschen, abmelden. Ohne <c>SteamLogin:Enabled</c> gibt es die Seite nicht (404).
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class IndexModel(
    IOptions<SteamLoginOptions> steam,
    DeveloperAccounts accounts,
    GameClaims claims,
    GameRequests requests,
    CurrentLanguage language,
    TimeProvider time) : PageModel
{
    public enum Notice
    {
        None,
        LoginFailed,
        LoginCancelled,
        LoggedOut,
        Saved,
        ConfirmationSent,
        ConfirmationCooldown,
        Deleted,
    }

    /// <summary>Hinweis nach einer Weiterleitung, z. B. <c>?login=failed</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Login { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty]
    public DeveloperAccountInput Input { get; set; } = new();

    /// <summary>Häkchen „Ja, endgültig löschen“. Ohne Häkchen wird nichts gelöscht.</summary>
    [BindProperty]
    public bool ConfirmDelete { get; set; }

    public DeveloperIdentity? Developer { get; private set; }

    public DeveloperAccount? Account { get; private set; }

    /// <summary>Neue Adresse, die noch auf den Klick in der Mail wartet.</summary>
    public string? PendingEmail { get; private set; }

    /// <summary>Nachgewiesene Spiele (Schritt 13.3), verwaltet unter „Meine Spiele“.</summary>
    public IReadOnlyList<OwnedGame> Games { get; private set; } = [];

    public bool DeleteNotConfirmed { get; private set; }

    public Notice Message { get; private set; }

    public string LoginUrl => $"/{language.Code}/login/steam";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Account is not null)
        {
            // Jeder Besuch zählt für die Aufbewahrungsfrist (höchstens einmal pro Stunde gespeichert).
            await accounts.TouchAsync(Account, ct);
        }

        FillInput();
        Message = (Login, Status) switch
        {
            ("failed", _) => Notice.LoginFailed,
            ("cancelled", _) => Notice.LoginCancelled,
            (_, "loggedout") when Developer is null => Notice.LoggedOut,
            (_, "saved") when Account is not null => Notice.Saved,
            (_, "mailsent") when Account is not null => Notice.ConfirmationSent,
            (_, "cooldown") when Account is not null => Notice.ConfirmationCooldown,
            (_, "deleted") when Account is null => Notice.Deleted,
            _ => Notice.None,
        };
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Developer is null)
        {
            return RedirectToDevArea();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await accounts.SaveAsync(Developer, Input.Name!, Input.Email!, language.Code, ct);
        var status = result switch
        {
            DeveloperSaveResult.ConfirmationSent => "mailsent",
            DeveloperSaveResult.ConfirmationCooldown => "cooldown",
            _ => "saved",
        };
        return RedirectToPage("/Dev/Index", new { culture = language.Code, status });
    }

    /// <summary>Eigene Daten als JSON-Datei (Auskunft und Mitnahme).</summary>
    public async Task<IActionResult> OnGetDownloadAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Developer is null)
        {
            return RedirectToDevArea();
        }

        var date = time.GetUtcNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var allRequests = Account is null ? [] : await requests.AllAsync(Account.Id, ct);
        return File(accounts.Export(Developer, Account, PendingEmail, Games, allRequests), "application/json; charset=utf-8", $"pubpot-dev-{date}.json");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        await LoadAsync(ct);
        if (Developer is null)
        {
            return RedirectToDevArea();
        }

        // Das Formular „Angaben ändern“ wird hier nicht abgeschickt, seine leeren Felder sind kein Fehler.
        ModelState.Clear();
        if (!ConfirmDelete)
        {
            DeleteNotConfirmed = true;
            FillInput();
            return Page();
        }

        if (Account is not null)
        {
            await accounts.DeleteAsync(Account.Id, ct);
        }

        // Alles weg, auch der Login: Sonst stünde die Steam-ID noch im Cookie.
        await HttpContext.SignOutAsync(DeveloperAuth.Scheme);
        return RedirectToPage("/Dev/Index", new { culture = language.Code, status = "deleted" });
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

    private async Task LoadAsync(CancellationToken ct)
    {
        // Persönliche Daten: nicht zwischenspeichern, auch nicht im Browser-Verlauf.
        Response.Headers.CacheControl = "no-store";
        Developer = DeveloperIdentity.From((await HttpContext.AuthenticateAsync(DeveloperAuth.Scheme)).Principal);
        if (Developer is not null)
        {
            Account = await accounts.FindAsync(Developer, ct);
            PendingEmail = Account is null ? null : await accounts.PendingEmailAsync(Account.Id, ct);
            Games = Account is null ? [] : await claims.OwnedAsync(Account.Id, ct);
        }
    }

    /// <summary>Formular mit den gespeicherten Angaben füllen. Eine wartende Adresse steht drin, damit man sie sieht.</summary>
    private void FillInput()
    {
        if (Account is not null)
        {
            Input.Name ??= Account.Name;
            Input.Email ??= PendingEmail ?? Account.Email;
        }
    }

    private RedirectToPageResult RedirectToDevArea() => RedirectToPage("/Dev/Index", new { culture = language.Code });
}

/// <summary>Felder für Konto anlegen und ändern. Fehlermeldungen und Beschriftungen sind Schlüssel in SharedResource.resx.</summary>
public sealed class DeveloperAccountInput
{
    [Display(Name = "Form.Name")]
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(100, ErrorMessage = "Validation.MaxLength")]
    public string? Name { get; set; }

    [Display(Name = "Form.Email")]
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(254, ErrorMessage = "Validation.MaxLength")]
    [Email]
    public string? Email { get; set; }
}
