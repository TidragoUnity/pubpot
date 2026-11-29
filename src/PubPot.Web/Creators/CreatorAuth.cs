using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PubPot.Web.Localization;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Creators;

/// <summary>
/// Login für Creator mit Twitch über OpenID Connect (Schritt 8.1, E-062). Ein eigenes Cookie, getrennt vom
/// Admin-Login: Wer als Creator angemeldet ist, kommt nie in den Admin-Bereich, und umgekehrt.
/// </summary>
/// <remarks>
/// Ablauf: <c>/{culture}/login/twitch</c> leitet zu Twitch. Twitch schickt den Browser mit einem Code zurück an
/// <c>/signin-twitch</c>. Die App tauscht den Code direkt bei Twitch gegen ein signiertes ID-Token (geprüft:
/// Signatur, Aussteller, Empfänger, Ablauf, Nonce, dazu State und PKCE gegen untergeschobene Antworten) und fragt
/// einmal den Login-Namen ab. Ins Cookie kommen nur Twitch-ID, Login-Name, Anzeigename und E-Mail-Adresse.
/// Zugangs-Tokens werden nicht gespeichert.
/// </remarks>
public static class CreatorAuth
{
    public const string Scheme = "Creator";

    public const string TwitchScheme = "Twitch";

    public const string Policy = "Creator";

    /// <summary><c>__Host-</c>: nur mit Secure, ohne Domain, Path=/. Keine Subdomain kann es setzen.</summary>
    public const string CookieName = "__Host-pubpot-creator";

    public const string CallbackPath = "/signin-twitch";

    public const string RateLimitPolicy = "creator-login";

    /// <summary>
    /// Twitch liefert E-Mail und Namen im ID-Token nur, wenn sie ausdrücklich angefragt werden
    /// (Parameter <c>claims</c>, siehe Twitch-Doku „Requesting claims“).
    /// </summary>
    private const string RequestedClaims =
        """{"id_token":{"email":null,"email_verified":null,"preferred_username":null}}""";

    public static IServiceCollection AddCreatorAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(TwitchLoginOptions.SectionName);
        services.AddOptions<TwitchLoginOptions>().Bind(section)
            .Validate(TwitchLoginOptions.IsValid,
                "TwitchLogin: ClientId und ClientSecret nur zusammen setzen, Authority und ApiBaseUrl müssen https-Adressen sein.")
            .ValidateOnStart();
        // RemoveAllLoggers: Die Abfrage selbst verrät nichts, aber so bleibt das Log frei von Twitch-Adressen pro Login.
        services.AddHttpClient<TwitchUserApi>(c => c.Timeout = TimeSpan.FromSeconds(10)).RemoveAllLoggers();

        var auth = services.AddAuthentication().AddCookie(Scheme);
        services.AddOptions<CookieAuthenticationOptions>(Scheme).Configure<IOptions<TwitchLoginOptions>>((o, twitch) =>
        {
            o.Cookie.Name = CookieName;
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            // Lax statt Strict wie beim Admin: Das Cookie entsteht beim Rücksprung von twitch.tv, also auf einer
            // Navigation, die eine fremde Seite begonnen hat. Mit Strict schickte der Browser es danach nicht mit.
            // Ändernde Aktionen (Abmelden, später Löschen) sind POST mit Antiforgery-Token.
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = twitch.Value.IdleTimeout;
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = context => RedirectToMyArea(context.HttpContext, context.Response);
            o.Events.OnRedirectToAccessDenied = context => RedirectToMyArea(context.HttpContext, context.Response);
            o.Events.OnValidatePrincipal = async context =>
            {
                var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<TwitchLoginOptions>>().Value;
                var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                var identity = CreatorIdentity.From(context.Principal);
                if (!options.IsEnabled || identity is null || identity.IssuedAt > now
                    || now - identity.IssuedAt >= options.MaxSessionLifetime)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(Scheme);
                }
            };
        });

        var twitch = section.Get<TwitchLoginOptions>() ?? new TwitchLoginOptions();
        // Ohne Zugangsdaten gibt es den Twitch-Handler gar nicht: Er prüft bei jeder Anfrage, ob sie sein Rücksprung
        // ist, und bräche ohne ClientId ab.
        if (twitch.IsEnabled)
        {
            auth.AddOpenIdConnect(TwitchScheme, o => ConfigureTwitch(o, twitch, configuration["Site:BaseUrl"]));
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(Policy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser());

        return services;
    }

    /// <summary>Start des Logins: <c>GET /{culture}/login/twitch?returnUrl=/de/…</c>. Ohne Zugangsdaten 404.</summary>
    public static void MapCreatorLogin(this IEndpointRouteBuilder app) =>
        app.MapGet($"/{{{CultureRouteConvention.RouteKey}:{CultureRouteConstraint.Name}}}/login/twitch",
                (string culture, string? returnUrl, IOptions<TwitchLoginOptions> options) =>
                {
                    if (!options.Value.IsEnabled)
                    {
                        return Results.NotFound();
                    }

                    // Nur Pfade dieser Seite, sonst wäre der Login eine offene Weiterleitung auf fremde Seiten.
                    var target = IsLocalPath(returnUrl) ? returnUrl! : MyAreaPath(culture);
                    return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [TwitchScheme]);
                })
            .RequireRateLimiting(RateLimitPolicy);

    /// <summary>„/de/me“ oder „/en/me“. Unbekannte Sprachen werden zu Deutsch, die Eingabe landet nie in der Adresse.</summary>
    public static string MyAreaPath(string? culture) => $"/{SupportedCultures.Canonical(culture) ?? SupportedCultures.Default}/me";

    /// <summary>„/de/…“, aber nicht „//fremde.seite“ oder „/\fremde.seite“ (Browser lesen beides als fremde Adresse).</summary>
    public static bool IsLocalPath(string? path) =>
        !string.IsNullOrEmpty(path)
        && path[0] == '/'
        && (path.Length == 1 || (path[1] != '/' && path[1] != '\\'))
        && !path.Any(char.IsControl);

    public static ClaimsPrincipal CreatePrincipal(TwitchUser user, string? email, bool emailVerified, DateTimeOffset now)
    {
        List<Claim> claims =
        [
            new(CreatorIdentity.TwitchIdClaim, user.Id),
            new(CreatorIdentity.LoginClaim, user.Login),
            new(CreatorIdentity.DisplayNameClaim, user.DisplayName),
            new(CreatorIdentity.IssuedAtClaim, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
        ];
        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new(CreatorIdentity.EmailClaim, email));
            claims.Add(new(CreatorIdentity.EmailVerifiedClaim, emailVerified ? "true" : "false"));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme, CreatorIdentity.DisplayNameClaim, roleType: null));
    }

    private static void ConfigureTwitch(OpenIdConnectOptions o, TwitchLoginOptions twitch, string? baseUrl)
    {
        o.Authority = twitch.Authority;
        o.ClientId = twitch.ClientId;
        o.ClientSecret = twitch.ClientSecret;
        o.ResponseType = OpenIdConnectResponseType.Code;
        // Twitch schickt den Code als Teil der Adresse zurück (kein form_post).
        o.ResponseMode = OpenIdConnectResponseMode.Query;
        o.UsePkce = true;
        o.CallbackPath = CallbackPath;
        o.SignInScheme = Scheme;
        o.SaveTokens = false;
        o.GetClaimsFromUserInfoEndpoint = false;
        o.MapInboundClaims = false;
        // Keine Angaben zur eigenen Software an Twitch (x-client-SKU, x-client-ver).
        o.DisableTelemetry = true;
        o.Scope.Clear();
        o.Scope.Add("openid");
        o.Scope.Add("user:read:email");
        foreach (var cookie in new[] { o.CorrelationCookie, o.NonceCookie })
        {
            cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.SameSite = SameSiteMode.Lax;
            cookie.HttpOnly = true;
        }

        o.Events.OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.SetParameter("claims", RequestedClaims);
            // Wie bei Links in Mails: Die Rücksprungadresse kommt aus Site:BaseUrl, nie aus dem Host-Header.
            if (!string.IsNullOrWhiteSpace(baseUrl))
            {
                context.ProtocolMessage.RedirectUri = baseUrl.TrimEnd('/') + CallbackPath;
            }

            return Task.CompletedTask;
        };

        o.Events.OnTokenValidated = async context =>
        {
            var services = context.HttpContext.RequestServices;
            var accessToken = context.TokenEndpointResponse?.AccessToken;
            var twitchId = context.Principal?.FindFirstValue("sub");
            if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(twitchId))
            {
                context.Fail("Twitch hat kein Zugangs-Token oder keine ID geliefert.");
                return;
            }

            TwitchUser? user;
            try
            {
                user = await services.GetRequiredService<TwitchUserApi>().GetCurrentUserAsync(accessToken, context.HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                user = null;
            }

            // Die ID aus dem signierten ID-Token zählt. Die Schnittstelle muss denselben Kanal liefern.
            if (user is null || user.Id != twitchId)
            {
                context.Fail("Kanal bei Twitch nicht abrufbar.");
                return;
            }

            var fromTwitch = context.Principal!;
            var verified = bool.TryParse(fromTwitch.FindFirstValue("email_verified"), out var v) && v;
            context.Principal = CreatePrincipal(user, fromTwitch.FindFirstValue("email"), verified,
                services.GetRequiredService<TimeProvider>().GetUtcNow());
        };

        o.Events.OnTicketReceived = context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<PubPotMetrics>().Login(LoginResult.Success);
            return Task.CompletedTask;
        };

        // Abgebrochen bei Twitch („Abbrechen“ statt „Zulassen“): kein Fehler, nur ein Hinweis.
        o.Events.OnAccessDenied = context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<PubPotMetrics>().Login(LoginResult.Cancelled);
            context.Response.Redirect(MyAreaPath(CultureOf(context.HttpContext, context.Properties?.RedirectUri)) + "?login=cancelled");
            context.HandleResponse();
            return Task.CompletedTask;
        };

        o.Events.OnRemoteFailure = context =>
        {
            var services = context.HttpContext.RequestServices;
            services.GetRequiredService<PubPotMetrics>().Login(LoginResult.Failed);
            // Nur die Art des Fehlers: Meldungen der Bibliothek können Teile von Tokens enthalten.
            services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(CreatorAuth))
                .LogWarning("Twitch-Login fehlgeschlagen ({Error}).", context.Failure?.GetType().Name ?? "unbekannt");
            context.Response.Redirect(MyAreaPath(CultureOf(context.HttpContext, context.Properties?.RedirectUri)) + "?login=failed");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }

    private static Task RedirectToMyArea(HttpContext context, HttpResponse response)
    {
        response.Redirect(MyAreaPath(CultureOf(context, context.Request.Path)));
        return Task.CompletedTask;
    }

    /// <summary>Sprache aus dem Ziel („/en/…“), sonst die gewählte oder die Browsersprache.</summary>
    private static string? CultureOf(HttpContext context, string? path) =>
        SupportedCultures.Canonical(path?.TrimStart('/').Split('/', 2)[0])
        ?? SupportedCultures.Canonical(LanguagePreference.Resolve(context));
}

/// <summary>Der angemeldete Creator, wie er im Cookie steht.</summary>
public sealed record CreatorIdentity(
    string TwitchId, string Login, string DisplayName, string? Email, bool EmailVerified, DateTimeOffset IssuedAt)
{
    public const string TwitchIdClaim = "twitch_id";
    public const string LoginClaim = "twitch_login";
    public const string DisplayNameClaim = "twitch_name";
    public const string EmailClaim = "email";
    public const string EmailVerifiedClaim = "email_verified";
    // Nicht "iat": Den Namen löscht der OpenID-Connect-Handler nach der Prüfung (ClaimActions), dann fehlte die Login-Zeit.
    public const string IssuedAtClaim = "signed_in_at";

    public string ChannelUrl => $"https://www.twitch.tv/{Login}";

    public static CreatorIdentity? From(ClaimsPrincipal? principal)
    {
        if (principal is null
            || principal.Identity is not { IsAuthenticated: true, AuthenticationType: CreatorAuth.Scheme }
            || principal.FindFirstValue(TwitchIdClaim) is not { Length: > 0 } id
            || principal.FindFirstValue(LoginClaim) is not { Length: > 0 } login
            || !long.TryParse(principal.FindFirstValue(IssuedAtClaim), CultureInfo.InvariantCulture, out var issuedAt))
        {
            return null;
        }

        return new CreatorIdentity(
            id,
            login,
            principal.FindFirstValue(DisplayNameClaim) ?? login,
            principal.FindFirstValue(EmailClaim),
            principal.FindFirstValue(EmailVerifiedClaim) == "true",
            DateTimeOffset.FromUnixTimeSeconds(issuedAt));
    }
}

/// <summary>Ergebnis eines Logins für den Zähler <c>pubpot.logins</c>.</summary>
public enum LoginResult
{
    Success,
    Failed,
    Cancelled,
}
