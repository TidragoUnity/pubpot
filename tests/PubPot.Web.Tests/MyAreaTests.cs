using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Email;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// „Mein Bereich“ (Schritt 8.3, E-064): eigene Anmeldung sehen, ändern, herunterladen, löschen.
/// Gefunden wird nur die Anmeldung zum eigenen Twitch-Konto.
/// </summary>
[Collection("Database")]
public sealed partial class MyAreaTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Form = "/de/signup/creator";
    private const string MyArea = "/de/me";

    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private FakeTwitch Twitch => factory.Twitch;

    private static List<KeyValuePair<string, string>> FormFields(string email, string genres = "Roguelikes") =>
    [
        new("Input.Name", "Kim Streamt"),
        new("Input.Email", email),
        new("Input.Platforms", "YouTube"),
        new("Input.AudienceSize", "From25To49"),
        new("Input.Genres", genres),
        new("Input.Adult", "true"),
        new("Input.Consent", "true"),
        new("Input.Message", "Ich streame\nmeist abends."),
    ];

    /// <summary>Mit Twitch anmelden und das Formular abschicken. Gibt das Login-Cookie zurück.</summary>
    private async Task<string> SignUpWithTwitchAsync(string email = "kim.streamt@example.com", string genres = "Roguelikes")
    {
        var jar = await Twitch.LoginAsync(_client);
        using var response = await PostFormAsync(_client, Form, FormFields(email, genres), cookie: jar.Header);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return jar.Header!;
    }

    private async Task ConfirmLatestMailAsync()
    {
        await factory.WithServiceAsync<OutboxProcessor, int>(p => p.ProcessDueAsync(Ct));
        var token = TokenInLink().Match(factory.Mail.Sent[^1].TextBody).Groups[1].Value;
        using var confirm = await PostFormAsync(_client, "/de/signup/confirm", [new("Token", token)], tokenSource: Form);
        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
    }

    /// <summary>HTML der Seite, Entities wie <c>&amp;#xF6;</c> schon zurück in Zeichen übersetzt.</summary>
    private async Task<string> PageTextAsync(string path, string? cookie = null) =>
        WebUtility.HtmlDecode(await GetHtmlAsync(_client, path, cookie: cookie));

    private Task<List<CreatorSignup>> CreatorsAsync() =>
        factory.WithDbAsync(db => db.Signups.OfType<CreatorSignup>().AsNoTracking().ToListAsync(Ct));

    [Fact]
    public async Task Logged_in_without_signup_offers_to_sign_up()
    {
        var jar = await Twitch.LoginAsync(_client);

        var html = await PageTextAsync(MyArea, cookie: jar.Header);

        Assert.Contains("noch nicht als Creator angemeldet", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/de/signup/creator\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shows_own_signup_and_its_status()
    {
        var cookie = await SignUpWithTwitchAsync();

        var unconfirmed = await PageTextAsync(MyArea, cookie: cookie);
        Assert.Contains("Noch nicht bestätigt", unconfirmed, StringComparison.Ordinal);
        Assert.Contains("kim.streamt@example.com", unconfirmed, StringComparison.Ordinal);
        Assert.Contains("https://www.twitch.tv/kim_streamt", unconfirmed, StringComparison.Ordinal);
        Assert.Contains("Twitch, YouTube", unconfirmed, StringComparison.Ordinal);
        Assert.Contains("25–49", unconfirmed, StringComparison.Ordinal);

        await ConfirmLatestMailAsync();
        using var confirmed = await GetAsync(_client, MyArea, cookie: cookie);
        Assert.Contains("Bestätigt am", WebUtility.HtmlDecode(await confirmed.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.Contains("no-store", confirmed.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Nur das eigene Twitch-Konto zählt: Ein anderes Konto sieht nichts von fremden Anmeldungen.</summary>
    [Fact]
    public async Task Another_twitch_account_never_sees_a_foreign_signup()
    {
        await SignUpWithTwitchAsync("kim@example.com");

        Twitch.UseAccount("555", "alex_spielt", "AlexSpielt", "alex@example.com");
        var alex = await Twitch.LoginAsync(_client);
        var html = await PageTextAsync(MyArea, cookie: alex.Header);
        using var download = await GetAsync(_client, MyArea + "?handler=Download", cookie: alex.Header);
        var json = await download.Content.ReadAsStringAsync(Ct);

        Assert.Contains("noch nicht als Creator angemeldet", html, StringComparison.Ordinal);
        Assert.DoesNotContain("kim@example.com", html, StringComparison.Ordinal);
        Assert.DoesNotContain("kim@example.com", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_contains_the_stored_data_as_json_file()
    {
        var cookie = await SignUpWithTwitchAsync();

        using var response = await GetAsync(_client, MyArea + "?handler=Download", cookie: cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var signup = json.RootElement.GetProperty("signup");
        Assert.Equal("kim.streamt@example.com", signup.GetProperty("email").GetString());
        Assert.Equal("Ich streame\nmeist abends.", signup.GetProperty("message").GetString());
        Assert.Equal("123456789", signup.GetProperty("twitch").GetProperty("twitchId").GetString());
        Assert.Equal("kim_streamt", json.RootElement.GetProperty("twitchLogin").GetProperty("login").GetString());
        // Interne Angaben aus dem Admin-Bereich gehören nicht in den Download (E-064).
        Assert.False(signup.TryGetProperty("adminNote", out _));
    }

    [Fact]
    public async Task Download_and_delete_need_the_twitch_login()
    {
        await SignUpWithTwitchAsync();

        using var download = await GetAsync(_client, MyArea + "?handler=Download");
        Assert.Equal(HttpStatusCode.Redirect, download.StatusCode);

        // Token vom Formular: Ohne Login zeigt „Mein Bereich“ kein Formular.
        using var delete = await PostFormAsync(_client, MyArea + "?handler=Delete", [new("ConfirmDelete", "true")], tokenSource: Form);
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.Single(await CreatorsAsync());
    }

    [Fact]
    public async Task Delete_needs_the_checkbox()
    {
        var cookie = await SignUpWithTwitchAsync();

        using var response = await PostFormAsync(_client, MyArea + "?handler=Delete", [], tokenSource: MyArea, cookie: cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Bitte setz das Häkchen", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.Single(await CreatorsAsync());
    }

    [Fact]
    public async Task Delete_removes_signup_mails_and_login()
    {
        var cookie = await SignUpWithTwitchAsync();
        Assert.NotEmpty(await factory.WithDbAsync(db => db.OutboxEmails.ToListAsync(Ct)));

        using var response = await PostFormAsync(_client, MyArea + "?handler=Delete", [new("ConfirmDelete", "true")],
            tokenSource: MyArea, cookie: cookie);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/de/me?status=deleted", response.Headers.Location!.OriginalString);
        Assert.Null(new CookieJar().Update(response).Get(CreatorAuth.CookieName));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(CreatorAuth.CookieName + "=;", StringComparison.Ordinal));
        Assert.Empty(await CreatorsAsync());
        Assert.Empty(await factory.WithDbAsync(db => db.OutboxEmails.ToListAsync(Ct)));

        var html = await PageTextAsync(MyArea + "?status=deleted");
        Assert.Contains("Deine Anmeldung ist gelöscht", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Change_form_is_prefilled_from_the_stored_signup()
    {
        var cookie = await SignUpWithTwitchAsync(genres: "Cozy Games");

        var html = await PageTextAsync(Form, cookie: cookie);

        Assert.Contains("Du bist schon angemeldet.", html, StringComparison.Ordinal);
        Assert.Contains("value=\"Cozy Games\"", html, StringComparison.Ordinal);
        Assert.Matches(@"value=""YouTube"" id=""Platform-YouTube""[^>]*checked=""checked""", html);
        Assert.Matches(@"value=""From25To49""[^>]*checked=""checked""", html);
    }

    /// <summary>Neue E-Mail-Adresse über „Angaben ändern“: dieselbe Anmeldung, wirksam nach dem Klick in der Mail.</summary>
    [Fact]
    public async Task Changing_the_email_keeps_one_signup_and_waits_for_confirmation()
    {
        var cookie = await SignUpWithTwitchAsync("alt@example.com");
        await ConfirmLatestMailAsync();

        using (var change = await PostFormAsync(_client, Form, FormFields("neu@example.com", "Metroidvanias"), cookie: cookie))
        {
            Assert.Equal(HttpStatusCode.Redirect, change.StatusCode);
        }

        var pending = Assert.Single(await CreatorsAsync());
        Assert.Equal("alt@example.com", pending.Email);
        Assert.Contains("Du hast Änderungen abgeschickt", await PageTextAsync(MyArea, cookie: cookie), StringComparison.Ordinal);

        await ConfirmLatestMailAsync();
        Assert.Equal("neu@example.com", factory.Mail.Sent[^1].To);
        var changed = Assert.Single(await CreatorsAsync());
        Assert.Equal(pending.Id, changed.Id);
        Assert.Equal("neu@example.com", changed.Email);
        Assert.Equal("Metroidvanias", changed.Genres);
        Assert.Equal("123456789", changed.TwitchUserId);
    }

    /// <summary>Gehört die neue Adresse schon einer anderen Anmeldung, gewinnt diese, und der Nachweis wandert (E-063).</summary>
    [Fact]
    public async Task Email_of_another_signup_takes_over_instead_of_creating_a_duplicate()
    {
        using (var other = await PostFormAsync(_client, Form,
            [.. FormFields("andere@example.com"), new("Input.Channel", "ohne_login")]))
        {
            Assert.Equal(HttpStatusCode.Redirect, other.StatusCode);
        }

        var cookie = await SignUpWithTwitchAsync("kim@example.com");
        using (var change = await PostFormAsync(_client, Form, FormFields("andere@example.com"), cookie: cookie))
        {
            Assert.Equal(HttpStatusCode.Redirect, change.StatusCode);
        }

        var all = await CreatorsAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal("123456789", all.Single(s => s.Email == "andere@example.com").TwitchUserId);
        Assert.Null(all.Single(s => s.Email == "kim@example.com").TwitchUserId);
    }

    [GeneratedRegex(@"token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenInLink();
}
