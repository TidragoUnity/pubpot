using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Developers;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Entwickler-Konto und Entwickler-Bereich (Schritt 13.2, E-087): anlegen, E-Mail-Adresse bestätigen, ändern,
/// herunterladen, löschen, Admin-Liste und Aufbewahrungsfrist.
/// </summary>
[Collection("Database")]
public sealed partial class DeveloperAccountTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string OtherSteamId = "76561199000000099";

    private readonly DatabaseWebFactory _factory = factory;
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await _factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<CookieJar> LoginAsync() => _factory.SteamLogin.LoginAsync(_client);

    private Task<HttpResponseMessage> SaveAsync(CookieJar jar, string name, string email, string culture = "de") =>
        PostFormAsync(_client, $"/{culture}/dev?handler=Save",
            [new("Input.Name", name), new("Input.Email", email)], tokenSource: $"/{culture}/dev", cookie: jar.Header);

    private Task<DeveloperAccount?> AccountAsync(string steamId = FakeSteamLogin.SteamId) =>
        _factory.WithDbAsync(db => db.DeveloperAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.SteamId == steamId, Ct));

    private async Task<string> LatestTokenAsync()
    {
        var mail = await _factory.WithDbAsync(db => db.OutboxEmails.OrderByDescending(m => m.CreatedAt).FirstAsync(Ct));
        return TokenInLink().Match(mail.TextBody).Groups[1].Value;
    }

    private async Task<HttpResponseMessage> ConfirmAsync(string token, string culture = "de") =>
        // Token fürs Formular von einer Seite, die immer ein Formular hat: Bei ungültigen Links zeigt die Seite keins.
        await PostFormAsync(_client, $"/{culture}/dev/confirm", [new("Token", token)], tokenSource: $"/{culture}/signup/developer");

    /// <summary>Konto anlegen und die Adresse bestätigen, wie ein Entwickler es tut.</summary>
    private async Task<CookieJar> CreateConfirmedAsync(string name = "Robin Studio", string email = "robin@studio.example")
    {
        var jar = await LoginAsync();
        using (await SaveAsync(jar, name, email))
        {
        }

        using (await ConfirmAsync(await LatestTokenAsync()))
        {
        }

        return jar;
    }

    [Fact]
    public async Task Without_an_account_the_page_offers_to_create_one()
    {
        var jar = await LoginAsync();

        var html = await GetHtmlAsync(_client, "/de/dev", cookie: jar.Header);

        Assert.Contains("Konto anlegen", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Input.Email\"", html, StringComparison.Ordinal);
        Assert.Contains("Angemeldet mit dem Steam-Konto " + FakeSteamLogin.SteamId, html, StringComparison.Ordinal);
        Assert.Null(await AccountAsync());
    }

    [Fact]
    public async Task Creating_an_account_stores_the_name_and_sends_a_confirmation_mail()
    {
        var jar = await LoginAsync();

        using var save = await SaveAsync(jar, "  Robin Studio ", " robin@studio.example ", culture: "en");

        Assert.Equal(HttpStatusCode.Redirect, save.StatusCode);
        Assert.Equal("/en/dev?status=mailsent", save.Headers.Location!.OriginalString);
        var account = Assert.IsType<DeveloperAccount>(await AccountAsync());
        Assert.Equal("Robin Studio", account.Name);
        Assert.Equal("en", account.Language);
        Assert.Null(account.Email); // erst nach dem Klick auf den Link
        Assert.Null(account.EmailConfirmedAt);

        var mail = await _factory.WithDbAsync(db => db.OutboxEmails.SingleAsync(Ct));
        Assert.Equal("robin@studio.example", mail.To);
        Assert.Equal("Please confirm your email address at PubPot", mail.Subject);
        Assert.Contains("http://localhost/en/dev/confirm?token=", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Hi Robin Studio,", mail.TextBody, StringComparison.Ordinal);

        var html = await GetHtmlAsync(_client, "/en/dev?status=mailsent", cookie: jar.Header);
        Assert.Contains("We sent an email to robin@studio.example.", html, StringComparison.Ordinal);
        Assert.Contains("is still waiting for your confirmation", html, StringComparison.Ordinal);
        Assert.Contains("value=\"robin@studio.example\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_link_needs_a_click_and_then_confirms_the_address_once()
    {
        var jar = await LoginAsync();
        using (await SaveAsync(jar, "Robin Studio", "robin@studio.example"))
        {
        }

        var token = await LatestTokenAsync();

        // Nur ansehen (wie ein Virenscanner, der Links vorab öffnet) bestätigt nichts.
        var prompt = await GetHtmlAsync(_client, $"/de/dev/confirm?token={token}");
        Assert.Contains("Adresse bestätigen", prompt, StringComparison.Ordinal);
        Assert.Null((await AccountAsync())!.Email);

        using var confirm = await ConfirmAsync(token);
        Assert.Equal("/de/dev/confirm?status=confirmed", confirm.Headers.Location!.OriginalString);
        var account = (await AccountAsync())!;
        Assert.Equal("robin@studio.example", account.Email);
        Assert.NotNull(account.EmailConfirmedAt);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.DeveloperEmailConfirmations.CountAsync(Ct)));

        using var again = await ConfirmAsync(token);
        Assert.Equal("/de/dev/confirm?status=invalid", again.Headers.Location!.OriginalString);

        var html = await GetHtmlAsync(_client, "/de/dev", cookie: jar.Header);
        Assert.Contains("Angemeldet als Robin Studio.", html, StringComparison.Ordinal);
        Assert.Contains("robin@studio.example (bestätigt am", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_or_broken_links_confirm_nothing()
    {
        var jar = await LoginAsync();
        using (await SaveAsync(jar, "Robin Studio", "robin@studio.example"))
        {
        }

        var token = await LatestTokenAsync();
        await _factory.WithDbAsync(db => db.DeveloperEmailConfirmations
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

        Assert.Contains("Dieser Link ist abgelaufen", await GetHtmlAsync(_client, $"/de/dev/confirm?token={token}"), StringComparison.Ordinal);
        using (var expired = await ConfirmAsync(token))
        {
            Assert.Equal("/de/dev/confirm?status=expired", expired.Headers.Location!.OriginalString);
        }

        Assert.Contains("Dieser Link ist ungültig", await GetHtmlAsync(_client, "/de/dev/confirm?token=kaputt"), StringComparison.Ordinal);
        Assert.Null((await AccountAsync())!.Email);
    }

    [Fact]
    public async Task A_new_name_applies_at_once_and_a_new_address_waits_for_its_link()
    {
        var jar = await CreateConfirmedAsync();
        var mailsBefore = await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct));

        using (var rename = await SaveAsync(jar, "Robin Games", "ROBIN@studio.example"))
        {
            Assert.Equal("/de/dev?status=saved", rename.Headers.Location!.OriginalString);
        }

        Assert.Equal("Robin Games", (await AccountAsync())!.Name);
        Assert.Equal(mailsBefore, await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct)));

        using (var change = await SaveAsync(jar, "Robin Games", "neu@studio.example"))
        {
            Assert.Equal("/de/dev?status=mailsent", change.Headers.Location!.OriginalString);
        }

        // Bis zum Klick gilt die alte Adresse.
        Assert.Equal("robin@studio.example", (await AccountAsync())!.Email);
        var html = await GetHtmlAsync(_client, "/de/dev", cookie: jar.Header);
        Assert.Contains("Die Adresse neu@studio.example wartet noch auf deine Bestätigung.", html, StringComparison.Ordinal);

        using (await ConfirmAsync(await LatestTokenAsync()))
        {
        }

        Assert.Equal("neu@studio.example", (await AccountAsync())!.Email);
    }

    [Fact]
    public async Task Going_back_to_the_confirmed_address_drops_the_waiting_change()
    {
        var jar = await CreateConfirmedAsync();
        using (await SaveAsync(jar, "Robin Studio", "neu@studio.example"))
        {
        }

        var waitingToken = await LatestTokenAsync();
        using (await SaveAsync(jar, "Robin Studio", "robin@studio.example"))
        {
        }

        Assert.Equal(0, await _factory.WithDbAsync(db => db.DeveloperEmailConfirmations.CountAsync(Ct)));
        using (var old = await ConfirmAsync(waitingToken))
        {
            Assert.Equal("/de/dev/confirm?status=invalid", old.Headers.Location!.OriginalString);
        }

        Assert.Equal("robin@studio.example", (await AccountAsync())!.Email);
    }

    [Fact]
    public async Task A_second_mail_right_away_is_not_sent()
    {
        using var strict = _factory.WithWebHostBuilder(b => b.UseSetting("Spam:MailCooldown", "00:10:00"));
        var client = CreateClient(strict);
        var jar = await _factory.SteamLogin.LoginAsync(client);

        foreach (var (email, expected) in new[] { ("a@studio.example", "mailsent"), ("b@studio.example", "cooldown") })
        {
            using var save = await PostFormAsync(client, "/de/dev?handler=Save",
                [new("Input.Name", "Robin"), new("Input.Email", email)], tokenSource: "/de/dev", cookie: jar.Header);
            Assert.Equal($"/de/dev?status={expected}", save.Headers.Location!.OriginalString);
        }

        var mail = await _factory.WithDbAsync(db => db.OutboxEmails.SingleAsync(Ct));
        Assert.Equal("a@studio.example", mail.To);
    }

    [Theory]
    [InlineData("", "robin@studio.example")]
    [InlineData("   ", "robin@studio.example")]
    [InlineData("Robin", "")]
    [InlineData("Robin", "keine-adresse")]
    [InlineData("Robin", "robin@localhost")]
    public async Task Invalid_input_is_shown_again_and_nothing_is_stored(string name, string email)
    {
        var jar = await LoginAsync();

        using var save = await SaveAsync(jar, name, email);

        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.Contains("field-error", await save.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Null(await AccountAsync());
        Assert.Equal(0, await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct)));
    }

    [Fact]
    public async Task Without_login_nothing_can_be_saved_or_downloaded()
    {
        using var save = await PostFormAsync(_client, "/de/dev?handler=Save",
            [new("Input.Name", "Robin"), new("Input.Email", "robin@studio.example")], tokenSource: "/de/signup/developer");
        Assert.Equal("/de/dev", save.Headers.Location!.OriginalString);

        using var download = await GetAsync(_client, "/de/dev?handler=Download");
        Assert.Equal("/de/dev", download.Headers.Location!.OriginalString);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.DeveloperAccounts.CountAsync(Ct)));
    }

    [Fact]
    public async Task Download_contains_everything_stored()
    {
        var jar = await CreateConfirmedAsync();
        using (await SaveAsync(jar, "Robin Studio", "neu@studio.example"))
        {
        }

        using var download = await GetAsync(_client, "/de/dev?handler=Download", cookie: jar.Header);

        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/json", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("no-store", download.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        using var json = JsonDocument.Parse(await download.Content.ReadAsStringAsync(Ct));
        var account = json.RootElement.GetProperty("account");
        Assert.Equal(FakeSteamLogin.SteamId, account.GetProperty("steamId").GetString());
        Assert.Equal("Robin Studio", account.GetProperty("name").GetString());
        Assert.Equal("robin@studio.example", account.GetProperty("email").GetString());
        Assert.Equal("neu@studio.example", account.GetProperty("pendingEmail").GetString());
    }

    [Fact]
    public async Task Deleting_needs_the_checkbox_and_then_removes_everything()
    {
        var jar = await CreateConfirmedAsync();
        using (await SaveAsync(jar, "Robin Studio", "neu@studio.example"))
        {
        }

        using (var unconfirmed = await PostFormAsync(_client, "/de/dev?handler=Delete", [], tokenSource: "/de/dev", cookie: jar.Header))
        {
            var html = await unconfirmed.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.OK, unconfirmed.StatusCode);
            Assert.Contains("Bitte bestätige das Löschen", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Bitte fülle", html, StringComparison.Ordinal); // keine Fehler am Formular „Angaben ändern“
            Assert.NotNull(await AccountAsync());
        }

        using var delete = await PostFormAsync(_client, "/de/dev?handler=Delete", [new("ConfirmDelete", "true")],
            tokenSource: "/de/dev", cookie: jar.Header);

        Assert.Equal("/de/dev?status=deleted", delete.Headers.Location!.OriginalString);
        jar.Update(delete);
        Assert.Null(jar.Get(DeveloperAuth.CookieName));
        Assert.Null(await AccountAsync());
        Assert.Equal(0, await _factory.WithDbAsync(db => db.DeveloperEmailConfirmations.CountAsync(Ct)));
        // Auch die Mails an beide Adressen sind weg, sie enthalten die Adressen.
        Assert.Equal(0, await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct)));
        Assert.Contains("Dein Konto ist gelöscht.", await GetHtmlAsync(_client, "/de/dev?status=deleted"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_steam_account_only_sees_its_own_data()
    {
        await CreateConfirmedAsync("Robin Studio", "robin@studio.example");
        _factory.SteamLogin.UseAccount(OtherSteamId);
        var other = await LoginAsync();

        var html = await GetHtmlAsync(_client, "/de/dev", cookie: other.Header);

        Assert.Contains("Konto anlegen", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Robin", html, StringComparison.Ordinal);
        Assert.DoesNotContain("robin@studio.example", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_sees_the_accounts()
    {
        await CreateConfirmedAsync("Robin Studio", "robin@studio.example");

        using (var anonymous = await GetAsync(_client, "/admin/developers"))
        {
            Assert.Equal("/admin/login", anonymous.Headers.Location!.AbsolutePath);
        }

        var html = await GetHtmlAsync(_client, "/admin/developers", cookie: await LoginAsAdminAsync(_client));
        Assert.Contains("Robin Studio", html, StringComparison.Ordinal);
        Assert.Contains("robin@studio.example", html, StringComparison.Ordinal);
        Assert.Contains("https://steamcommunity.com/profiles/" + FakeSteamLogin.SteamId, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retention_deletes_unconfirmed_and_inactive_accounts_and_warns_before()
    {
        var now = DateTimeOffset.UtcNow;
        await _factory.WithDbAsync(async db =>
        {
            db.DeveloperAccounts.AddRange(
                Account("76561199000000011", "Nie bestätigt, alt", null, now.AddDays(-31)),
                Account("76561199000000012", "Nie bestätigt, neu", null, now.AddDays(-5)),
                Account("76561199000000013", "Lange nicht da", "lange@studio.example", now.AddDays(-366)),
                Account("76561199000000014", "Gewarnt, Frist um", "gewarnt@studio.example", now.AddDays(-400), warnedAt: now.AddDays(-31)),
                Account("76561199000000015", "Aktiv", "aktiv@studio.example", now.AddDays(-10)));
            return await db.SaveChangesAsync(Ct);
        });

        var result = await _factory.WithServiceAsync<DeveloperRetention, DeveloperRetentionResult>(r => r.RunAsync(Ct));

        Assert.Equal(new DeveloperRetentionResult(Unconfirmed: 1, Warned: 1, Deleted: 1, ExpiredLinks: 0), result);
        var left = await _factory.WithDbAsync(db => db.DeveloperAccounts.OrderBy(a => a.SteamId).Select(a => a.Name).ToListAsync(Ct));
        Assert.Equal(["Nie bestätigt, neu", "Lange nicht da", "Aktiv"], left);

        var warning = await _factory.WithDbAsync(db => db.OutboxEmails.SingleAsync(Ct));
        Assert.Equal("lange@studio.example", warning.To);
        Assert.Equal("Dein Entwickler-Konto bei PubPot wird in 30 Tagen gelöscht", warning.Subject);
        Assert.Contains("http://localhost/de/dev", warning.TextBody, StringComparison.Ordinal);
        Assert.NotNull((await AccountAsync("76561199000000013"))!.RetentionWarningSentAt);
    }

    [Fact]
    public async Task Visiting_the_developer_area_ends_a_running_warning()
    {
        await CreateConfirmedAsync();
        await _factory.WithDbAsync(db => db.DeveloperAccounts.ExecuteUpdateAsync(s => s
            .SetProperty(a => a.LastActivityAt, DateTimeOffset.UtcNow.AddDays(-380))
            .SetProperty(a => a.RetentionWarningSentAt, DateTimeOffset.UtcNow.AddDays(-15)), Ct));
        var jar = await LoginAsync();

        using (await GetAsync(_client, "/de/dev", cookie: jar.Header))
        {
        }

        var account = (await AccountAsync())!;
        Assert.Null(account.RetentionWarningSentAt);
        Assert.True(DateTimeOffset.UtcNow - account.LastActivityAt < TimeSpan.FromMinutes(1));
    }

    /// <summary>Name, Adresse, Steam-ID und Token landen nie im Log (wie in Schritt 7.1).</summary>
    [Fact]
    public async Task Nothing_personal_ends_up_in_the_log()
    {
        _factory.Logs.Start();
        string token;
        try
        {
            var jar = await LoginAsync();
            using (await SaveAsync(jar, "Robin Studio", "robin@studio.example"))
            {
            }

            token = await LatestTokenAsync();
            using (await ConfirmAsync(token))
            {
            }
        }
        finally
        {
            _factory.Logs.Stop();
        }

        var log = string.Join("\n", _factory.Logs.Entries);
        Assert.Contains("Entwickler-Konto", log, StringComparison.Ordinal);
        foreach (var secret in new[] { "Robin", "robin@studio.example", FakeSteamLogin.SteamId, token })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static DeveloperAccount Account(string steamId, string name, string? email, DateTimeOffset lastActivity,
        DateTimeOffset? warnedAt = null) => new()
        {
            SteamId = steamId,
            Name = name,
            Email = email,
            EmailConfirmedAt = email is null ? null : lastActivity,
            Language = "de",
            CreatedAt = lastActivity,
            UpdatedAt = lastActivity,
            LastActivityAt = lastActivity,
            RetentionWarningSentAt = warnedAt,
        };

    [GeneratedRegex(@"token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenInLink();
}
