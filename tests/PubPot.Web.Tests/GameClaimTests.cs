using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using PubPot.Web.Data;
using PubPot.Web.Developers;
using PubPot.Web.Monitoring;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Spiel nachweisen über die Support-Adresse aus dem Steam-Shop (Weg A, Schritt 13.3, E-088): Code anfordern,
/// eingeben, Limits, manipulierte Eingaben, Entfernen.
/// </summary>
[Collection("Database")]
public sealed partial class GameClaimTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const long Stardew = 413150;
    private const string SupportEmail = "support@stardew.example";

    private readonly DatabaseWebFactory _factory = factory;
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await _factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Mit Steam anmelden und ein Konto anlegen (die Adresse muss für den Nachweis nicht bestätigt sein).</summary>
    private async Task<CookieJar> DeveloperAsync(HttpClient? client = null, string steamId = FakeSteamLogin.SteamId)
    {
        client ??= _client;
        _factory.SteamLogin.UseAccount(steamId);
        var jar = await _factory.SteamLogin.LoginAsync(client);
        using (await PostFormAsync(client, "/de/dev?handler=Save",
            [new("Input.Name", "Robin Studio"), new("Input.Email", $"{steamId}@studio.example")], tokenSource: "/de/dev", cookie: jar.Header))
        {
        }

        return jar;
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, CookieJar jar, string game) =>
        PostFormAsync(client, "/de/dev/games?handler=Start", [new("GameInput", game)], tokenSource: "/de/dev/games", cookie: jar.Header);

    private Task<HttpResponseMessage> VerifyAsync(CookieJar jar, Guid claimId, string code) =>
        PostFormAsync(_client, "/de/dev/games?handler=Verify", [new("ClaimId", claimId.ToString()), new("Code", code)],
            tokenSource: "/de/dev/games", cookie: jar.Header);

    private async Task<(Guid ClaimId, string Code)> LatestCodeAsync()
    {
        var mail = await _factory.WithDbAsync(db => db.OutboxEmails.Where(m => m.To == SupportEmail).OrderByDescending(m => m.CreatedAt).FirstAsync(Ct));
        var claim = await _factory.WithDbAsync(db => db.DeveloperGameClaims.OrderByDescending(c => c.CreatedAt).FirstAsync(Ct));
        // In der Mail steht der Code als „1234 5678“, hier nur die Ziffern.
        return (claim.Id, CodeInMail().Match(mail.TextBody).Groups[1].Value.Replace(" ", "", StringComparison.Ordinal));
    }

    private static string Location(HttpResponseMessage response) => response.Headers.Location!.OriginalString;

    [Fact]
    public async Task A_code_to_the_support_address_proves_the_game()
    {
        var jar = await DeveloperAsync();

        using (var start = await StartAsync(_client, jar, "https://store.steampowered.com/app/413150/Stardew_Valley/"))
        {
            Assert.Equal("/de/dev/games?status=sent", Location(start));
        }

        // Die Mail geht an die Support-Adresse, zweisprachig, ohne Angaben zum Entwickler.
        var mail = await _factory.WithDbAsync(db => db.OutboxEmails.SingleAsync(m => m.To == SupportEmail, Ct));
        Assert.Equal("PubPot: Bestätigungscode für Stardew Valley / verification code for Stardew Valley", mail.Subject);
        Assert.Contains("Steam-App 413150", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Steam app 413150", mail.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Robin", mail.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeSteamLogin.SteamId, mail.TextBody, StringComparison.Ordinal);

        // Gespeichert: nur die gekürzte Adresse und ein Hash, das Spiel noch nicht im Katalog.
        var (claimId, code) = await LatestCodeAsync();
        var claim = await _factory.WithDbAsync(db => db.DeveloperGameClaims.SingleAsync(Ct));
        Assert.Equal("s•••@stardew.example", claim.SentTo);
        Assert.Equal(32, claim.CodeHash.Length);
        Assert.False(await _factory.WithDbAsync(db => db.SteamGames.AnyAsync(Ct)));

        var page = await GetHtmlAsync(_client, "/de/dev/games", cookie: jar.Header);
        Assert.Contains("Code für Stardew Valley", page, StringComparison.Ordinal);
        // Die gekürzte Adresse ist HTML-kodiert (•), im Browser steht sie lesbar da.
        Assert.Contains("Geschickt an s•••@stardew.example", WebUtility.HtmlDecode(page), StringComparison.Ordinal);

        // Mit Leerzeichen, wie in der Mail.
        using (var verify = await VerifyAsync(jar, claimId, $"{code[..4]} {code[4..]}"))
        {
            Assert.Equal("/de/dev/games?status=verified", Location(verify));
        }

        var owned = await _factory.WithDbAsync(db => db.DeveloperGames.SingleAsync(Ct));
        Assert.Equal(Stardew, owned.AppId);
        Assert.Equal(GameVerification.SupportEmail, owned.Method);
        Assert.True(await _factory.WithDbAsync(db => db.SteamGames.AnyAsync(g => g.AppId == Stardew, Ct)));
        Assert.NotNull((await _factory.WithDbAsync(db => db.DeveloperGameClaims.SingleAsync(Ct))).CompletedAt);

        page = await GetHtmlAsync(_client, "/de/dev/games", cookie: jar.Header);
        Assert.Contains("https://store.steampowered.com/app/413150/", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Code für Stardew Valley", page, StringComparison.Ordinal);
        Assert.Contains("Stardew Valley", await GetHtmlAsync(_client, "/de/dev", cookie: jar.Header), StringComparison.Ordinal);

        using var download = await GetAsync(_client, "/de/dev?handler=Download", cookie: jar.Header);
        using var json = JsonDocument.Parse(await download.Content.ReadAsStringAsync(Ct));
        Assert.Equal(Stardew, json.RootElement.GetProperty("account").GetProperty("games")[0].GetProperty("appId").GetInt64());

        // Der Code gilt nur einmal, ein zweiter Anlauf für dasselbe Spiel ist unnötig.
        using (var again = await VerifyAsync(jar, claimId, code))
        {
            Assert.Equal("/de/dev/games?status=gone", Location(again));
        }

        using (var startAgain = await StartAsync(_client, jar, "413150"))
        {
            Assert.Equal("/de/dev/games?status=already", Location(startAgain));
        }
    }

    [Fact]
    public async Task Five_inputs_then_the_code_is_locked()
    {
        var jar = await DeveloperAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (claimId, code) = await LatestCodeAsync();
        var wrong = code == "00000000" ? "11111111" : "00000000";
        foreach (var expected in new[] { "wrong", "wrong", "wrong", "wrong", "locked", "locked" })
        {
            using var verify = await VerifyAsync(jar, claimId, wrong);
            Assert.Equal($"/de/dev/games?status={expected}", Location(verify));
        }

        using (var right = await VerifyAsync(jar, claimId, code))
        {
            Assert.Equal("/de/dev/games?status=locked", Location(right));
        }

        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567")]
    [InlineData("123456789")]
    [InlineData("abcdefgh")]
    public async Task Malformed_codes_count_as_wrong(string input)
    {
        var jar = await DeveloperAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (claimId, _) = await LatestCodeAsync();
        using var verify = await VerifyAsync(jar, claimId, input);

        Assert.Equal("/de/dev/games?status=wrong", Location(verify));
        Assert.Equal(1, (await _factory.WithDbAsync(db => db.DeveloperGameClaims.SingleAsync(Ct))).Attempts);
    }

    [Fact]
    public async Task An_expired_code_proves_nothing()
    {
        var jar = await DeveloperAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (claimId, code) = await LatestCodeAsync();
        await _factory.WithDbAsync(db => db.DeveloperGameClaims
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

        using var verify = await VerifyAsync(jar, claimId, code);

        Assert.Equal("/de/dev/games?status=expired", Location(verify));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
    }

    /// <summary>Ein fremder Code nützt nichts: Er gehört zum Konto, das ihn angefordert hat.</summary>
    [Fact]
    public async Task Another_account_cannot_use_the_code()
    {
        var first = await DeveloperAsync();
        using (await StartAsync(_client, first, "413150"))
        {
        }

        var (claimId, code) = await LatestCodeAsync();
        var other = await DeveloperAsync(steamId: "76561199000000077");

        using var verify = await VerifyAsync(other, claimId, code);

        Assert.Equal("/de/dev/games?status=gone", Location(verify));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
    }

    [Theory]
    [InlineData("730", "noemail")]
    [InlineData("999", "notagame")]
    [InlineData("123456", "notfound")]
    public async Task Without_a_usable_support_address_no_mail_is_sent(string game, string status)
    {
        var jar = await DeveloperAsync();
        var mailsBefore = await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct));

        using var start = await StartAsync(_client, jar, game);

        Assert.Equal($"/de/dev/games?status={status}", Location(start));
        Assert.Equal(mailsBefore, await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(Ct)));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameClaims.AnyAsync(Ct)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Stardew Valley")]
    [InlineData("https://evil.example/app/413150")]
    [InlineData("-5")]
    public async Task Invalid_input_is_shown_again(string game)
    {
        var jar = await DeveloperAsync();

        using var start = await StartAsync(_client, jar, game);

        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        Assert.Contains("Bitte gib eine App-ID", await start.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(_factory.Steam.Requests);
    }

    [Fact]
    public async Task When_steam_is_down_nothing_is_stored()
    {
        var jar = await DeveloperAsync();
        _factory.Steam.StoreDown = true;

        using var start = await StartAsync(_client, jar, "413150");

        Assert.Equal("/de/dev/games?status=steam", Location(start));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameClaims.AnyAsync(Ct)));
    }

    /// <summary>Höchstens 3 Codes pro Spiel am Tag, auch über verschiedene Konten: Das Support-Postfach wird nicht geflutet.</summary>
    [Fact]
    public async Task Codes_per_game_are_limited_across_accounts()
    {
        foreach (var (steamId, expected) in new[]
        {
            ("76561199000000051", "sent"), ("76561199000000052", "sent"), ("76561199000000053", "sent"), ("76561199000000054", "limit"),
        })
        {
            var jar = await DeveloperAsync(steamId: steamId);
            using var start = await StartAsync(_client, jar, "413150");
            Assert.Equal($"/de/dev/games?status={expected}", Location(start));
        }

        Assert.Equal(3, await _factory.WithDbAsync(db => db.OutboxEmails.CountAsync(m => m.To == SupportEmail, Ct)));
    }

    [Fact]
    public async Task Codes_per_account_are_limited()
    {
        _factory.Steam.Apps[367520] = new FakeSteam.App("game", "Hollow Knight", IsFree: false, PriceCents: 1499,
            FakeSteam.Header(367520), FakeSteam.Screens(367520, 1), SupportEmail: "help@hollow.example");
        using var strict = _factory.WithWebHostBuilder(b => b.UseSetting("GameClaims:MaxCodesPerAccountPerDay", "2"));
        var client = CreateClient(strict);
        var jar = await DeveloperAsync(client);

        foreach (var (game, expected) in new[] { ("413150", "sent"), ("367520", "sent"), ("413150", "limit") })
        {
            using var start = await StartAsync(client, jar, game);
            Assert.Equal($"/de/dev/games?status={expected}", Location(start));
        }
    }

    /// <summary>Ein neuer Code ersetzt den alten: Nur der neueste gilt.</summary>
    [Fact]
    public async Task A_new_code_replaces_the_old_one()
    {
        var jar = await DeveloperAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (oldId, oldCode) = await LatestCodeAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        using var old = await VerifyAsync(jar, oldId, oldCode);
        Assert.Equal("/de/dev/games?status=expired", Location(old));
        var (newId, newCode) = await LatestCodeAsync();
        Assert.NotEqual(oldId, newId);
        using var current = await VerifyAsync(jar, newId, newCode);
        Assert.Equal("/de/dev/games?status=verified", Location(current));
    }

    [Fact]
    public async Task A_game_can_be_removed_and_deleting_the_account_removes_everything()
    {
        var jar = await DeveloperAsync();
        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (claimId, code) = await LatestCodeAsync();
        using (await VerifyAsync(jar, claimId, code))
        {
        }

        using (var remove = await PostFormAsync(_client, "/de/dev/games?handler=Remove", [new("AppId", "413150")],
            tokenSource: "/de/dev/games", cookie: jar.Header))
        {
            Assert.Equal("/de/dev/games?status=removed", Location(remove));
        }

        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
        Assert.True(await _factory.WithDbAsync(db => db.SteamGames.AnyAsync(Ct))); // im Katalog bleibt es

        using (await PostFormAsync(_client, "/de/dev?handler=Delete", [new("ConfirmDelete", "true")], tokenSource: "/de/dev", cookie: jar.Header))
        {
        }

        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameClaims.AnyAsync(Ct)));
    }

    [Fact]
    public async Task Without_login_or_account_the_page_leads_to_the_developer_area()
    {
        using (var anonymous = await GetAsync(_client, "/de/dev/games"))
        {
            Assert.Equal("/de/dev", Location(anonymous));
        }

        var jar = await _factory.SteamLogin.LoginAsync(_client);
        using (var noAccount = await GetAsync(_client, "/de/dev/games", cookie: jar.Header))
        {
            Assert.Equal("/de/dev", Location(noAccount));
        }

        using var post = await PostFormAsync(_client, "/de/dev/games?handler=Start", [new("GameInput", "413150")],
            tokenSource: "/de/dev", cookie: jar.Header);
        Assert.Equal("/de/dev", Location(post));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameClaims.AnyAsync(Ct)));
    }

    [Fact]
    public async Task Claims_are_counted_by_result()
    {
        using var claims = new MetricCollector<long>(
            _factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.developer.game_claims");
        var jar = await DeveloperAsync();

        using (await StartAsync(_client, jar, "730"))
        {
        }

        using (await StartAsync(_client, jar, "413150"))
        {
        }

        var (claimId, code) = await LatestCodeAsync();
        using (await VerifyAsync(jar, claimId, code == "00000000" ? "11111111" : "00000000"))
        {
        }

        using (await VerifyAsync(jar, claimId, code))
        {
        }

        Assert.Equal(["no_support_email", "sent", "wrong_code", "verified"],
            claims.GetMeasurementSnapshot().Select(m => (string?)m.Tags["result"]));
    }

    /// <summary>Weder Support-Adresse noch Code landen im Log.</summary>
    [Fact]
    public async Task Nothing_secret_ends_up_in_the_log()
    {
        var jar = await DeveloperAsync();
        _factory.Logs.Start();
        string code;
        try
        {
            using (await StartAsync(_client, jar, "413150"))
            {
            }

            (var claimId, code) = await LatestCodeAsync();
            using (await VerifyAsync(jar, claimId, code))
            {
            }
        }
        finally
        {
            _factory.Logs.Stop();
        }

        var log = string.Join("\n", _factory.Logs.Entries);
        Assert.Contains("über die Support-Adresse nachgewiesen", log, StringComparison.Ordinal);
        Assert.DoesNotContain(SupportEmail, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(code, log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("support@stardewvalley.net", "s•••@stardewvalley.net")]
    [InlineData("a@b.example", "a•••@b.example")]
    [InlineData("@kaputt.example", "•••")]
    [InlineData("ohne-at", "•••")]
    public void The_support_address_is_shortened(string email, string expected) =>
        Assert.Equal(expected, GameClaims.Mask(email));

    /// <summary>Der Code steht eingerückt als „1234 5678“ in der Mail.</summary>
    [GeneratedRegex(@"^    (\d{4} \d{4})$", RegexOptions.Multiline)]
    private static partial Regex CodeInMail();
}
