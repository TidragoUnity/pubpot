using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Developers;
using PubPot.Web.Games;
using PubPot.Web.Localization;
using PubPot.Web.Spam;

namespace PubPot.Web.Pages.Dev;

/// <summary>
/// „Meine Spiele“ im Entwickler-Bereich (Schritt 13.3, E-088): ein Spiel über die Support-Adresse aus dem Steam-Shop
/// nachweisen, nachgewiesene Spiele sehen und wieder entfernen. Nur mit Steam-Login und Konto.
/// </summary>
[EnableRateLimiting(RateLimits.FormPosts)]
public sealed class GamesModel(
    IOptions<SteamLoginOptions> steam,
    DeveloperAccounts accounts,
    GameClaims claims,
    GameRequests requests,
    CurrentLanguage language) : PageModel
{
    /// <summary>Hinweis nach einer Weiterleitung, z. B. <c>?status=sent</c>. Nur bekannte Werte werden angezeigt.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    /// <summary>App-ID oder Link zum Steam-Shop.</summary>
    [BindProperty]
    public string? GameInput { get; set; }

    [BindProperty]
    public Guid ClaimId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public long AppId { get; set; }

    /// <summary>Antrag von Hand (Schritt 13.4): App-ID oder Link und Begründung.</summary>
    [BindProperty]
    public string? RequestGame { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public DeveloperAccount? Account { get; private set; }

    public IReadOnlyList<OwnedGame> Owned { get; private set; } = [];

    public IReadOnlyList<OpenClaim> Open { get; private set; } = [];

    public IReadOnlyList<PendingGameRequest> Pending { get; private set; } = [];

    public bool InputInvalid { get; private set; }

    public bool RequestGameInvalid { get; private set; }

    public bool ReasonInvalid { get; private set; }

    public static int ReasonMaxLength => AppDbContext.GameRequestReasonMaxLength;

    public static readonly string[] Statuses =
    [
        "sent", "already", "notfound", "notagame", "noemail", "limit", "steam", "verified", "wrong", "locked", "expired", "gone", "removed",
        "requested", "alreadyrequested", "toomany", "unconfirmed",
    ];

    public string? Notice => Statuses.Contains(Status) ? Status : null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) =>
        await LoadAsync(ct) ?? Page();

    public async Task<IActionResult> OnPostStartAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } stop)
        {
            return stop;
        }

        if (!SteamAppIds.TryParse(GameInput, out var appId))
        {
            InputInvalid = true;
            return Page();
        }

        var (result, _) = await claims.StartAsync(Account!.Id, appId, ct);
        return Back(result switch
        {
            ClaimStartResult.Sent => "sent",
            ClaimStartResult.AlreadyYours => "already",
            ClaimStartResult.NotFound => "notfound",
            ClaimStartResult.NotAGame => "notagame",
            ClaimStartResult.NoSupportEmail => "noemail",
            ClaimStartResult.LimitReached => "limit",
            _ => "steam",
        });
    }

    public async Task<IActionResult> OnPostVerifyAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } stop)
        {
            return stop;
        }

        return Back(await claims.VerifyAsync(Account!.Id, ClaimId, Code, ct) switch
        {
            ClaimVerifyResult.Verified => "verified",
            ClaimVerifyResult.WrongCode => "wrong",
            ClaimVerifyResult.Locked => "locked",
            ClaimVerifyResult.Expired => "expired",
            ClaimVerifyResult.SteamFailed => "steam",
            _ => "gone",
        });
    }

    public async Task<IActionResult> OnPostRequestAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } stop)
        {
            return stop;
        }

        RequestGameInvalid = !SteamAppIds.TryParse(RequestGame, out var appId);
        ReasonInvalid = string.IsNullOrWhiteSpace(Reason) || Reason.Trim().Length > ReasonMaxLength;
        if (RequestGameInvalid || ReasonInvalid)
        {
            return Page();
        }

        return Back(await requests.CreateAsync(Account!, appId, Reason!, ct) switch
        {
            GameRequestResult.Requested => "requested",
            GameRequestResult.AlreadyYours => "already",
            GameRequestResult.AlreadyRequested => "alreadyrequested",
            GameRequestResult.TooMany => "toomany",
            GameRequestResult.EmailNotConfirmed => "unconfirmed",
            GameRequestResult.NotFound => "notfound",
            GameRequestResult.NotAGame => "notagame",
            _ => "steam",
        });
    }

    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } stop)
        {
            return stop;
        }

        await claims.RemoveAsync(Account!.Id, AppId, ct);
        return Back("removed");
    }

    /// <summary>Lädt Konto und Listen. Gibt eine Antwort zurück, wenn die Seite nicht gezeigt werden darf.</summary>
    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (!steam.Value.Enabled)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        var developer = DeveloperIdentity.From((await HttpContext.AuthenticateAsync(DeveloperAuth.Scheme)).Principal);
        Account = developer is null ? null : await accounts.FindAsync(developer, ct);
        if (Account is null)
        {
            // Ohne Login oder ohne Konto: zum Entwickler-Bereich, dort geht beides.
            return RedirectToPage("/Dev/Index", new { culture = language.Code });
        }

        Owned = await claims.OwnedAsync(Account.Id, ct);
        Open = await claims.OpenAsync(Account.Id, ct);
        Pending = await requests.PendingAsync(Account.Id, ct);
        return null;
    }

    private RedirectToPageResult Back(string status) => RedirectToPage("/Dev/Games", new { culture = language.Code, status });
}
