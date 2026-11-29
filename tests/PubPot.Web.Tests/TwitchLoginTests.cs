using System.Diagnostics.Metrics;
using System.Net;
using System.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using PubPot.Web.Creators;
using PubPot.Web.Monitoring;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Login für Creator mit Twitch über OpenID Connect, gegen ein nachgebautes Twitch (Schritt 8.1, E-062):
/// der normale Ablauf, manipulierte Antworten, Cookies, Abmelden und Trennung vom Admin-Login.
/// </summary>
[Collection("Database")]
public sealed class TwitchLoginTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private readonly DatabaseWebFactory _factory = factory;
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await _factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private FakeTwitch Twitch => _factory.Twitch;

    /// <summary>Wie ein Browser: Login starten, bei „Twitch“ zustimmen, mit Code und State zurück.</summary>
    private async Task<LoginFlow> LoginAsync(string start = "/de/login/twitch", Action<FakeTwitch>? tamper = null,
        Func<string, string>? callbackQuery = null)
    {
        var jar = new CookieJar();
        using var challenge = await GetAsync(_client, start);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        jar.Update(challenge);

        var authorize = challenge.Headers.Location!;
        var query = HttpUtility.ParseQueryString(authorize.Query);
        Twitch.Nonce = query["nonce"];
        tamper?.Invoke(Twitch);

        var state = query["state"]!;
        var callback = "/signin-twitch?" + (callbackQuery?.Invoke(state)
            ?? $"code={FakeTwitch.Code}&state={Uri.EscapeDataString(state)}&scope=openid+user%3Aread%3Aemail");
        var response = await GetAsync(_client, callback, cookie: jar.Header);
        jar.Update(response);
        return new LoginFlow(authorize, response, jar);
    }

    private sealed record LoginFlow(Uri Authorize, HttpResponseMessage Callback, CookieJar Jar) : IDisposable
    {
        public string? CreatorCookie => Jar.Get(CreatorAuth.CookieName);

        public void Dispose() => Callback.Dispose();
    }

    [Fact]
    public async Task Start_redirects_to_twitch_with_code_flow_pkce_and_requested_claims()
    {
        using var flow = await LoginAsync();
        var query = HttpUtility.ParseQueryString(flow.Authorize.Query);

        Assert.Equal(FakeTwitch.Authority + "/authorize", flow.Authorize.GetLeftPart(UriPartial.Path));
        Assert.Equal(FakeTwitch.ClientId, query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.True(query["response_mode"] is null or "query"); // Code per Adresse zurück, kein form_post
        Assert.Equal("openid user:read:email", query["scope"]);
        Assert.Equal(FakeTwitch.RedirectUri, query["redirect_uri"]); // aus Site:BaseUrl, nicht aus dem Host-Header
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        Assert.Contains("\"email\"", query["claims"], StringComparison.Ordinal);
        Assert.Null(query["x-client-SKU"]);
        Assert.DoesNotContain(FakeTwitch.ClientSecret, flow.Authorize.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Successful_login_sets_a_separate_host_only_cookie_and_shows_the_channel()
    {
        using var flow = await LoginAsync();

        Assert.Equal(HttpStatusCode.Redirect, flow.Callback.StatusCode);
        Assert.Equal("/de/me", flow.Callback.Headers.Location!.OriginalString);
        var setCookie = flow.Callback.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(CreatorAuth.CookieName + "=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("path=/", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.Ordinal);
        Assert.Contains("samesite=lax", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("expires=", setCookie, StringComparison.Ordinal); // endet mit dem Browser

        // Der Code wurde genau einmal mit Secret und PKCE-Verifier eingetauscht.
        var token = Assert.Single(Twitch.TokenRequests);
        Assert.Equal(FakeTwitch.Code, token["code"]);

        using var me = await GetAsync(_client, "/de/me", cookie: flow.Jar.Header);
        var html = await me.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains("KimStreamt", html, StringComparison.Ordinal);
        Assert.Contains("https://www.twitch.tv/kim_streamt", html, StringComparison.Ordinal);
        Assert.Contains("kim.streamt@example.com", html, StringComparison.Ordinal);
        Assert.Contains("no-store", me.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Return_url_is_kept_for_local_paths_and_ignored_for_other_sites()
    {
        using (var local = await LoginAsync("/en/login/twitch?returnUrl=%2Fen%2Fsignup%2Fcreator"))
        {
            Assert.Equal("/en/signup/creator", local.Callback.Headers.Location!.OriginalString);
        }

        foreach (var foreign in new[] { "https://evil.example/", "//evil.example/", "/\\evil.example/" })
        {
            Twitch.Reset();
            using var flow = await LoginAsync("/en/login/twitch?returnUrl=" + Uri.EscapeDataString(foreign));
            Assert.Equal("/en/me", flow.Callback.Headers.Location!.OriginalString);
        }
    }

    public static TheoryData<string> Tampering() =>
    [
        "falsche-signatur",
        "abgelaufen",
        "fremder-empfaenger",
        "fremder-aussteller",
        "falsche-nonce",
        "ohne-nonce",
        "anderer-kanal-in-der-api",
        "api-fehler",
    ];

    /// <summary>Jede manipulierte oder kaputte Antwort endet ohne Login-Cookie mit einem freundlichen Hinweis.</summary>
    [Theory]
    [MemberData(nameof(Tampering))]
    public async Task Tampered_or_broken_answers_are_rejected(string kind)
    {
        using var flow = await LoginAsync(tamper: twitch =>
        {
            switch (kind)
            {
                case "falsche-signatur": twitch.SignWithOtherKey = true; break;
                case "abgelaufen": twitch.ExpiresIn = TimeSpan.FromMinutes(-30); break;
                case "fremder-empfaenger": twitch.Audience = "andere-app"; break;
                case "fremder-aussteller": twitch.Issuer = "https://evil.example"; break;
                case "falsche-nonce": twitch.Nonce = "nicht-die-nonce"; break;
                case "ohne-nonce": twitch.Nonce = null; break;
                case "anderer-kanal-in-der-api": twitch.ApiUserId = "999"; break;
                case "api-fehler": twitch.ApiStatus = HttpStatusCode.ServiceUnavailable; break;
            }
        });

        Assert.Equal(HttpStatusCode.Redirect, flow.Callback.StatusCode);
        Assert.Equal("/de/me?login=failed", flow.Callback.Headers.Location!.OriginalString);
        Assert.Null(flow.CreatorCookie);
    }

    /// <summary>Ein untergeschobener Rücksprung (falsches State, ohne Korrelations-Cookie) wird nie eingelöst.</summary>
    [Fact]
    public async Task Forged_callback_is_rejected_without_calling_twitch()
    {
        using var forged = await LoginAsync(callbackQuery: _ => $"code={FakeTwitch.Code}&state=gefaelscht");
        Assert.Equal("/de/me?login=failed", forged.Callback.Headers.Location!.OriginalString);

        using var noCookies = await GetAsync(_client, $"/signin-twitch?code={FakeTwitch.Code}&state=irgendwas");
        Assert.Equal(HttpStatusCode.Redirect, noCookies.StatusCode);
        Assert.Null(new CookieJar().Update(noCookies).Get(CreatorAuth.CookieName));
        Assert.Empty(Twitch.TokenRequests);
    }

    [Fact]
    public async Task Cancelling_at_twitch_shows_a_hint_instead_of_an_error()
    {
        using var flow = await LoginAsync("/en/login/twitch",
            callbackQuery: state => $"error=access_denied&error_description=The+user+denied+you+access&state={Uri.EscapeDataString(state)}");

        Assert.Equal("/en/me?login=cancelled", flow.Callback.Headers.Location!.OriginalString);
        Assert.Null(flow.CreatorCookie);
        using var me = await GetAsync(_client, "/en/me?login=cancelled");
        Assert.Contains("You cancelled the sign-in at Twitch.", await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logout_removes_the_cookie()
    {
        using var flow = await LoginAsync();

        using var logout = await PostFormAsync(_client, "/de/me?handler=Logout", [], tokenSource: "/de/me", cookie: flow.Jar.Header);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("/de/me?status=loggedout", logout.Headers.Location!.OriginalString);
        flow.Jar.Update(logout);
        Assert.Null(flow.CreatorCookie);

        using var me = await GetAsync(_client, "/de/me?status=loggedout", cookie: flow.Jar.Header);
        var html = await me.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Du bist abgemeldet.", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/de/login/twitch\"", html, StringComparison.Ordinal);
    }

    /// <summary>Zwei getrennte Logins: Das Creator-Cookie öffnet den Admin-Bereich nicht.</summary>
    [Fact]
    public async Task Creator_cookie_does_not_open_the_admin_area()
    {
        using var flow = await LoginAsync();

        using var admin = await GetAsync(_client, "/admin", cookie: flow.Jar.Header);
        Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
        Assert.Equal("/admin/login", admin.Headers.Location!.AbsolutePath);

        var adminCookie = await LoginAsAdminAsync(_client);
        using var me = await GetAsync(_client, "/de/me", cookie: adminCookie);
        Assert.DoesNotContain("KimStreamt", await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logins_are_counted_by_result()
    {
        using var logins = new MetricCollector<long>(
            _factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.logins");

        using (await LoginAsync())
        {
        }

        using (await LoginAsync(tamper: t => t.SignWithOtherKey = true))
        {
        }

        Assert.Equal(["success", "failed"], logins.GetMeasurementSnapshot().Select(m => (string?)m.Tags["result"]));
    }

    /// <summary>Weder Code, Token noch Angaben aus dem Twitch-Konto landen im Log (wie in Schritt 7.1).</summary>
    [Fact]
    public async Task Nothing_personal_or_secret_ends_up_in_the_log()
    {
        _factory.Logs.Start();
        try
        {
            using var ok = await LoginAsync();
            using (await GetAsync(_client, "/de/me", cookie: ok.Jar.Header))
            {
            }

            using (await LoginAsync(tamper: t => t.Audience = "andere-app"))
            {
            }
        }
        finally
        {
            _factory.Logs.Stop();
        }

        var log = string.Join("\n", _factory.Logs.Entries);
        Assert.Contains("Twitch-Login fehlgeschlagen", log, StringComparison.Ordinal);
        foreach (var secret in new[]
        {
            FakeTwitch.Code, FakeTwitch.AccessToken, FakeTwitch.ClientSecret, "kim.streamt@example.com", "kim_streamt",
            "KimStreamt", "123456789",
        })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Login_start_is_rate_limited_per_ip()
    {
        using var strict = _factory.WithWebHostBuilder(b => b.UseSetting("TwitchLogin:LoginsPerWindow", "2"));
        var client = CreateClient(strict);

        for (var i = 0; i < 2; i++)
        {
            using var ok = await GetAsync(client, "/de/login/twitch");
            Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        }

        using var blocked = await GetAsync(client, "/de/login/twitch");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }
}

/// <summary>Ziele von Weiterleitungen bestehen nur aus festen Werten (CodeQL cs/web/unvalidated-url-redirection).</summary>
public sealed class CreatorRedirectTests
{
    [Theory]
    [InlineData("de", "/de/me")]
    [InlineData("EN", "/en/me")]
    [InlineData("fr", "/de/me")]
    [InlineData("evil.example", "/de/me")]
    [InlineData("/\\evil.example", "/de/me")]
    [InlineData(null, "/de/me")]
    public void My_area_path_only_uses_known_languages(string? culture, string expected) =>
        Assert.Equal(expected, CreatorAuth.MyAreaPath(culture));

    [Theory]
    [InlineData("/de/signup/creator", true)]
    [InlineData("/", true)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("de/me", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_local_paths_are_return_targets(string? path, bool local) =>
        Assert.Equal(local, CreatorAuth.IsLocalPath(path));
}

/// <summary>Ohne Zugangsdaten gibt es weder den Login noch „Mein Bereich“. Halbe Zugangsdaten verhindern den Start.</summary>
public sealed class TwitchLoginDisabledTests(PubPotWebFactory factory) : IClassFixture<PubPotWebFactory>
{
    [Theory]
    [InlineData("/de/login/twitch")]
    [InlineData("/en/me")]
    [InlineData("/signin-twitch?code=x&state=y")]
    public async Task Without_credentials_login_pages_do_not_exist(string path)
    {
        using var response = await GetAsync(CreateClient(factory), path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("TwitchLogin:ClientId")]
    [InlineData("TwitchLogin:ClientSecret")]
    public void Only_one_of_the_credentials_stops_the_start(string key)
    {
        using var half = factory.WithWebHostBuilder(b => b.UseSetting(key, "nur-die-haelfte"));

        var error = Assert.ThrowsAny<Exception>(() => half.CreateClient());
        Assert.Contains("TwitchLogin", error.ToString(), StringComparison.Ordinal);
    }
}

/// <summary>Minimaler Cookie-Speicher für Tests, die Weiterleitungen einzeln verfolgen.</summary>
public sealed class CookieJar
{
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    /// <summary>Für den Cookie-Header, <c>null</c> ohne Cookies (ein leerer Header wäre ungültig).</summary>
    public string? Header => _cookies.Count == 0 ? null : string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}"));

    public string? Get(string name) => _cookies.TryGetValue(name, out var value) ? $"{name}={value}" : null;

    public CookieJar Update(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return this;
        }

        foreach (var cookie in cookies)
        {
            var pair = cookie.Split(';')[0].Split('=', 2);
            var expired = cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase);
            if (expired || pair[1].Length == 0)
            {
                _cookies.Remove(pair[0]);
            }
            else
            {
                _cookies[pair[0]] = pair[1];
            }
        }

        return this;
    }
}
