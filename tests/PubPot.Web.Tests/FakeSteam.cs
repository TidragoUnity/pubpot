using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PubPot.Web.Games;

namespace PubPot.Web.Tests;

/// <summary>
/// Nachgebauter Steam-Shop für Tests (Schritt 8.4): <c>appdetails</c> im echten Format, aber mit ausgedachten
/// Texten (keine Texte von Valve im öffentlichen Repo), dazu Bilder von <c>*.steamstatic.com</c> und ab Schritt 11.1
/// die aktuelle Spielerzahl (<c>GetNumberOfCurrentPlayers</c>) und die Zahl der Reviews.
/// Die Tests rufen nie das echte Steam auf.
/// </summary>
public sealed class FakeSteam : HttpMessageHandler
{
    public const string StoreApiUrl = "https://store.steam.test/api/appdetails";
    public const string ImageHost = "https://shared.akamai.steamstatic.com";
    public const string PlayersApiUrl = "https://api.steam.test/ISteamUserStats/GetNumberOfCurrentPlayers/v1/";

    /// <summary>Kleinstes gültiges JPEG-Gerüst: Für die App sind es nur Bytes mit Inhaltstyp.</summary>
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    public ConcurrentDictionary<long, App> Apps { get; } = new();

    /// <summary>Bilder mit abweichender Antwort (Status, Typ, Größe), sonst gibt es für jede Bild-Adresse ein JPEG.</summary>
    public ConcurrentDictionary<string, (HttpStatusCode Status, string Type, byte[] Data)> ImageOverrides { get; } = new();

    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>Aktuelle Spielerzahl pro App. Fehlt eine App, antwortet Steam wie bei unbekannten Spielen ohne Zahl.</summary>
    public ConcurrentDictionary<long, int> Players { get; } = new();

    /// <summary>Zahl der Reviews pro App. <c>null</c> = keine Reviews (Steam liefert dann ein leeres Array).</summary>
    public ConcurrentDictionary<long, int?> Reviews { get; } = new();

    public bool PlayersDown { get; set; }

    public bool StoreDown { get; set; }

    public bool ImagesDown { get; set; }

    public sealed record App(
        string Type,
        string Name,
        bool IsFree,
        int? PriceCents,
        string HeaderImage,
        IReadOnlyList<string> Screenshots,
        string? NameDe = null,
        string? SupportEmail = null);

    public FakeSteam() => Reset();

    public void Reset()
    {
        Apps.Clear();
        ImageOverrides.Clear();
        Requests.Clear();
        Players.Clear();
        Reviews.Clear();
        StoreDown = false;
        PlayersDown = false;
        ImagesDown = false;
        Apps[730] = new App("game", "Counter-Strike 2", IsFree: true, PriceCents: null, Header(730), Screens(730, 6));
        Apps[413150] = new App("game", "Stardew Valley", IsFree: false, PriceCents: 1399, Header(413150), Screens(413150, 3),
            SupportEmail: "support@stardew.example");
        Apps[999] = new App("dlc", "Ein Soundtrack", IsFree: false, PriceCents: 499, Header(999), Screens(999, 1));
    }

    public static string Header(long appId) => $"{ImageHost}/store_item_assets/steam/apps/{appId}/header.jpg?t=1";

    public static List<string> Screens(long appId, int count) =>
        [.. Enumerable.Range(0, count).Select(i => $"{ImageHost}/store_item_assets/steam/apps/{appId}/ss_{i}.600x338.jpg?t=1")];

    public void UseIn(IWebHostBuilder builder)
    {
        builder.UseSetting("Steam:StoreApiUrl", StoreApiUrl);
        builder.UseSetting("Steam:DelayBetweenApps", "00:00:00");
        builder.UseSetting("Steam:PlayersApiUrl", PlayersApiUrl);
        builder.UseSetting("SteamStats:DelayBetweenRequests", "00:00:00");
        builder.ConfigureTestServices(services =>
            services.AddHttpClient<SteamStoreClient>().ConfigurePrimaryHttpMessageHandler(() => new NonDisposing(this)));
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requests.Enqueue(url);
        if (url.StartsWith(StoreApiUrl, StringComparison.Ordinal))
        {
            return Task.FromResult(StoreDown ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : AppDetails(request.RequestUri));
        }

        if (url.StartsWith(PlayersApiUrl, StringComparison.Ordinal))
        {
            return Task.FromResult(PlayersDown ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : CurrentPlayers(request.RequestUri));
        }

        if (url.StartsWith(ImageHost + "/", StringComparison.Ordinal))
        {
            if (ImagesDown)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            var (status, type, data) = ImageOverrides.TryGetValue(url, out var custom) ? custom : (HttpStatusCode.OK, "image/jpeg", Jpeg);
            var content = new ByteArrayContent(data);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>Wie Steam: <c>{"response":{"player_count":…,"result":1}}</c>, für unbekannte Apps nur ein anderes Ergebnis.</summary>
    private HttpResponseMessage CurrentPlayers(Uri uri)
    {
        var id = long.Parse(HttpUtility.ParseQueryString(uri.Query)["appid"]!, CultureInfo.InvariantCulture);
        object body = Players.TryGetValue(id, out var players)
            ? new { response = new { player_count = players, result = 1 } }
            : new { response = new { result = 42 } };
        return Json(body);
    }

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
    };

    private HttpResponseMessage AppDetails(Uri uri)
    {
        var query = HttpUtility.ParseQueryString(uri.Query);
        var id = query["appids"]!;
        var german = query["l"] == "german";
        var appId = long.Parse(id, CultureInfo.InvariantCulture);
        var reviews = Reviews.TryGetValue(appId, out var custom) ? custom : 12345;
        if (query["filters"] == "recommendations")
        {
            // Mit Filter nur das Feld, ohne Reviews ein leeres Array statt eines Objekts (wie bei Steam).
            return Json(Apps.ContainsKey(appId)
                ? new Dictionary<string, object>
                {
                    [id] = reviews is { } total
                        ? new { success = true, data = (object)new { recommendations = new { total } } }
                        : new { success = true, data = (object)Array.Empty<object>() },
                }
                : new Dictionary<string, object> { [id] = new { success = false } });
        }

        object body = Apps.TryGetValue(long.Parse(id, CultureInfo.InvariantCulture), out var app)
            ? new Dictionary<string, object>
            {
                [id] = new
                {
                    success = true,
                    data = new
                    {
                        type = app.Type,
                        name = german ? app.NameDe ?? app.Name : app.Name,
                        steam_appid = long.Parse(id, CultureInfo.InvariantCulture),
                        is_free = app.IsFree,
                        // Wie bei Steam: HTML-Entities und gelegentlich Tags im Text.
                        short_description = german ? "Ein <b>ausgedachtes</b> Spiel &quot;zum Testen&quot;." : "A <b>made-up</b> game &quot;for testing&quot;.",
                        header_image = app.HeaderImage,
                        website = "https://game.example/",
                        developers = new[] { "Test Studio" },
                        publishers = new[] { "Test Publisher" },
                        price_overview = app.PriceCents is { } cents
                            ? new { currency = "EUR", initial = cents, final = cents, discount_percent = 0, final_formatted = "kaputt" }
                            : null,
                        genres = german
                            ? new[] { new { id = "1", description = "Action" }, new { id = "37", description = "Kostenlos spielbar" } }
                            : new[] { new { id = "1", description = "Action" }, new { id = "37", description = "Free To Play" } },
                        release_date = new { coming_soon = false, date = german ? "21. Aug. 2012" : "21 Aug, 2012" },
                        recommendations = new { total = reviews ?? 0 },
                        screenshots = app.Screenshots.Select((path, i) => new { id = i, path_thumbnail = path, path_full = path }),
                        // Wie bei Steam: ohne Adresse ein leerer Text.
                        support_info = new { url = "", email = app.SupportEmail ?? "" },
                    },
                },
            }
            : new Dictionary<string, object> { [id] = new { success = false } };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
    }

    private sealed class NonDisposing(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override void Dispose(bool disposing)
        {
        }
    }
}
