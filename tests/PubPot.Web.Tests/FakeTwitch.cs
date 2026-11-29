using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PubPot.Web.Creators;

namespace PubPot.Web.Tests;

/// <summary>
/// Nachgebautes Twitch für Tests (Schritt 8.1): Discovery, Schlüssel, Token-Endpunkt und <c>/helix/users</c>.
/// Die Tests rufen nie das echte Twitch auf. Jede Eigenschaft lässt sich pro Test verbiegen, um manipulierte
/// oder kaputte Antworten zu prüfen.
/// </summary>
public sealed class FakeTwitch : HttpMessageHandler
{
    public const string Authority = "https://id.twitch.test/oauth2";
    public const string ApiBaseUrl = "https://api.twitch.test/helix/";
    public const string ClientId = "test-client-id";
    public const string ClientSecret = "test-client-secret";
    public const string Code = "test-code-123";
    public const string AccessToken = "test-access-token-456";
    public const string RedirectUri = "http://localhost/signin-twitch";
    public const string AppToken = "test-app-token-789";

    private readonly RsaSecurityKey _key = NewKey("twitch-test");
    private readonly RsaSecurityKey _otherKey = NewKey("twitch-test");

    public ConcurrentQueue<Dictionary<string, string>> TokenRequests { get; } = new();

    // --- Was das ID-Token enthält (pro Test änderbar) ---
    public string? Nonce { get; set; }
    public string Subject { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Issuer { get; set; } = "";
    public TimeSpan ExpiresIn { get; set; }
    public bool SignWithOtherKey { get; set; }
    public string? Email { get; set; }
    public bool EmailVerified { get; set; }

    // --- Was /helix/users liefert ---
    public string ApiUserId { get; set; } = "";
    public string Login { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public HttpStatusCode ApiStatus { get; set; }

    // --- Was /helix/games kennt (Kategorien, Schritt 8.4) ---
    public ConcurrentDictionary<string, string> Categories { get; } = new(StringComparer.Ordinal);

    public FakeTwitch() => Reset();

    public void Reset()
    {
        TokenRequests.Clear();
        Nonce = null;
        Subject = "123456789";
        Audience = ClientId;
        Issuer = Authority;
        ExpiresIn = TimeSpan.FromMinutes(15);
        SignWithOtherKey = false;
        Email = "kim.streamt@example.com";
        EmailVerified = true;
        ApiUserId = "123456789";
        Login = "kim_streamt";
        DisplayName = "KimStreamt";
        ApiStatus = HttpStatusCode.OK;
        Categories.Clear();
        Categories["32399"] = "Counter-Strike 2";
        Categories["490744"] = "Stardew Valley";
    }

    /// <summary>Dieses Twitch in eine Test-App einbauen: Zugangsdaten, Adressen und HTTP-Aufrufe.</summary>
    public void UseIn(IWebHostBuilder builder)
    {
        builder.UseSetting("TwitchLogin:ClientId", ClientId);
        builder.UseSetting("TwitchLogin:ClientSecret", ClientSecret);
        builder.UseSetting("TwitchLogin:Authority", Authority);
        builder.UseSetting("TwitchLogin:ApiBaseUrl", ApiBaseUrl);
        builder.UseSetting("TwitchLogin:LoginsPerWindow", "100000");
        builder.ConfigureTestServices(services =>
        {
            // Configure läuft vor dem PostConfigure des Handlers, der daraus den Backchannel baut.
            services.Configure<OpenIdConnectOptions>(CreatorAuth.TwitchScheme, o => o.BackchannelHttpHandler = this);
            services.AddHttpClient<TwitchUserApi>().ConfigurePrimaryHttpMessageHandler(() => new NonDisposing(this));
            services.AddHttpClient<PubPot.Web.Games.TwitchCategories>().ConfigurePrimaryHttpMessageHandler(() => new NonDisposing(this));
        });
    }

    /// <summary>
    /// Kompletter Login wie im Browser (Start, Zustimmung bei „Twitch“, Rücksprung). Gibt die Cookies zurück,
    /// mit dem Login-Cookie des Creators darin.
    /// </summary>
    public async Task<CookieJar> LoginAsync(HttpClient client, string start = "/de/login/twitch")
    {
        var jar = new CookieJar();
        using var challenge = await TestSupport.GetAsync(client, start);
        jar.Update(challenge);
        var query = HttpUtility.ParseQueryString(challenge.Headers.Location!.Query);
        Nonce = query["nonce"];
        using var callback = await TestSupport.GetAsync(client,
            $"/signin-twitch?code={Code}&state={Uri.EscapeDataString(query["state"]!)}", cookie: jar.Header);
        jar.Update(callback);
        return jar.Get(CreatorAuth.CookieName) is null
            ? throw new InvalidOperationException("Login beim nachgebauten Twitch fehlgeschlagen.")
            : jar;
    }

    /// <summary>Als anderes Twitch-Konto auftreten (ID, Login-Name, Anzeigename, E-Mail).</summary>
    public void UseAccount(string id, string login, string displayName, string? email)
    {
        Subject = id;
        ApiUserId = id;
        Login = login;
        DisplayName = displayName;
        Email = email;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
        return url switch
        {
            Authority + "/.well-known/openid-configuration" => Json(Discovery()),
            Authority + "/keys" => Json(Keys()),
            Authority + "/token" when request.Method == HttpMethod.Post => await TokenAsync(request, cancellationToken),
            ApiBaseUrl + "users" => Users(request),
            ApiBaseUrl + "games" => Games(request),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private static object Discovery() => new Dictionary<string, object>
    {
        ["issuer"] = Authority,
        ["authorization_endpoint"] = Authority + "/authorize",
        ["token_endpoint"] = Authority + "/token",
        ["jwks_uri"] = Authority + "/keys",
        ["response_types_supported"] = new[] { "code" },
        ["subject_types_supported"] = new[] { "public" },
        ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
    };

    private object Keys()
    {
        var p = _key.Rsa.ExportParameters(false);
        return new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = _key.KeyId, n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } };
    }

    private async Task<HttpResponseMessage> TokenAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.ElementAtOrDefault(1) ?? ""));
        TokenRequests.Enqueue(form);

        // App-Token ohne Nutzer (client credentials) für öffentliche Abfragen wie Kategorien.
        if (form.GetValueOrDefault("grant_type") == "client_credentials")
        {
            return form.GetValueOrDefault("client_id") == ClientId && form.GetValueOrDefault("client_secret") == ClientSecret
                ? Json(new { access_token = AppToken, token_type = "bearer", expires_in = 3600 })
                : Json(new { error = "invalid_client" }, HttpStatusCode.BadRequest);
        }

        var valid = form.GetValueOrDefault("grant_type") == "authorization_code"
            && form.GetValueOrDefault("code") == Code
            && form.GetValueOrDefault("client_id") == ClientId
            && form.GetValueOrDefault("client_secret") == ClientSecret
            && form.GetValueOrDefault("redirect_uri") == RedirectUri
            && !string.IsNullOrEmpty(form.GetValueOrDefault("code_verifier"));
        if (!valid)
        {
            return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
        }

        return Json(new { access_token = AccessToken, token_type = "bearer", expires_in = 3600, id_token = IdToken() });
    }

    private string IdToken()
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object> { ["sub"] = Subject, ["preferred_username"] = DisplayName };
        if (Nonce is not null)
        {
            claims["nonce"] = Nonce;
        }

        if (Email is not null)
        {
            claims["email"] = Email;
            claims["email_verified"] = EmailVerified;
        }

        // Abgelaufene Tokens liegen weit genug zurück, damit auch die Toleranz von 5 Minuten nicht hilft.
        var expires = now + ExpiresIn;
        var issued = ExpiresIn > TimeSpan.Zero ? now : expires - TimeSpan.FromMinutes(15);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(SignWithOtherKey ? _otherKey : _key, SecurityAlgorithms.RsaSha256),
        });
    }

    private HttpResponseMessage Users(HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.ToString() != "Bearer " + AccessToken
            || !request.Headers.TryGetValues("Client-Id", out var ids) || ids.Single() != ClientId)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        return ApiStatus == HttpStatusCode.OK
            ? Json(new { data = new[] { new { id = ApiUserId, login = Login, display_name = DisplayName } } })
            : new HttpResponseMessage(ApiStatus);
    }

    private HttpResponseMessage Games(HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.ToString() != "Bearer " + AppToken
            || !request.Headers.TryGetValues("Client-Id", out var ids) || ids.Single() != ClientId)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
        var match = Categories.Where(c => c.Key == query["id"] || c.Value == query["name"])
            .Select(c => new { id = c.Key, name = c.Value, box_art_url = "", igdb_id = "" });
        return Json(new { data = match.ToArray() });
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static RsaSecurityKey NewKey(string keyId) => new(RSA.Create(2048)) { KeyId = keyId };

    /// <summary>Die HttpClientFactory entsorgt Handler regelmäßig. Das gemeinsame Fake soll dabei weiterleben.</summary>
    private sealed class NonDisposing(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override void Dispose(bool disposing)
        {
        }
    }
}
