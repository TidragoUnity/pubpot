using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using PubPot.Web.Creators;

namespace PubPot.Web.Games;

public sealed record TwitchCategory(string Id, string Name);

/// <summary>
/// Twitch-Kategorie zu einem Spiel (Schritt 8.4, E-065), damit Spiele und Zuschauerzahlen aus dem Worker
/// zusammenfinden (8.6). Nutzt die Login-App mit einem App-Token (client credentials, ohne Nutzer).
/// Ohne Zugangsdaten für den Login gibt es keine Suche, das Feld bleibt dann leer und lässt sich von Hand setzen.
/// </summary>
public sealed class TwitchCategories(HttpClient http, IOptions<TwitchLoginOptions> options, TwitchAppToken token)
{
    public bool IsEnabled => options.Value.IsEnabled;

    public Task<TwitchCategory?> FindByNameAsync(string name, CancellationToken ct) =>
        QueryAsync("name=" + Uri.EscapeDataString(name), ct);

    public Task<TwitchCategory?> FindByIdAsync(string id, CancellationToken ct) =>
        QueryAsync("id=" + Uri.EscapeDataString(id), ct);

    private async Task<TwitchCategory?> QueryAsync(string query, CancellationToken ct)
    {
        if (!IsEnabled)
        {
            return null;
        }

        // Ein abgelaufenes oder widerrufenes Token gibt 401: dann einmal mit neuem Token.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(options.Value.ApiBaseUrl), "games?" + query));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token.GetAsync(http, ct));
            request.Headers.Add("Client-Id", options.Value.ClientId);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                token.Invalidate();
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<GamesResponse>(ct);
            return body?.Data is [{ Id: { Length: > 0 } id, Name: { Length: > 0 } name }, ..] ? new TwitchCategory(id, name) : null;
        }

        return null;
    }

    private sealed record GamesResponse([property: JsonPropertyName("data")] List<GameDto>? Data);

    private sealed record GameDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name);
}

/// <summary>
/// App-Token von Twitch (client credentials), nur im Arbeitsspeicher und bis kurz vor Ablauf wiederverwendet.
/// Es gehört zu keiner Person und erlaubt nur öffentliche Abfragen wie Kategorien.
/// </summary>
public sealed class TwitchAppToken(IOptions<TwitchLoginOptions> options, TimeProvider time)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetAsync(HttpClient http, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && time.GetUtcNow() < _expiresAt)
            {
                return _token;
            }

            var twitch = options.Value;
            using var response = await http.PostAsync(twitch.Authority.TrimEnd('/') + "/token", new FormUrlEncodedContent(
            [
                new("client_id", twitch.ClientId),
                new("client_secret", twitch.ClientSecret),
                new("grant_type", "client_credentials"),
            ]), ct);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                ?? throw new HttpRequestException("Leere Antwort von Twitch.");
            _token = body.AccessToken ?? throw new HttpRequestException("Kein Token von Twitch.");
            // Eine Minute Puffer, damit das Token nicht mitten in einer Abfrage abläuft.
            _expiresAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(0, body.ExpiresIn - 60));
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate() => _token = null;

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
