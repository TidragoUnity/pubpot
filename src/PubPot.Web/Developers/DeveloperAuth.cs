using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using AspNet.Security.OpenId;
using AspNet.Security.OpenId.Steam;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using PubPot.Web.Creators;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Developers;

/// <summary>
/// Login für Entwickler mit Steam über OpenID 2.0 (Schritt 13.1, E-086). Ein eigenes Cookie, getrennt vom Admin- und
/// vom Creator-Login: Ein Fehler in einem Bereich öffnet keinen anderen.
/// </summary>
/// <remarks>
/// Ablauf: <c>/{culture}/login/steam</c> leitet zu Steam. Nach der Anmeldung schickt Steam den Browser mit einer
/// Bestätigung zurück an <c>/signin-steam</c>. Die Bibliothek prüft State und Korrelations-Cookie (gegen
/// untergeschobene Antworten), lässt die Bestätigung direkt von Steam prüfen (<c>check_authentication</c>) und
/// vergleicht die Rücksprungadresse. Zusätzlich prüfen wir hier (<see cref="VerifiedSteamId"/>): Die ID kommt von
/// Steam, Steam hat alle wichtigen Felder signiert, und die Antwort ist frisch. Ins Cookie kommen nur die Steam-ID und
/// die Login-Zeit. Ein Passwort sieht PubPot nie, einen Steam-Web-API-Schlüssel brauchen wir nicht.
/// </remarks>
public static partial class DeveloperAuth
{
    public const string Scheme = "Developer";

    public const string SteamScheme = "Steam";

    public const string Policy = "Developer";

    /// <summary><c>__Host-</c>: nur mit Secure, ohne Domain, Path=/. Keine Subdomain kann es setzen.</summary>
    public const string CookieName = "__Host-pubpot-dev";

    public const string CallbackPath = "/signin-steam";

    public const string RateLimitPolicy = "developer-login";

    /// <summary>Diese Felder muss Steam signiert haben. Nur signierte Felder deckt die Prüfung bei Steam ab.</summary>
    private static readonly string[] RequiredSignedFields = ["op_endpoint", "claimed_id", "identity", "return_to", "response_nonce"];

    public static IServiceCollection AddDeveloperAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SteamLoginOptions.SectionName);
        services.AddOptions<SteamLoginOptions>().Bind(section)
            .Validate(SteamLoginOptions.IsValid,
                "SteamLogin: Endpoint muss eine https-Adresse ohne Query sein, die Zeiten und Limits müssen positiv sein.")
            .ValidateOnStart();

        var auth = services.AddAuthentication().AddCookie(Scheme);
        services.AddOptions<CookieAuthenticationOptions>(Scheme).Configure<IOptions<SteamLoginOptions>>((o, steam) =>
        {
            o.Cookie.Name = CookieName;
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            // Lax wie beim Creator-Login: Das Cookie entsteht beim Rücksprung von steamcommunity.com. Ändernde
            // Aktionen sind POST mit Antiforgery-Token.
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = steam.Value.IdleTimeout;
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = context => RedirectToDevArea(context.HttpContext, context.Response);
            o.Events.OnRedirectToAccessDenied = context => RedirectToDevArea(context.HttpContext, context.Response);
            o.Events.OnValidatePrincipal = async context =>
            {
                var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<SteamLoginOptions>>().Value;
                var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                var identity = DeveloperIdentity.From(context.Principal);
                if (!options.Enabled || identity is null || identity.IssuedAt > now
                    || now - identity.IssuedAt >= options.MaxSessionLifetime)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(Scheme);
                }
            };
        });

        var steam = section.Get<SteamLoginOptions>() ?? new SteamLoginOptions();
        // Ohne Schalter gibt es den Steam-Handler gar nicht, also auch kein /signin-steam.
        if (steam.Enabled)
        {
            auth.AddSteam(SteamScheme, o => ConfigureSteam(o, steam));
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(Policy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser());

        return services;
    }

    /// <summary>Start des Logins: <c>GET /{culture}/login/steam?returnUrl=/de/…</c>. Ohne Schalter 404.</summary>
    public static void MapDeveloperLogin(this IEndpointRouteBuilder app) =>
        app.MapGet($"/{{{CultureRouteConvention.RouteKey}:{CultureRouteConstraint.Name}}}/login/steam",
                (string culture, string? returnUrl, IOptions<SteamLoginOptions> options) =>
                {
                    if (!options.Value.Enabled)
                    {
                        return Results.NotFound();
                    }

                    // Nur Pfade dieser Seite, sonst wäre der Login eine offene Weiterleitung auf fremde Seiten.
                    var target = CreatorAuth.IsLocalPath(returnUrl) ? returnUrl! : DevAreaPath(culture);
                    return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [SteamScheme]);
                })
            .RequireRateLimiting(RateLimitPolicy);

    /// <summary>„/de/dev“ oder „/en/dev“. Unbekannte Sprachen werden zu Deutsch, die Eingabe landet nie in der Adresse.</summary>
    public static string DevAreaPath(string? culture) => $"/{SupportedCultures.Canonical(culture) ?? SupportedCultures.Default}/dev";

    /// <summary>
    /// Die Steam-ID aus einer Antwort von Steam, wenn sie alle eigenen Prüfungen besteht, sonst <c>null</c>.
    /// Ergänzt die Prüfungen der Bibliothek (State, Rücksprungadresse, <c>check_authentication</c>).
    /// </summary>
    /// <param name="query">Parameter des Rücksprungs (<c>openid.*</c>).</param>
    /// <param name="endpoint">Die Anmeldeseite von Steam, wie sie in <see cref="SteamLoginOptions.Endpoint"/> steht.</param>
    /// <param name="now">Jetzt, für das Alter der Antwort.</param>
    /// <param name="maxAge">So weit darf der Zeitstempel der Antwort von jetzt abweichen.</param>
    public static string? VerifiedSteamId(IQueryCollection query, string endpoint, DateTimeOffset now, TimeSpan maxAge)
    {
        string? Value(string name) => query[$"openid.{name}"] is { Count: 1 } values ? values[0] : null;

        var claimed = Value("claimed_id");
        // Die ID muss von Steam selbst stammen: steamcommunity.com, 17 Ziffern (SteamID64), sonst nichts.
        if (claimed is null || SteamIdentifier().Match(claimed) is not { Success: true } match)
        {
            return null;
        }

        var signed = (Value("signed") ?? "").Split(',');
        if (!string.Equals(Value("identity"), claimed, StringComparison.Ordinal)
            || !string.Equals(Value("op_endpoint"), endpoint, StringComparison.Ordinal)
            || !RequiredSignedFields.All(signed.Contains))
        {
            return null;
        }

        // response_nonce beginnt mit der Zeit der Antwort, z. B. "2026-12-02T10:15:00Z" und dann Zufall.
        var nonce = Value("response_nonce");
        if (nonce is null || nonce.Length < 20
            || !DateTimeOffset.TryParseExact(nonce[..20], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var issued)
            || (now - issued).Duration() > maxAge)
        {
            return null;
        }

        return match.Groups[1].Value;
    }

    public static ClaimsPrincipal CreatePrincipal(string steamId, DateTimeOffset now) =>
        new(new ClaimsIdentity(
            [
                new Claim(DeveloperIdentity.SteamIdClaim, steamId),
                new Claim(DeveloperIdentity.IssuedAtClaim, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            ],
            Scheme, DeveloperIdentity.SteamIdClaim, roleType: null));

    private static void ConfigureSteam(SteamAuthenticationOptions o, SteamLoginOptions steam)
    {
        o.CallbackPath = CallbackPath;
        o.SignInScheme = Scheme;
        // Fester Endpunkt statt Discovery: keine zusätzliche Abfrage bei Steam, und op_endpoint lässt sich exakt vergleichen.
        o.Configuration = new OpenIdAuthenticationConfiguration { AuthenticationEndpoint = steam.Endpoint };
        // Ohne Schlüssel fragt die Bibliothek kein Profil bei Steam ab. Den Namen trägt der Entwickler selbst ein (13.2).
        o.ApplicationKey = null;
        // Steam liefert keine weiteren Angaben (E-Mail, Name), also auch nicht danach fragen.
        o.Attributes.Clear();
        o.BackchannelTimeout = TimeSpan.FromSeconds(10);
        o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
        o.CorrelationCookie.SameSite = SameSiteMode.Lax;
        o.CorrelationCookie.HttpOnly = true;

        o.Events.OnAuthenticated = context =>
        {
            var services = context.HttpContext.RequestServices;
            var options = services.GetRequiredService<IOptions<SteamLoginOptions>>().Value;
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
            var steamId = VerifiedSteamId(context.Request.Query, options.Endpoint, now, options.MaxResponseAge)
                // Die Meldung landet im Log, deshalb ohne Werte aus der Antwort.
                ?? throw new AuthenticationFailureException("Antwort von Steam besteht die eigenen Prüfungen nicht.");

            // Nur Steam-ID und Login-Zeit ins Cookie, nicht das, was die Bibliothek sonst übernimmt.
            context.Ticket = new AuthenticationTicket(CreatePrincipal(steamId, now), context.Properties, Scheme);
            return Task.CompletedTask;
        };

        o.Events.OnTicketReceived = context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<PubPotMetrics>().DeveloperLogin(LoginResult.Success);
            return Task.CompletedTask;
        };

        o.Events.OnRemoteFailure = context =>
        {
            var services = context.HttpContext.RequestServices;
            // Bei manchen Fehlern (z. B. Abbrechen) gibt die Bibliothek das Ziel nicht mit. Es steht aber geschützt im
            // State, so landet man in der Sprache, in der man den Login begonnen hat.
            var properties = context.Properties
                ?? (context.Options as OpenIdAuthenticationOptions)?.StateDataFormat?.Unprotect(context.Request.Query["state"]);
            var culture = CultureOf(context.HttpContext, properties?.RedirectUri);
            // „Abbrechen“ bei Steam: kein Fehler, nur ein Hinweis.
            if (context.Request.Query["openid.mode"] == "cancel")
            {
                services.GetRequiredService<PubPotMetrics>().DeveloperLogin(LoginResult.Cancelled);
                context.Response.Redirect(DevAreaPath(culture) + "?login=cancelled");
                context.HandleResponse();
                return Task.CompletedTask;
            }

            services.GetRequiredService<PubPotMetrics>().DeveloperLogin(LoginResult.Failed);
            // Nur die Art des Fehlers: Meldungen der Bibliothek können Werte aus der Antwort enthalten.
            services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DeveloperAuth))
                .LogWarning("Steam-Login fehlgeschlagen ({Error}).", context.Failure?.GetType().Name ?? "unbekannt");
            context.Response.Redirect(DevAreaPath(culture) + "?login=failed");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }

    private static Task RedirectToDevArea(HttpContext context, HttpResponse response)
    {
        response.Redirect(DevAreaPath(CultureOf(context, context.Request.Path)));
        return Task.CompletedTask;
    }

    /// <summary>Sprache aus dem Ziel („/en/…“), sonst die gewählte oder die Browsersprache.</summary>
    private static string? CultureOf(HttpContext context, string? path) =>
        SupportedCultures.Canonical(path?.TrimStart('/').Split('/', 2)[0])
        ?? SupportedCultures.Canonical(LanguagePreference.Resolve(context));

    [GeneratedRegex(@"^https://steamcommunity\.com/openid/id/([0-9]{17})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex SteamIdentifier();
}

/// <summary>Der angemeldete Entwickler, wie er im Cookie steht.</summary>
public sealed record DeveloperIdentity(string SteamId, DateTimeOffset IssuedAt)
{
    public const string SteamIdClaim = "steam_id";
    public const string IssuedAtClaim = "signed_in_at";

    /// <summary>Öffentliches Steam-Profil, damit der Entwickler sieht, mit welchem Konto er angemeldet ist.</summary>
    public string ProfileUrl => $"https://steamcommunity.com/profiles/{SteamId}";

    public static DeveloperIdentity? From(ClaimsPrincipal? principal)
    {
        if (principal is null
            || principal.Identity is not { IsAuthenticated: true, AuthenticationType: DeveloperAuth.Scheme }
            || principal.FindFirstValue(SteamIdClaim) is not { Length: 17 } id
            || !id.All(char.IsAsciiDigit)
            || !long.TryParse(principal.FindFirstValue(IssuedAtClaim), CultureInfo.InvariantCulture, out var issuedAt))
        {
            return null;
        }

        return new DeveloperIdentity(id, DateTimeOffset.FromUnixTimeSeconds(issuedAt));
    }
}
