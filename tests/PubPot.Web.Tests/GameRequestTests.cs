using System.Diagnostics.Metrics;
using System.Net;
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
/// Spiel nachweisen von Hand (Weg C, Schritt 13.4, E-089): Antrag mit Begründung, Hinweis an das Team, Annehmen,
/// Ablehnen und Entziehen im Admin-Bereich, Mails an den Entwickler.
/// </summary>
[Collection("Database")]
public sealed partial class GameRequestTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string TeamEmail = "team@pubpot.example";
    private const string DevEmail = "robin@studio.example";
    private const string Reason = "Ich bin Lead Developer bei Test Studio, siehe https://game.example/team";

    private readonly DatabaseWebFactory _factory = factory;
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await _factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Mit Steam anmelden, Konto anlegen und, falls gewünscht, die Adresse bestätigen.</summary>
    private async Task<CookieJar> DeveloperAsync(HttpClient? client = null, bool confirmed = true)
    {
        client ??= _client;
        var jar = await _factory.SteamLogin.LoginAsync(client);
        using (await PostFormAsync(client, "/de/dev?handler=Save", [new("Input.Name", "Robin Studio"), new("Input.Email", DevEmail)],
            tokenSource: "/de/dev", cookie: jar.Header))
        {
        }

        if (confirmed)
        {
            var mail = await _factory.WithDbAsync(db => db.OutboxEmails.OrderByDescending(m => m.CreatedAt).FirstAsync(m => m.To == DevEmail, Ct));
            var token = TokenInLink().Match(mail.TextBody).Groups[1].Value;
            using (await PostFormAsync(client, "/de/dev/confirm", [new("Token", token)], tokenSource: "/de/signup/developer"))
            {
            }
        }

        return jar;
    }

    private static Task<HttpResponseMessage> RequestAsync(HttpClient client, CookieJar jar, string game, string reason = Reason) =>
        PostFormAsync(client, "/de/dev/games?handler=Request", [new("RequestGame", game), new("Reason", reason)],
            tokenSource: "/de/dev/games", cookie: jar.Header);

    private async Task<HttpResponseMessage> AdminPostAsync(string handler, string query)
    {
        var admin = await LoginAsAdminAsync(_client);
        return await PostFormAsync(_client, $"/admin/developers?handler={handler}&{query}", [], tokenSource: "/admin/developers", cookie: admin);
    }

    private Task<DeveloperGameRequest> SingleRequestAsync() =>
        _factory.WithDbAsync(db => db.DeveloperGameRequests.AsNoTracking().SingleAsync(Ct));

    private Task<OutboxEmail> LatestMailToAsync(string to) =>
        _factory.WithDbAsync(db => db.OutboxEmails.AsNoTracking().OrderByDescending(m => m.CreatedAt).FirstAsync(m => m.To == to, Ct));

    private static string Location(HttpResponseMessage response) => response.Headers.Location!.OriginalString;

    [Fact]
    public async Task A_request_is_stored_and_the_team_is_told_without_personal_data()
    {
        using var app = _factory.WithWebHostBuilder(b => b.UseSetting("Notifications:Email", TeamEmail));
        var client = CreateClient(app);
        var jar = await DeveloperAsync(client);

        using (var request = await RequestAsync(client, jar, "730", "  " + Reason + "  "))
        {
            Assert.Equal("/de/dev/games?status=requested", Location(request));
        }

        var stored = await SingleRequestAsync();
        Assert.Equal(730, stored.AppId);
        Assert.Equal("Counter-Strike 2", stored.GameName);
        Assert.Equal(Reason, stored.Reason);
        Assert.Equal(GameRequestStatus.Pending, stored.Status);

        var team = await LatestMailToAsync(TeamEmail);
        Assert.Equal("PubPot: neuer Antrag auf Freigabe eines Spiels", team.Subject);
        Assert.Contains("Counter-Strike 2 (730)", team.TextBody, StringComparison.Ordinal);
        Assert.Contains("http://localhost/admin/developers", team.TextBody, StringComparison.Ordinal);
        foreach (var personal in new[] { "Robin", DevEmail, "Lead Developer", FakeSteamLogin.SteamId })
        {
            Assert.DoesNotContain(personal, team.TextBody, StringComparison.Ordinal);
        }

        var page = await GetHtmlAsync(client, "/de/dev/games", cookie: jar.Header);
        Assert.Contains("Counter-Strike 2: Antrag vom", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_needs_a_confirmed_address()
    {
        var jar = await DeveloperAsync(confirmed: false);

        Assert.Contains("brauchst du eine bestätigte E-Mail-Adresse", await GetHtmlAsync(_client, "/de/dev/games", cookie: jar.Header), StringComparison.Ordinal);
        using var request = await RequestAsync(_client, jar, "730");

        Assert.Equal("/de/dev/games?status=unconfirmed", Location(request));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameRequests.AnyAsync(Ct)));
    }

    [Theory]
    [InlineData("keine-id", Reason)]
    [InlineData("730", "")]
    [InlineData("730", "   ")]
    public async Task Invalid_requests_are_shown_again(string game, string reason)
    {
        var jar = await DeveloperAsync();

        using var request = await RequestAsync(_client, jar, game, reason);

        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        Assert.Contains("field-error", await request.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameRequests.AnyAsync(Ct)));
    }

    [Fact]
    public async Task A_too_long_reason_is_rejected()
    {
        var jar = await DeveloperAsync();

        using var request = await RequestAsync(_client, jar, "730", new string('x', AppDbContext.GameRequestReasonMaxLength + 1));

        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameRequests.AnyAsync(Ct)));
    }

    [Theory]
    [InlineData("999", "notagame")]
    [InlineData("123456", "notfound")]
    public async Task Only_real_games_can_be_requested(string game, string status)
    {
        var jar = await DeveloperAsync();

        using var request = await RequestAsync(_client, jar, game);

        Assert.Equal($"/de/dev/games?status={status}", Location(request));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGameRequests.AnyAsync(Ct)));
    }

    [Fact]
    public async Task Requests_are_limited()
    {
        for (var i = 0; i < GameRequests.MaxPendingPerAccount; i++)
        {
            _factory.Steam.Apps[5000 + i] = new FakeSteam.App("game", $"Spiel {i}", IsFree: true, PriceCents: null,
                FakeSteam.Header(5000 + i), FakeSteam.Screens(5000 + i, 1));
        }

        var jar = await DeveloperAsync();
        using (var first = await RequestAsync(_client, jar, "5000"))
        {
            Assert.Equal("/de/dev/games?status=requested", Location(first));
        }

        using (var twice = await RequestAsync(_client, jar, "5000"))
        {
            Assert.Equal("/de/dev/games?status=alreadyrequested", Location(twice));
        }

        for (var i = 1; i < GameRequests.MaxPendingPerAccount; i++)
        {
            using var more = await RequestAsync(_client, jar, (5000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("/de/dev/games?status=requested", Location(more));
        }

        using var tooMany = await RequestAsync(_client, jar, "730");
        Assert.Equal("/de/dev/games?status=toomany", Location(tooMany));
    }

    [Fact]
    public async Task Admin_sees_the_request_and_can_approve_it()
    {
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        using (var anonymous = await GetAsync(_client, "/admin/developers"))
        {
            Assert.Equal("/admin/login", anonymous.Headers.Location!.AbsolutePath);
        }

        var admin = await LoginAsAdminAsync(_client);
        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, "/admin/developers", cookie: admin));
        Assert.Contains(Reason, html, StringComparison.Ordinal);
        Assert.Contains("Robin Studio", html, StringComparison.Ordinal);
        Assert.Contains(DevEmail, html, StringComparison.Ordinal);

        var id = (await SingleRequestAsync()).Id;
        using (var approve = await AdminPostAsync("Approve", $"id={id}"))
        {
            Assert.Equal("/admin/developers?done=approved", Location(approve));
        }

        var request = await SingleRequestAsync();
        Assert.Equal(GameRequestStatus.Approved, request.Status);
        Assert.NotNull(request.DecidedAt);
        var owned = await _factory.WithDbAsync(db => db.DeveloperGames.SingleAsync(Ct));
        Assert.Equal(GameVerification.Manual, owned.Method);
        Assert.True(await _factory.WithDbAsync(db => db.SteamGames.AnyAsync(g => g.AppId == 730, Ct)));

        var mail = await LatestMailToAsync(DevEmail);
        Assert.Equal("Counter-Strike 2 ist jetzt mit deinem Konto bei PubPot verbunden", mail.Subject);
        Assert.Contains("http://localhost/de/dev/games", mail.TextBody, StringComparison.Ordinal);

        var page = await GetHtmlAsync(_client, "/de/dev/games", cookie: jar.Header);
        Assert.Contains("(freigegeben am", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Antrag vom", page, StringComparison.Ordinal);

        // Ein zweites Mal gibt es nichts zu entscheiden.
        using var again = await AdminPostAsync("Approve", $"id={id}");
        Assert.Equal("/admin/developers?done=missing", Location(again));
    }

    [Fact]
    public async Task Admin_can_reject_a_request()
    {
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        using var reject = await AdminPostAsync("Reject", $"id={(await SingleRequestAsync()).Id}");

        Assert.Equal("/admin/developers?done=rejected", Location(reject));
        Assert.Equal(GameRequestStatus.Rejected, (await SingleRequestAsync()).Status);
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
        Assert.Equal("Dein Antrag für Counter-Strike 2 bei PubPot", (await LatestMailToAsync(DevEmail)).Subject);
        Assert.False(await _factory.WithDbAsync(db => db.SteamGames.AnyAsync(Ct))); // nichts im Katalog
    }

    [Fact]
    public async Task When_steam_is_down_the_request_stays_open()
    {
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        _factory.Steam.StoreDown = true;
        using var approve = await AdminPostAsync("Approve", $"id={(await SingleRequestAsync()).Id}");

        Assert.Equal("/admin/developers?done=steam", Location(approve));
        Assert.Equal(GameRequestStatus.Pending, (await SingleRequestAsync()).Status);
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
    }

    [Fact]
    public async Task Admin_can_revoke_any_game()
    {
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        using (await AdminPostAsync("Approve", $"id={(await SingleRequestAsync()).Id}"))
        {
        }

        var owned = await _factory.WithDbAsync(db => db.DeveloperGames.SingleAsync(Ct));
        using var revoke = await AdminPostAsync("Revoke", $"accountId={owned.AccountId}&appId=730");

        Assert.Equal("/admin/developers?done=revoked", Location(revoke));
        Assert.False(await _factory.WithDbAsync(db => db.DeveloperGames.AnyAsync(Ct)));
        Assert.Equal("Counter-Strike 2 ist nicht mehr mit deinem Konto bei PubPot verbunden", (await LatestMailToAsync(DevEmail)).Subject);

        using var again = await AdminPostAsync("Revoke", $"accountId={owned.AccountId}&appId=730");
        Assert.Equal("/admin/developers?done=missing", Location(again));
    }

    [Fact]
    public async Task Decided_requests_are_deleted_after_30_days()
    {
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        using (await RequestAsync(_client, jar, "413150"))
        {
        }

        await _factory.WithDbAsync(db => db.DeveloperGameRequests.Where(r => r.AppId == 730).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Status, GameRequestStatus.Rejected)
            .SetProperty(r => r.DecidedAt, DateTimeOffset.UtcNow.AddDays(-31)), Ct));

        await _factory.WithServiceAsync<DeveloperRetention, DeveloperRetentionResult>(r => r.RunAsync(Ct));

        Assert.Equal(413150, (await SingleRequestAsync()).AppId);
    }

    [Fact]
    public async Task Requests_and_decisions_are_counted()
    {
        using var claims = new MetricCollector<long>(
            _factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.developer.game_claims");
        var jar = await DeveloperAsync();
        using (await RequestAsync(_client, jar, "730"))
        {
        }

        using (await AdminPostAsync("Reject", $"id={(await SingleRequestAsync()).Id}"))
        {
        }

        Assert.Equal(["requested", "rejected"], claims.GetMeasurementSnapshot().Select(m => (string?)m.Tags["result"]));
    }

    /// <summary>Begründung, Name und Adresse landen nie im Log.</summary>
    [Fact]
    public async Task Nothing_personal_ends_up_in_the_log()
    {
        var jar = await DeveloperAsync();
        _factory.Logs.Start();
        try
        {
            using (await RequestAsync(_client, jar, "730"))
            {
            }

            using (await AdminPostAsync("Approve", $"id={(await SingleRequestAsync()).Id}"))
            {
            }
        }
        finally
        {
            _factory.Logs.Stop();
        }

        var log = string.Join("\n", _factory.Logs.Entries);
        Assert.Contains("Antrag für Spiel 730 angenommen", log, StringComparison.Ordinal);
        foreach (var personal in new[] { "Lead Developer", "Robin", DevEmail })
        {
            Assert.DoesNotContain(personal, log, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenInLink();
}
