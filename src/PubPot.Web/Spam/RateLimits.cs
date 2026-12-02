using System.Threading.RateLimiting;
using PubPot.Web.Admin;
using PubPot.Web.Creators;
using PubPot.Web.Developers;

namespace PubPot.Web.Spam;

/// <summary>
/// Rate-Limiting für Formulare: höchstens N Absendungen (POST) pro IP-Adresse und Zeitfenster.
/// Das Anzeigen der Seiten (GET) ist nicht begrenzt. Zu viele Absendungen → 429 mit freundlicher Seite.
/// </summary>
/// <remarks>
/// Hinter Caddy sähe die App sonst nur die IP von Caddy, und alle Besucher teilten sich ein Kontingent.
/// Die echte Client-IP setzt die Forwarded-Headers-Middleware, nur für den vertrauten Proxy (E-033).
/// Die IP wird nur im Arbeitsspeicher als Schlüssel verwendet, nie gespeichert oder geloggt.
/// </remarks>
public static class RateLimits
{
    public const string FormPosts = "form-posts";

    /// <summary>Login-Versuche im Admin-Bereich, zusätzlich zur Sperre des Kontos (E-026).</summary>
    public const string AdminLogin = "admin-login";

    public static IServiceCollection AddFormRateLimiting(
        this IServiceCollection services, SpamOptions spam, AdminOptions admin, TwitchLoginOptions twitch, SteamLoginOptions steam) =>
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(FormPosts, context => PostsPerIp(context, spam.MaxPostsPerWindow, spam.Window));
            o.AddPolicy(AdminLogin, context => PostsPerIp(context, admin.LoginPostsPerWindow, admin.LoginWindow));
            // Start des Twitch-Logins ist ein GET (Link), deshalb hier jede Anfrage zählen.
            o.AddPolicy(CreatorAuth.RateLimitPolicy, context => RequestsPerIp(context, twitch.LoginsPerWindow, twitch.LoginWindow));
            o.AddPolicy(DeveloperAuth.RateLimitPolicy, context => RequestsPerIp(context, steam.LoginsPerWindow, steam.LoginWindow));
        });

    private static RateLimitPartition<string> PostsPerIp(HttpContext context, int limit, TimeSpan window) =>
        HttpMethods.IsPost(context.Request.Method)
            ? RequestsPerIp(context, limit, window)
            : RateLimitPartition.GetNoLimiter("get");

    private static RateLimitPartition<string> RequestsPerIp(HttpContext context, int limit, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = window,
                QueueLimit = 0,
            });
}
