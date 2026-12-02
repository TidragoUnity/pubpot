namespace PubPot.Web.Developers;

/// <summary>
/// Login für Entwickler mit Steam (Abschnitt "SteamLogin", in Docker <c>SteamLogin__Enabled</c>, Schritt 13.1, E-086).
/// Steam braucht dafür weder eine registrierte App noch ein Secret, deshalb gibt es nur einen Schalter.
/// </summary>
public sealed class SteamLoginOptions
{
    public const string SectionName = "SteamLogin";

    /// <summary>Aus, bis der Entwickler-Bereich fertig ist. Ohne Schalter gibt es weder Login noch Seite (404).</summary>
    public bool Enabled { get; set; }

    /// <summary>Anmeldeseite von Steam (OpenID 2.0). Tests setzen hier ein nachgebautes Steam ein.</summary>
    public string Endpoint { get; set; } = "https://steamcommunity.com/openid/login";

    /// <summary>Ohne Aktivität endet die Sitzung nach dieser Zeit (jede Anfrage verlängert sie).</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Spätestens nach dieser Zeit muss man sich neu anmelden, auch bei Aktivität.</summary>
    public TimeSpan MaxSessionLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// So alt darf die Bestätigung von Steam höchstens sein (Zeitstempel in <c>openid.response_nonce</c>). Eine
    /// mitgeschnittene, ältere Antwort lässt sich damit nicht noch einmal verwenden.
    /// </summary>
    public TimeSpan MaxResponseAge { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Rate-Limit pro IP-Adresse für den Start des Logins.</summary>
    public int LoginsPerWindow { get; set; } = 20;

    public TimeSpan LoginWindow { get; set; } = TimeSpan.FromMinutes(10);

    public static bool IsValid(SteamLoginOptions options) =>
        Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        && options.IdleTimeout > TimeSpan.Zero
        && options.MaxSessionLifetime >= options.IdleTimeout
        && options.MaxResponseAge > TimeSpan.Zero
        && options.LoginsPerWindow >= 1
        && options.LoginWindow > TimeSpan.Zero;
}
