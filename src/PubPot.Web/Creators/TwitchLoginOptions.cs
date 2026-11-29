namespace PubPot.Web.Creators;

/// <summary>
/// Login für Creator mit Twitch (Abschnitt "TwitchLogin", in Docker <c>TwitchLogin__ClientId</c> und
/// <c>TwitchLogin__ClientSecret</c>, Schritt 8.1, E-062). Ohne beide Werte ist der Login aus.
/// </summary>
/// <remarks>
/// Eine eigene Twitch-App nur für den Login, nicht die Zugangsdaten des Workers oder der Studie (F-001).
/// Twitch erlaubt als Rücksprungadresse nur https, lokal also <c>https://localhost/signin-twitch</c> (Caddy)
/// oder <c>https://localhost:5081/signin-twitch</c> (dotnet run).
/// </remarks>
public sealed class TwitchLoginOptions
{
    public const string SectionName = "TwitchLogin";

    public string ClientId { get; set; } = "";

    public string ClientSecret { get; set; } = "";

    /// <summary>OpenID-Connect-Anbieter. Tests setzen hier einen nachgebauten Twitch ein.</summary>
    public string Authority { get; set; } = "https://id.twitch.tv/oauth2";

    /// <summary>Twitch-Schnittstelle (Helix) für den Login-Namen des Kanals.</summary>
    public string ApiBaseUrl { get; set; } = "https://api.twitch.tv/helix/";

    /// <summary>Ohne Aktivität endet die Sitzung nach dieser Zeit (jede Anfrage verlängert sie).</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Spätestens nach dieser Zeit muss man sich neu anmelden, auch bei Aktivität.</summary>
    public TimeSpan MaxSessionLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Rate-Limit pro IP-Adresse für den Start des Logins (jeder Start erzeugt Cookies und einen Aufruf bei Twitch).</summary>
    public int LoginsPerWindow { get; set; } = 20;

    public TimeSpan LoginWindow { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>
    /// Beim Start prüfen (fail fast): beide Zugangsdaten oder keine. Nur eine von beiden ist fast immer ein
    /// Kopierfehler in der <c>.env</c>, und der Login fiele sonst erst beim ersten Versuch aus.
    /// </summary>
    public static bool IsValid(TwitchLoginOptions options) =>
        string.IsNullOrWhiteSpace(options.ClientId) == string.IsNullOrWhiteSpace(options.ClientSecret)
        && IsHttpsUrl(options.Authority)
        && IsHttpsUrl(options.ApiBaseUrl)
        && options.IdleTimeout > TimeSpan.Zero
        && options.MaxSessionLifetime >= options.IdleTimeout
        && options.LoginsPerWindow >= 1
        && options.LoginWindow > TimeSpan.Zero;

    private static bool IsHttpsUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
