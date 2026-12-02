using System.Diagnostics.Metrics;
using System.Net;
using System.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Primitives;
using PubPot.Web.Developers;
using PubPot.Web.Monitoring;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Login für Entwickler mit Steam über OpenID 2.0, gegen ein nachgebautes Steam (Schritt 13.1, E-086): der normale
/// Ablauf, manipulierte Antworten, Cookies, Abmelden und die Trennung von Admin- und Creator-Login.
/// </summary>
[Collection("Database")]
public sealed class SteamLoginTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private readonly DatabaseWebFactory _factory = factory;
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await _factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private FakeSteamLogin Steam => _factory.SteamLogin;

    /// <summary>Wie ein Browser: Login starten, bei „Steam“ anmelden, mit der Bestätigung zurück.</summary>
    private async Task<LoginFlow> LoginAsync(string start = "/de/login/steam", string mode = "id_res",
        Func<string, string>? callback = null)
    {
        var jar = new CookieJar();
        using var challenge = await GetAsync(_client, start);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        jar.Update(challenge);

        var login = challenge.Headers.Location!;
        var path = Steam.Callback(login, mode);
        var response = await GetAsync(_client, callback?.Invoke(path) ?? path, cookie: jar.Header);
        jar.Update(response);
        return new LoginFlow(login, response, jar);
    }

    private sealed record LoginFlow(Uri Login, HttpResponseMessage Callback, CookieJar Jar) : IDisposable
    {
        public string? DeveloperCookie => Jar.Get(DeveloperAuth.CookieName);

        public void Dispose() => Callback.Dispose();
    }

    [Fact]
    public async Task Start_redirects_to_steam_with_a_plain_openid_request()
    {
        using var flow = await LoginAsync();
        var query = HttpUtility.ParseQueryString(flow.Login.Query);

        Assert.Equal(FakeSteamLogin.Endpoint, flow.Login.GetLeftPart(UriPartial.Path));
        Assert.Equal("http://specs.openid.net/auth/2.0", query["openid.ns"]);
        Assert.Equal("checkid_setup", query["openid.mode"]);
        Assert.Equal("http://specs.openid.net/auth/2.0/identifier_select", query["openid.claimed_id"]);
        Assert.Equal("http://localhost", query["openid.realm"]);
        Assert.StartsWith("http://localhost/signin-steam?state=", query["openid.return_to"], StringComparison.Ordinal);
        // Keine Fragen nach E-Mail oder Namen (Attribute Exchange): Steam liefert sie nicht, wir wollen sie nicht.
        Assert.DoesNotContain(query.AllKeys, key => key!.StartsWith("openid.ax", StringComparison.Ordinal) || key == "openid.ns.ax");
    }

    [Fact]
    public async Task Successful_login_sets_a_separate_host_only_cookie_and_shows_the_account()
    {
        using var flow = await LoginAsync();

        Assert.Equal(HttpStatusCode.Redirect, flow.Callback.StatusCode);
        Assert.Equal("/de/dev", flow.Callback.Headers.Location!.OriginalString);
        var setCookie = flow.Callback.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(DeveloperAuth.CookieName + "=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("path=/", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.Ordinal);
        Assert.Contains("samesite=lax", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("expires=", setCookie, StringComparison.Ordinal); // endet mit dem Browser

        // Genau eine Rückfrage bei Steam, mit allen Feldern der Antwort und der Signatur.
        var check = Assert.Single(Steam.Checks);
        Assert.Equal("check_authentication", check["openid.mode"]);
        Assert.Equal(FakeSteamLogin.Signature, check["openid.sig"]);
        Assert.False(check.ContainsKey("state"));

        using var dev = await GetAsync(_client, "/de/dev", cookie: flow.Jar.Header);
        var html = await dev.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, dev.StatusCode);
        Assert.Contains("Angemeldet mit dem Steam-Konto " + FakeSteamLogin.SteamId, html, StringComparison.Ordinal);
        Assert.Contains("https://steamcommunity.com/profiles/" + FakeSteamLogin.SteamId, html, StringComparison.Ordinal);
        Assert.Contains("no-store", dev.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Return_url_is_kept_for_local_paths_and_ignored_for_other_sites()
    {
        using (var local = await LoginAsync("/en/login/steam?returnUrl=%2Fen%2Fsignup%2Fdeveloper"))
        {
            Assert.Equal("/en/signup/developer", local.Callback.Headers.Location!.OriginalString);
        }

        foreach (var foreign in new[] { "https://evil.example/", "//evil.example/", "/\\evil.example/" })
        {
            using var flow = await LoginAsync("/en/login/steam?returnUrl=" + Uri.EscapeDataString(foreign));
            Assert.Equal("/en/dev", flow.Callback.Headers.Location!.OriginalString);
        }
    }

    public static TheoryData<string> Tampering() =>
    [
        "fremder-server-in-der-id",
        "keine-steam-id",
        "id-und-identity-verschieden",
        "anderer-endpunkt",
        "id-nicht-signiert",
        "zu-alt",
        "aus-der-zukunft",
        "steam-sagt-ungueltig",
        "steam-nicht-erreichbar",
        "andere-ruecksprungadresse",
    ];

    /// <summary>Jede manipulierte oder kaputte Antwort endet ohne Login-Cookie mit einem freundlichen Hinweis.</summary>
    [Theory]
    [MemberData(nameof(Tampering))]
    public async Task Tampered_or_broken_answers_are_rejected(string kind)
    {
        Func<string, string>? callback = null;
        switch (kind)
        {
            case "fremder-server-in-der-id": Steam.ClaimedId = "https://evil.example/openid/id/" + FakeSteamLogin.SteamId; break;
            case "keine-steam-id": Steam.ClaimedId = "https://steamcommunity.com/openid/id/123"; break;
            case "id-und-identity-verschieden": Steam.Identity = "https://steamcommunity.com/openid/id/76561199000000002"; break;
            case "anderer-endpunkt": Steam.OpEndpoint = "https://evil.example/openid/login"; break;
            case "id-nicht-signiert": Steam.Signed = "signed,op_endpoint,identity,return_to,response_nonce,assoc_handle"; break;
            case "zu-alt": Steam.ResponseAge = TimeSpan.FromMinutes(10); break;
            case "aus-der-zukunft": Steam.ResponseAge = TimeSpan.FromMinutes(-10); break;
            case "steam-sagt-ungueltig": Steam.IsValid = false; break;
            case "steam-nicht-erreichbar": Steam.CheckStatus = HttpStatusCode.ServiceUnavailable; break;
            case "andere-ruecksprungadresse":
                callback = path => path.Replace("openid.return_to=http%3A%2F%2Flocalhost%2Fsignin-steam",
                    "openid.return_to=http%3A%2F%2Fevil.example%2Fsignin-steam", StringComparison.Ordinal);
                break;
        }

        using var flow = await LoginAsync(callback: callback);

        Assert.Equal(HttpStatusCode.Redirect, flow.Callback.StatusCode);
        Assert.Equal("/de/dev?login=failed", flow.Callback.Headers.Location!.OriginalString);
        Assert.Null(flow.DeveloperCookie);
    }

    /// <summary>Ein untergeschobener Rücksprung (falsches State, ohne Korrelations-Cookie) wird nie bei Steam geprüft.</summary>
    [Fact]
    public async Task Forged_callback_is_rejected_without_asking_steam()
    {
        using var forged = await LoginAsync(callback: path => "/signin-steam?state=gefaelscht&" + path.Split('&', 2)[1]);
        Assert.Equal("/de/dev?login=failed", forged.Callback.Headers.Location!.OriginalString);
        Assert.Null(forged.DeveloperCookie);

        // Eine echte Antwort, aber ohne die Cookies des Browsers, der den Login gestartet hat.
        using var challenge = await GetAsync(_client, "/de/login/steam");
        using var noCookies = await GetAsync(_client, Steam.Callback(challenge.Headers.Location!));
        Assert.Equal(HttpStatusCode.Redirect, noCookies.StatusCode);
        Assert.Null(new CookieJar().Update(noCookies).Get(DeveloperAuth.CookieName));
        Assert.Empty(Steam.Checks);
    }

    [Fact]
    public async Task Cancelling_at_steam_shows_a_hint_instead_of_an_error()
    {
        using var flow = await LoginAsync("/en/login/steam", mode: "cancel");

        Assert.Equal("/en/dev?login=cancelled", flow.Callback.Headers.Location!.OriginalString);
        Assert.Null(flow.DeveloperCookie);
        Assert.Empty(Steam.Checks);
        using var dev = await GetAsync(_client, "/en/dev?login=cancelled");
        Assert.Contains("You cancelled the sign-in at Steam.", await dev.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logout_removes_the_cookie()
    {
        using var flow = await LoginAsync();

        using var logout = await PostFormAsync(_client, "/de/dev?handler=Logout", [], tokenSource: "/de/dev", cookie: flow.Jar.Header);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("/de/dev?status=loggedout", logout.Headers.Location!.OriginalString);
        flow.Jar.Update(logout);
        Assert.Null(flow.DeveloperCookie);

        using var dev = await GetAsync(_client, "/de/dev?status=loggedout", cookie: flow.Jar.Header);
        var html = await dev.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Du bist abgemeldet.", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/de/login/steam\"", html, StringComparison.Ordinal);
    }

    /// <summary>Drei getrennte Logins: Das Entwickler-Cookie öffnet weder den Admin- noch den Creator-Bereich, und umgekehrt.</summary>
    [Fact]
    public async Task Developer_cookie_is_separate_from_admin_and_creator()
    {
        using var flow = await LoginAsync();

        using (var admin = await GetAsync(_client, "/admin", cookie: flow.Jar.Header))
        {
            Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
            Assert.Equal("/admin/login", admin.Headers.Location!.AbsolutePath);
        }

        using (var me = await GetAsync(_client, "/de/me", cookie: flow.Jar.Header))
        {
            Assert.Contains("href=\"/de/login/twitch\"", await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var adminCookie = await LoginAsAdminAsync(_client);
        var creator = await _factory.Twitch.LoginAsync(_client);
        foreach (var other in new[] { adminCookie, creator.Header! })
        {
            using var dev = await GetAsync(_client, "/de/dev", cookie: other);
            var html = await dev.Content.ReadAsStringAsync(Ct);
            Assert.Contains("href=\"/de/login/steam\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeSteamLogin.SteamId, html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Logins_are_counted_by_result()
    {
        using var logins = new MetricCollector<long>(
            _factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.developer.logins");

        using (await LoginAsync())
        {
        }

        Steam.IsValid = false;
        using (await LoginAsync())
        {
        }

        using (await LoginAsync(mode: "cancel"))
        {
        }

        Assert.Equal(["success", "failed", "cancelled"], logins.GetMeasurementSnapshot().Select(m => (string?)m.Tags["result"]));
    }

    /// <summary>Weder die Steam-ID noch die Signatur landen im Log (wie in Schritt 7.1).</summary>
    [Fact]
    public async Task Nothing_personal_ends_up_in_the_log()
    {
        _factory.Logs.Start();
        try
        {
            using var ok = await LoginAsync();
            using (await GetAsync(_client, "/de/dev", cookie: ok.Jar.Header))
            {
            }

            Steam.ClaimedId = "https://evil.example/openid/id/" + FakeSteamLogin.SteamId;
            using (await LoginAsync())
            {
            }
        }
        finally
        {
            _factory.Logs.Stop();
        }

        var log = string.Join("\n", _factory.Logs.Entries);
        Assert.Contains("Steam-Login fehlgeschlagen", log, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeSteamLogin.SteamId, log, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeSteamLogin.Signature, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_start_is_rate_limited_per_ip()
    {
        using var strict = _factory.WithWebHostBuilder(b => b.UseSetting("SteamLogin:LoginsPerWindow", "2"));
        var client = CreateClient(strict);

        for (var i = 0; i < 2; i++)
        {
            using var ok = await GetAsync(client, "/de/login/steam");
            Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        }

        using var blocked = await GetAsync(client, "/de/login/steam");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }
}

/// <summary>Eigene Prüfungen der Antwort von Steam, ohne Web-App (Schritt 13.1).</summary>
public sealed class SteamAnswerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, StringValues> Answer() => new()
    {
        ["openid.claimed_id"] = "https://steamcommunity.com/openid/id/" + FakeSteamLogin.SteamId,
        ["openid.identity"] = "https://steamcommunity.com/openid/id/" + FakeSteamLogin.SteamId,
        ["openid.op_endpoint"] = FakeSteamLogin.Endpoint,
        ["openid.signed"] = "signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle",
        ["openid.response_nonce"] = "2026-12-02T09:58:00ZXyZ",
    };

    private static string? Verify(Dictionary<string, StringValues> answer) =>
        DeveloperAuth.VerifiedSteamId(new QueryCollection(answer), FakeSteamLogin.Endpoint, Now, TimeSpan.FromMinutes(5));

    [Fact]
    public void A_correct_answer_gives_the_steam_id() => Assert.Equal(FakeSteamLogin.SteamId, Verify(Answer()));

    [Theory]
    [InlineData("openid.claimed_id", "http://steamcommunity.com/openid/id/76561199000000001")]
    [InlineData("openid.claimed_id", "https://steamcommunity.com.evil.example/openid/id/76561199000000001")]
    [InlineData("openid.claimed_id", "https://steamcommunity.com/openid/id/76561199000000001/")]
    [InlineData("openid.claimed_id", "https://steamcommunity.com/openid/id/7656119900000000a")]
    [InlineData("openid.claimed_id", "https://steamcommunity.com/openid/id/765611990000000011")]
    [InlineData("openid.op_endpoint", "https://steamcommunity.com/openid/login/")]
    [InlineData("openid.signed", "signed,op_endpoint,claimed_id,identity,return_to,assoc_handle")]
    [InlineData("openid.response_nonce", "2026-12-02T09:50:00ZXyZ")]
    [InlineData("openid.response_nonce", "kein-zeitstempel-hier")]
    [InlineData("openid.response_nonce", "")]
    public void A_single_wrong_field_rejects_the_answer(string field, string value)
    {
        var answer = Answer();
        answer[field] = value;

        Assert.Null(Verify(answer));
    }

    [Theory]
    [InlineData("openid.claimed_id")]
    [InlineData("openid.identity")]
    [InlineData("openid.op_endpoint")]
    [InlineData("openid.signed")]
    [InlineData("openid.response_nonce")]
    public void A_missing_or_doubled_field_rejects_the_answer(string field)
    {
        var missing = Answer();
        missing.Remove(field);
        Assert.Null(Verify(missing));

        var doubled = Answer();
        doubled[field] = new StringValues([doubled[field][0], doubled[field][0]]);
        Assert.Null(Verify(doubled));
    }

    [Theory]
    [InlineData("de", "/de/dev")]
    [InlineData("EN", "/en/dev")]
    [InlineData("fr", "/de/dev")]
    [InlineData("/\\evil.example", "/de/dev")]
    [InlineData(null, "/de/dev")]
    public void Dev_area_path_only_uses_known_languages(string? culture, string expected) =>
        Assert.Equal(expected, DeveloperAuth.DevAreaPath(culture));
}

/// <summary>Ohne Schalter gibt es weder den Login noch den Entwickler-Bereich. Eine kaputte Adresse verhindert den Start.</summary>
public sealed class SteamLoginDisabledTests(PubPotWebFactory factory) : IClassFixture<PubPotWebFactory>
{
    [Theory]
    [InlineData("/de/login/steam")]
    [InlineData("/en/dev")]
    [InlineData("/de/dev/confirm?token=x")]
    [InlineData("/signin-steam?state=x")]
    public async Task Without_the_switch_login_pages_do_not_exist(string path)
    {
        using var response = await GetAsync(CreateClient(factory), path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("http://steamcommunity.com/openid/login")]
    [InlineData("https://steamcommunity.com/openid/login?x=1")]
    [InlineData("keine-adresse")]
    public void A_broken_endpoint_stops_the_start(string endpoint)
    {
        using var broken = factory.WithWebHostBuilder(b => b.UseSetting("SteamLogin:Endpoint", endpoint));

        var error = Assert.ThrowsAny<Exception>(() => broken.CreateClient());
        Assert.Contains("SteamLogin", error.ToString(), StringComparison.Ordinal);
    }
}
