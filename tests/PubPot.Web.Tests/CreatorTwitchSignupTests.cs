using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Email;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Creator-Anmeldung mit Twitch-Login (Schritt 8.2, E-063): Kanal aus dem Login statt aus dem Formular,
/// ein Twitch-Konto pro Anmeldung, Double-Opt-in bleibt, Kennzeichen im Admin-Bereich.
/// </summary>
[Collection("Database")]
public sealed partial class CreatorTwitchSignupTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Form = "/de/signup/creator";

    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private FakeTwitch Twitch => factory.Twitch;

    /// <summary>Ohne Kanal: Mit Twitch-Login kommt er aus dem Login, ohne Login fehlt er absichtlich.</summary>
    private static List<KeyValuePair<string, string>> FormFields(string email = "kim.streamt@example.com",
        params KeyValuePair<string, string>[] extra) =>
    [
        new("Input.Name", "Kim Streamt"),
        new("Input.Email", email),
        new("Input.Platforms", "YouTube"),
        new("Input.AudienceSize", "From25To49"),
        new("Input.Genres", "Roguelikes"),
        new("Input.Adult", "true"),
        new("Input.Consent", "true"),
        .. extra,
    ];

    private async Task<CreatorSignup> SubmitWithTwitchAsync(string email = "kim.streamt@example.com",
        params KeyValuePair<string, string>[] extra)
    {
        var jar = await Twitch.LoginAsync(_client, "/de/login/twitch?returnUrl=%2Fde%2Fsignup%2Fcreator");
        using var response = await PostFormAsync(_client, Form, FormFields(email, extra), cookie: jar.Header);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/de/signup/thanks", response.Headers.Location!.OriginalString);
        return await SignupAsync(email);
    }

    private Task<CreatorSignup> SignupAsync(string email) =>
        factory.WithDbAsync(db => db.Signups.OfType<CreatorSignup>().AsNoTracking()
            .SingleAsync(s => s.NormalizedEmail == email, Ct));

    private async Task ConfirmLatestMailAsync()
    {
        await factory.WithServiceAsync<OutboxProcessor, int>(p => p.ProcessDueAsync(Ct));
        var token = TokenInLink().Match(factory.Mail.Sent[^1].TextBody).Groups[1].Value;
        using var confirm = await PostFormAsync(_client, "/de/signup/confirm", [new("Token", token)], tokenSource: Form);
        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
    }

    [Fact]
    public async Task Without_login_the_form_offers_to_connect_twitch()
    {
        var html = await GetHtmlAsync(_client, Form);

        Assert.Contains("href=\"/de/login/twitch?returnUrl=%2Fde%2Fsignup%2Fcreator\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Input.Channel\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_login_the_form_is_prefilled_and_the_channel_is_locked()
    {
        var jar = await Twitch.LoginAsync(_client);

        var html = await GetHtmlAsync(_client, Form, cookie: jar.Header);

        Assert.Contains("Verbunden mit Twitch als KimStreamt.", html, StringComparison.Ordinal);
        Assert.Contains("twitch.tv/kim_streamt", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Input.Channel\"", html, StringComparison.Ordinal);
        Assert.Matches("value=\"KimStreamt\"", html);
        Assert.Matches("value=\"kim.streamt@example.com\"", html);
        Assert.Matches(@"value=""Twitch"" id=""Platform-Twitch""[^>]*checked=""checked""[^>]*disabled=""disabled""", html);
    }

    [Fact]
    public async Task Signup_with_twitch_stores_the_verified_channel_and_ignores_a_posted_channel()
    {
        var saved = await SubmitWithTwitchAsync(extra: new KeyValuePair<string, string>("Input.Channel", "fremder_kanal"));

        Assert.Equal("123456789", saved.TwitchUserId);
        Assert.Equal("kim_streamt", saved.TwitchLogin);
        Assert.NotNull(saved.TwitchVerifiedAt);
        Assert.Equal("https://www.twitch.tv/kim_streamt", saved.Channel);
        Assert.Equal(CreatorPlatforms.Twitch | CreatorPlatforms.YouTube, saved.Platforms);
        Assert.Null(saved.ConfirmedAt); // Double-Opt-in bleibt

        await ConfirmLatestMailAsync();
        Assert.NotNull((await SignupAsync("kim.streamt@example.com")).ConfirmedAt);
    }

    /// <summary>Den Nachweis gibt es nur über den Login. Felder im Formular können ihn nicht vortäuschen.</summary>
    [Fact]
    public async Task Without_login_no_verification_can_be_posted()
    {
        using var response = await PostFormAsync(_client, Form, FormFields(extra:
        [
            new("Input.Channel", "kim_streamt"),
            new("Input.TwitchUserId", "123456789"),
            new("TwitchUserId", "123456789"),
            new("Twitch.TwitchId", "123456789"),
        ]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var saved = await SignupAsync("kim.streamt@example.com");
        Assert.Null(saved.TwitchUserId);
        Assert.Equal("kim_streamt", saved.Channel);
    }

    /// <summary>
    /// Dasselbe Twitch-Konto mit neuer Adresse ändert die eigene Anmeldung, statt eine zweite anzulegen (E-064).
    /// Dass der Nachweis zu einer schon vorhandenen fremden Adresse wandert, prüft <see cref="MyAreaTests"/>.
    /// </summary>
    [Fact]
    public async Task Same_twitch_account_with_another_email_changes_its_own_signup()
    {
        var first = await SubmitWithTwitchAsync("alt@example.com");
        var changed = await SubmitWithTwitchAsync("neu@example.com");

        Assert.Equal(first.Id, changed.Id);
        Assert.Equal("123456789", changed.TwitchUserId);
        Assert.Single(await factory.WithDbAsync(db => db.Signups.ToListAsync(Ct)));
    }

    [Fact]
    public async Task Other_twitch_accounts_stay_separate()
    {
        await SubmitWithTwitchAsync("kim@example.com");
        Twitch.UseAccount("555", "alex_spielt", "AlexSpielt", "alex@example.com");
        await SubmitWithTwitchAsync("alex@example.com");

        Assert.Equal("123456789", (await SignupAsync("kim@example.com")).TwitchUserId);
        Assert.Equal("555", (await SignupAsync("alex@example.com")).TwitchUserId);
    }

    /// <summary>Bei bestätigten Anmeldungen gilt der Nachweis erst nach dem Klick in der Mail (wie jede Änderung, E-020).</summary>
    [Fact]
    public async Task For_confirmed_signups_the_verification_waits_for_the_confirmation_link()
    {
        using (var plain = await PostFormAsync(_client, Form, FormFields(extra: new KeyValuePair<string, string>("Input.Channel", "kim_streamt"))))
        {
            Assert.Equal(HttpStatusCode.Redirect, plain.StatusCode);
        }

        await ConfirmLatestMailAsync();
        var pending = await SubmitWithTwitchAsync();
        Assert.Null(pending.TwitchUserId);

        await ConfirmLatestMailAsync();
        var verified = await SignupAsync("kim.streamt@example.com");
        Assert.Equal("123456789", verified.TwitchUserId);
        Assert.Equal("https://www.twitch.tv/kim_streamt", verified.Channel);
    }

    /// <summary>Ohne Login neu abgeschickt: Der Kanal ist wieder nur eine Angabe, der Nachweis gilt nicht mehr.</summary>
    [Fact]
    public async Task Resubmitting_without_login_removes_the_verification()
    {
        await SubmitWithTwitchAsync();

        using var plain = await PostFormAsync(_client, Form, FormFields(extra: new KeyValuePair<string, string>("Input.Channel", "anderer_kanal")));
        Assert.Equal(HttpStatusCode.Redirect, plain.StatusCode);

        var saved = await SignupAsync("kim.streamt@example.com");
        Assert.Null(saved.TwitchUserId);
        Assert.Equal("anderer_kanal", saved.Channel);
    }

    [Fact]
    public async Task Admin_area_marks_verified_channels_in_list_detail_and_export()
    {
        var verified = await SubmitWithTwitchAsync();
        using (var plain = await PostFormAsync(_client, Form, FormFields("ohne@example.com", new KeyValuePair<string, string>("Input.Channel", "ohne_login"))))
        {
            Assert.Equal(HttpStatusCode.Redirect, plain.StatusCode);
        }

        var admin = await LoginAsAdminAsync(_client);
        var list = await GetHtmlAsync(_client, "/admin", cookie: admin);
        Assert.Equal(1, Regex.Count(list, "Twitch verifiziert"));

        var detail = await GetHtmlAsync(_client, $"/admin/signups/{verified.Id}", cookie: admin);
        Assert.Contains("href=\"https://www.twitch.tv/kim_streamt\"", detail, StringComparison.Ordinal);
        Assert.Contains("ID 123456789", detail, StringComparison.Ordinal);

        using var export = await PostFormAsync(_client, "/admin/export", [], tokenSource: "/admin", cookie: admin);
        var csv = Encoding.UTF8.GetString(await export.Content.ReadAsByteArrayAsync(Ct));
        Assert.Contains("Twitch verifiziert;Twitch-Login;Twitch-ID", csv, StringComparison.Ordinal);
        Assert.Contains(";ja;kim_streamt;123456789;", csv, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenInLink();
}
