using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace PubPot.Web.Creators;

/// <summary>Kanal aus der Twitch-Schnittstelle: feste ID, Login-Name (für twitch.tv/…) und Anzeigename.</summary>
public sealed record TwitchUser(string Id, string Login, string DisplayName);

/// <summary>
/// Fragt nach dem Login einmal <c>GET /helix/users</c> mit dem Zugangs-Token des Nutzers ab (Schritt 8.1).
/// Das ID-Token von Twitch enthält nur den Anzeigenamen. Der Login-Name (kleingeschrieben, Teil der Kanal-Adresse)
/// kann davon abweichen, z. B. bei Namen in anderen Schriften. Das Token wird danach verworfen, nie gespeichert.
/// </summary>
public sealed class TwitchUserApi(HttpClient http, IOptions<TwitchLoginOptions> options)
{
    public async Task<TwitchUser?> GetCurrentUserAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(options.Value.ApiBaseUrl), "users"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("Client-Id", options.Value.ClientId);

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadFromJsonAsync<UsersResponse>(ct);
        return body?.Data is [{ } user] && !string.IsNullOrWhiteSpace(user.Id) && !string.IsNullOrWhiteSpace(user.Login)
            ? new TwitchUser(user.Id, user.Login, string.IsNullOrWhiteSpace(user.DisplayName) ? user.Login : user.DisplayName)
            : null;
    }

    private sealed record UsersResponse([property: JsonPropertyName("data")] List<UserDto>? Data);

    private sealed record UserDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("login")] string? Login,
        [property: JsonPropertyName("display_name")] string? DisplayName);
}
