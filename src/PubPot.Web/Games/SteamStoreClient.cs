using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace PubPot.Web.Games;

/// <summary>Einstellungen für den Import von Steam (Abschnitt "Steam", Schritt 8.4, E-065).</summary>
public sealed class SteamOptions
{
    public const string SectionName = "Steam";

    /// <summary>Öffentliche Store-Schnittstelle von Steam. Ohne API-Schlüssel, aber mit Limit (etwa 200 Abfragen in 5 Minuten).</summary>
    public string StoreApiUrl { get; set; } = "https://store.steampowered.com/api/appdetails";

    /// <summary>Öffentliche Schnittstelle für die aktuelle Spielerzahl, ohne API-Schlüssel (Schritt 11.1, E-075).</summary>
    public string PlayersApiUrl { get; set; } = "https://api.steampowered.com/ISteamUserStats/GetNumberOfCurrentPlayers/v1/";

    /// <summary>Pause zwischen zwei Spielen beim Import mehrerer, damit wir das Limit von Steam nie erreichen.</summary>
    public TimeSpan DelayBetweenApps { get; set; } = TimeSpan.FromSeconds(1.5);

    public int MaxScreenshots { get; set; } = 4;

    /// <summary>Größere Bilder werden nicht übernommen (Titelbilder und Vorschaubilder haben meist unter 100 KB).</summary>
    public int MaxImageBytes { get; set; } = 2_000_000;
}

/// <summary>Angaben aus <c>appdetails</c> in einer Sprache.</summary>
public sealed record SteamAppDetails(
    string Type,
    string Name,
    string? ShortDescription,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    string? ReleaseDate,
    bool ComingSoon,
    bool IsFree,
    int? PriceCents,
    string? Currency,
    int? Recommendations,
    string? Website,
    string? HeaderImage,
    IReadOnlyList<string> Screenshots);

/// <summary>Typ, Name und Support-Adresse eines Spiels für den Nachweis (Schritt 13.3, E-088).</summary>
public sealed record SteamSupportInfo(string Type, string Name, string? Email);

public enum SteamLookup
{
    Found,
    NotFound,
    Failed,
}

public sealed record SteamImage(string ContentType, byte[] Data);

/// <summary>
/// Liest Spiele aus der Store-Schnittstelle von Steam und lädt ihre Bilder (Schritt 8.4, E-065).
/// Bilder nur von Steams eigenen Bild-Servern (<c>*.steamstatic.com</c>) über https: Die Adressen stehen in der
/// Antwort, und wir rufen nie eine beliebige Adresse auf, die uns jemand unterschiebt (SSRF).
/// </summary>
public sealed partial class SteamStoreClient(HttpClient http, IOptions<SteamOptions> options)
{
    private static readonly string[] ImageTypes = ["image/jpeg", "image/png", "image/webp"];

    public async Task<(SteamLookup Status, SteamAppDetails? Details)> GetAppAsync(long appId, string language, CancellationToken ct)
    {
        var id = appId.ToString(CultureInfo.InvariantCulture);
        var url = $"{options.Value.StoreApiUrl}?appids={id}&l={language}&cc=de";
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return (SteamLookup.Failed, null);
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        if (!json.RootElement.TryGetProperty(id, out var app)
            || !app.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True
            || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return (SteamLookup.NotFound, null);
        }

        var price = data.TryGetProperty("price_overview", out var p) && p.ValueKind == JsonValueKind.Object ? p : (JsonElement?)null;
        var release = data.TryGetProperty("release_date", out var r) && r.ValueKind == JsonValueKind.Object ? r : (JsonElement?)null;
        return (SteamLookup.Found, new SteamAppDetails(
            Type: Text(data, "type") ?? "",
            Name: Text(data, "name") ?? id,
            ShortDescription: Text(data, "short_description"),
            Genres: Descriptions(data, "genres"),
            Developers: Strings(data, "developers"),
            Publishers: Strings(data, "publishers"),
            ReleaseDate: release is { } rel ? Text(rel, "date") : null,
            ComingSoon: release is { } rel2 && rel2.TryGetProperty("coming_soon", out var soon) && soon.ValueKind == JsonValueKind.True,
            IsFree: data.TryGetProperty("is_free", out var free) && free.ValueKind == JsonValueKind.True,
            PriceCents: price is { } pr && pr.TryGetProperty("final", out var final) && final.TryGetInt32(out var cents) ? cents : null,
            Currency: price is { } pr2 ? Text(pr2, "currency") : null,
            Recommendations: data.TryGetProperty("recommendations", out var rec) && rec.ValueKind == JsonValueKind.Object
                && rec.TryGetProperty("total", out var total) && total.TryGetInt32(out var count) ? count : null,
            Website: Text(data, "website"),
            HeaderImage: Text(data, "header_image"),
            Screenshots: data.TryGetProperty("screenshots", out var shots) && shots.ValueKind == JsonValueKind.Array
                ? [.. shots.EnumerateArray().Select(s => Text(s, "path_thumbnail")).OfType<string>()]
                : []));
    }

    /// <summary>
    /// Typ, Name und Support-Adresse aus <c>appdetails</c> (Schritt 13.3). Die Adresse trägt der Entwickler selbst in
    /// Steamworks ein, sie steht öffentlich im Shop. Nur eine gültige Adresse wird zurückgegeben, sonst <c>null</c>.
    /// </summary>
    public async Task<(SteamLookup Status, SteamSupportInfo? Info)> GetSupportInfoAsync(long appId, CancellationToken ct)
    {
        var id = appId.ToString(CultureInfo.InvariantCulture);
        using var response = await http.GetAsync($"{options.Value.StoreApiUrl}?appids={id}&filters=basic,support_info&l=english", ct);
        if (!response.IsSuccessStatusCode)
        {
            return (SteamLookup.Failed, null);
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        if (json.RootElement.ValueKind != JsonValueKind.Object
            || !json.RootElement.TryGetProperty(id, out var app) || app.ValueKind != JsonValueKind.Object
            || !app.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True
            || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return (SteamLookup.NotFound, null);
        }

        var email = data.TryGetProperty("support_info", out var support) && support.ValueKind == JsonValueKind.Object
            ? Text(support, "email")
            : null;
        var valid = email is { Length: <= 254 } && new Forms.EmailAttribute().IsValid(email);
        return (SteamLookup.Found, new SteamSupportInfo(Text(data, "type") ?? "", Text(data, "name") ?? id, valid ? email : null));
    }

    /// <summary>
    /// Aktuelle Spielerzahl (Schritt 11.1). Steam antwortet mit <c>{"response":{"player_count":123,"result":1}}</c>,
    /// bei unbekannten Spielen ohne <c>player_count</c> und mit einem anderen <c>result</c>.
    /// </summary>
    public async Task<(SteamLookup Status, int? Value)> GetCurrentPlayersAsync(long appId, CancellationToken ct)
    {
        var url = $"{options.Value.PlayersApiUrl}?appid={appId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return (SteamLookup.Failed, null);
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        return json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("response", out var body) && body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty("result", out var result) && result.TryGetInt32(out var code) && code == 1
            && body.TryGetProperty("player_count", out var count) && count.TryGetInt32(out var players) && players >= 0
                ? (SteamLookup.Found, players)
                : (SteamLookup.NotFound, null);
    }

    /// <summary>
    /// Zahl der Nutzerbewertungen aus <c>appdetails</c>, nur das Feld <c>recommendations</c> (Schritt 11.1). Der eigene
    /// Reviews-Endpunkt von Steam leitet ohne Browser-Cookies auf die Startseite um (E-075). Ohne Bewertungen liefert
    /// Steam statt eines Objekts ein leeres Array.
    /// </summary>
    public async Task<(SteamLookup Status, int? Value)> GetReviewCountAsync(long appId, CancellationToken ct)
    {
        var id = appId.ToString(CultureInfo.InvariantCulture);
        using var response = await http.GetAsync($"{options.Value.StoreApiUrl}?appids={id}&filters=recommendations", ct);
        if (!response.IsSuccessStatusCode)
        {
            return (SteamLookup.Failed, null);
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        return json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty(id, out var app) && app.ValueKind == JsonValueKind.Object
            && app.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True
            && app.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("recommendations", out var rec) && rec.ValueKind == JsonValueKind.Object
            && rec.TryGetProperty("total", out var total) && total.TryGetInt32(out var count) && count >= 0
                ? (SteamLookup.Found, count)
                : (SteamLookup.NotFound, null);
    }

    /// <summary>Lädt ein Bild, nur von Steams Bild-Servern, nur als Bild und nur bis zur Größengrenze.</summary>
    public async Task<SteamImage?> DownloadImageAsync(string? url, CancellationToken ct)
    {
        if (!IsSteamImageUrl(url))
        {
            return null;
        }

        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        var type = response.Content.Headers.ContentType?.MediaType;
        var max = options.Value.MaxImageBytes;
        if (!response.IsSuccessStatusCode || type is null || !ImageTypes.Contains(type)
            || response.Content.Headers.ContentLength > max)
        {
            return null;
        }

        // Auch ohne Content-Length nie mehr als die Grenze lesen.
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > max)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length == 0 ? null : new SteamImage(type, buffer.ToArray());
    }

    public static bool IsSteamImageUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.Host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Text aus der Antwort: HTML-Entities aufgelöst, Tags entfernt, Leerzeichen bereinigt.</summary>
    private static string? Text(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = Whitespace().Replace(Tags().Replace(WebUtility.HtmlDecode(value.GetString() ?? ""), " "), " ").Trim();
        return text.Length == 0 ? null : text;
    }

    private static List<string> Strings(JsonElement element, string property) =>
        element.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!.Trim()).Where(v => v.Length > 0)]
            : [];

    private static List<string> Descriptions(JsonElement element, string property) =>
        element.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(v => Text(v, "description")).OfType<string>()]
            : [];

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
