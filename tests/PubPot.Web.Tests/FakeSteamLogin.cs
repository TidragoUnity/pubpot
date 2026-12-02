using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Web;
using AspNet.Security.OpenId.Steam;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using PubPot.Web.Developers;

namespace PubPot.Web.Tests;

/// <summary>
/// Nachgebautes „Mit Steam anmelden“ (OpenID 2.0) für Tests (Schritt 13.1): baut die Antwort, mit der Steam den Browser
/// zurückschickt, und beantwortet die Rückfrage <c>check_authentication</c>. Die Tests rufen nie das echte Steam auf.
/// Jede Eigenschaft lässt sich pro Test verbiegen, um manipulierte oder kaputte Antworten zu prüfen.
/// </summary>
public sealed class FakeSteamLogin : HttpMessageHandler
{
    public const string Endpoint = "https://steamcommunity.test/openid/login";
    public const string SteamId = "76561199000000001";
    public const string Signature = "test-signatur";

    /// <summary>Alle Rückfragen <c>check_authentication</c>, die bei „Steam“ ankamen.</summary>
    public ConcurrentQueue<Dictionary<string, string>> Checks { get; } = new();

    // --- Was in der Antwort an den Browser steht (pro Test änderbar) ---
    public string ClaimedId { get; set; } = "";
    public string? Identity { get; set; }
    public string OpEndpoint { get; set; } = "";
    public string Signed { get; set; } = "";
    public TimeSpan ResponseAge { get; set; }

    // --- Was die Rückfrage check_authentication liefert ---
    public bool IsValid { get; set; }
    public HttpStatusCode CheckStatus { get; set; }

    public FakeSteamLogin() => Reset();

    public void Reset()
    {
        Checks.Clear();
        ClaimedId = "https://steamcommunity.com/openid/id/" + SteamId;
        Identity = null;
        OpEndpoint = Endpoint;
        Signed = "signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle";
        ResponseAge = TimeSpan.Zero;
        IsValid = true;
        CheckStatus = HttpStatusCode.OK;
    }

    /// <summary>Dieses Steam in eine Test-App einbauen: Schalter, Adresse und HTTP-Aufrufe.</summary>
    public void UseIn(IWebHostBuilder builder)
    {
        builder.UseSetting("SteamLogin:Enabled", "true");
        builder.UseSetting("SteamLogin:Endpoint", Endpoint);
        builder.UseSetting("SteamLogin:LoginsPerWindow", "100000");
        // Configure läuft vor dem PostConfigure des Handlers, der daraus den Backchannel baut.
        builder.ConfigureTestServices(services =>
            services.Configure<SteamAuthenticationOptions>(DeveloperAuth.SteamScheme, o => o.BackchannelHttpHandler = this));
    }

    /// <summary>Als anderes Steam-Konto auftreten (17 Ziffern).</summary>
    public void UseAccount(string steamId) => ClaimedId = "https://steamcommunity.com/openid/id/" + steamId;

    /// <summary>Kompletter Login wie im Browser. Gibt die Cookies zurück, mit dem Login-Cookie des Entwicklers darin.</summary>
    public async Task<CookieJar> LoginAsync(HttpClient client, string start = "/de/login/steam")
    {
        var jar = new CookieJar();
        using var challenge = await TestSupport.GetAsync(client, start);
        jar.Update(challenge);
        using var callback = await TestSupport.GetAsync(client, Callback(challenge.Headers.Location!), cookie: jar.Header);
        jar.Update(callback);
        return jar.Get(DeveloperAuth.CookieName) is null
            ? throw new InvalidOperationException("Login beim nachgebauten Steam fehlgeschlagen.")
            : jar;
    }

    /// <summary>
    /// Die Adresse, mit der Steam den Browser nach der Anmeldung zurückschickt: <c>return_to</c> aus der Anfrage
    /// (mit dem State darin) plus die signierten <c>openid.*</c>-Felder.
    /// </summary>
    public string Callback(Uri login, string mode = "id_res")
    {
        var request = HttpUtility.ParseQueryString(login.Query);
        var returnTo = request["openid.return_to"]!;
        var fields = new Dictionary<string, string?> { ["openid.ns"] = "http://specs.openid.net/auth/2.0", ["openid.mode"] = mode };
        if (mode == "id_res")
        {
            var nonce = (DateTimeOffset.UtcNow - ResponseAge).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "abc123";
            fields["openid.op_endpoint"] = OpEndpoint;
            fields["openid.claimed_id"] = ClaimedId;
            fields["openid.identity"] = Identity ?? ClaimedId;
            fields["openid.return_to"] = returnTo;
            fields["openid.response_nonce"] = nonce;
            fields["openid.assoc_handle"] = "1234567890";
            fields["openid.signed"] = Signed;
            fields["openid.sig"] = Signature;
        }

        var uri = new Uri(QueryHelpers.AddQueryString(returnTo, fields));
        return uri.PathAndQuery;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.GetLeftPart(UriPartial.Path) != Endpoint || request.Method != HttpMethod.Post)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.ElementAtOrDefault(1) ?? ""));
        Checks.Enqueue(form);

        if (CheckStatus != HttpStatusCode.OK)
        {
            return new HttpResponseMessage(CheckStatus);
        }

        // Wie Steam: gültig nur, wenn es eine Rückfrage ist und die Signatur passt.
        var valid = IsValid && form.GetValueOrDefault("openid.mode") == "check_authentication"
            && form.GetValueOrDefault("openid.sig") == Signature;
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"ns:http://specs.openid.net/auth/2.0\nis_valid:{(valid ? "true" : "false")}\n", Encoding.UTF8, "text/plain"),
        };
    }
}
