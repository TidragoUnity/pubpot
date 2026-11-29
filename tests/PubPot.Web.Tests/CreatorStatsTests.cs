using System.Net;
using Npgsql;
using PubPot.Web.Creators;
using PubPot.Web.Games;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Zuschauerzahlen pro Spiel aus der Worker-Datenbank (Schritt 8.6, E-067): Rechte des Web-Benutzers, Rechnung,
/// „Deine Spiele“ in „Mein Bereich“ und die Creator-Vorschau im Admin-Bereich mit Beispiel-Einnahmen.
/// </summary>
[Collection("Database")]
public sealed class CreatorStatsTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);

    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Kim (Twitch-ID 123456789 wie im nachgebauten Twitch): 12 Proben Stardew Valley mit 10 bis 21 Zuschauern
    /// (eine Stunde, 2 Streams), 3 Proben Hades mit 40. Dazu Alex mit 30 Zuschauern Stardew Valley.
    /// </summary>
    private Task SeedAsync()
    {
        var samples = new List<Sample>();
        for (var i = 0; i < 12; i++)
        {
            samples.Add(new Sample(T0.AddMinutes(5 * i), "123456789", "kim_streamt", "490744", "Stardew Valley", 10 + i, i < 6 ? "s1" : "s2"));
            samples.Add(new Sample(T0.AddMinutes(5 * i), "555", "alex_spielt", "490744", "Stardew Valley", 30, "a1"));
        }

        for (var i = 0; i < 3; i++)
        {
            samples.Add(new Sample(T0.AddDays(1).AddMinutes(5 * i), "123456789", "kim_streamt", "1234", "Hades", 40, "s3"));
        }

        return factory.AddStreamSamplesAsync([.. samples]);
    }

    private async Task<string> PageTextAsync(string path, string? cookie) =>
        WebUtility.HtmlDecode(await GetHtmlAsync(_client, path, cookie: cookie));

    [Fact]
    public async Task Web_user_may_read_the_two_tables_but_nothing_else()
    {
        await using var connection = new NpgsqlConnection(factory.TwitchReaderConnectionString);
        await connection.OpenAsync(Ct);

        async Task<bool> AllowedAsync(string sql)
        {
            try
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await command.ExecuteNonQueryAsync(Ct);
                return true;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                return false;
            }
        }

        Assert.True(await AllowedAsync("SELECT count(*) FROM stream_samples JOIN snapshots ON snapshots.id = snapshot_id"));
        Assert.False(await AllowedAsync("DELETE FROM stream_samples"));
        Assert.False(await AllowedAsync("INSERT INTO snapshots (taken_at, stream_count, viewer_sum, pages, duration_ms, complete, filter) VALUES (now(), 0, 0, 0, 0, true, 'x')"));
        Assert.False(await AllowedAsync("SELECT count(*) FROM schema_migrations"));
        Assert.False(await AllowedAsync("CREATE TABLE fremd (id int)"));
    }

    [Fact]
    public async Task Numbers_per_game_follow_the_usual_definitions()
    {
        await SeedAsync();

        var (status, stats) = await factory.WithServiceAsync<CreatorStats, (StatsStatus, ChannelStats?)>(s => s.ForUserIdAsync("123456789", Ct));

        Assert.Equal(StatsStatus.Found, status);
        Assert.Equal("kim_streamt", stats!.Login);
        var stardew = stats.Games[0];
        Assert.Equal("Stardew Valley", stardew.GameName);
        Assert.Equal(2, stardew.Streams);
        Assert.Equal(1.0, stardew.HoursLive, 6);          // 12 Proben × 5 Minuten
        Assert.Equal(15.5, stardew.AverageViewers, 6);   // Mittel von 10 bis 21
        Assert.Equal(21, stardew.PeakViewers);
        Assert.Equal(15.5, stardew.ViewerHours, 6);      // 186 Zuschauer-Proben × 5/60
        Assert.Equal(T0.AddMinutes(55), stardew.LastSeen);
        var hades = stats.Games[1];
        Assert.Equal(("Hades", 0.25, 10.0), (hades.GameName, hades.HoursLive, hades.ViewerHours));
    }

    [Fact]
    public async Task My_area_shows_my_games_and_never_other_channels()
    {
        await SeedAsync();
        var jar = await factory.Twitch.LoginAsync(_client);

        var html = await PageTextAsync("/de/me", jar.Header);

        Assert.Contains("Deine Spiele", html, StringComparison.Ordinal);
        Assert.Contains("Wir haben dich 1,3 Stunden live gesehen, mit zusammen 26 Zuschauerstunden.", html, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\">Stardew Valley</th>", html, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\">Hades</th>", html, StringComparison.Ordinal);
        Assert.Contains("15,5", html, StringComparison.Ordinal);
        Assert.Contains("Noch keine. Der Pilot", html, StringComparison.Ordinal); // keine ausgedachten Einnahmen
        Assert.DoesNotContain("alex_spielt", html, StringComparison.Ordinal);
        Assert.DoesNotContain("€", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task My_area_without_streams_says_so()
    {
        var jar = await factory.Twitch.LoginAsync(_client);

        var html = await PageTextAsync("/en/me", jar.Header);

        Assert.Contains("We have not seen you live yet.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_worker_database_keeps_the_page_working()
    {
        using var broken = factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Twitch",
            new NpgsqlConnectionStringBuilder(factory.TwitchReaderConnectionString) { Password = "falsch" }.ConnectionString));
        var client = CreateClient(broken);
        var jar = await factory.Twitch.LoginAsync(client);

        using var response = await GetAsync(client, "/de/me", cookie: jar.Header);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("gerade nicht verfügbar", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_preview_needs_the_admin_login()
    {
        using var response = await GetAsync(_client, "/admin/creators?login=kim_streamt");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Admin_preview_lists_top_channels_and_computes_example_earnings_by_share()
    {
        await SeedAsync();
        await factory.WithServiceAsync<SteamImporter, SteamImportResult>(i => i.ImportAsync(413150, Ct)); // Twitch-Kategorie 490744, 13,99 €
        var admin = await LoginAsAdminAsync(_client);

        var overview = await PageTextAsync("/admin/creators", admin);
        Assert.Contains("href=\"/admin/creators?login=alex_spielt\"", overview, StringComparison.Ordinal);
        Assert.True(overview.IndexOf("alex_spielt", StringComparison.Ordinal) < overview.IndexOf("kim_streamt", StringComparison.Ordinal));

        var html = await PageTextAsync("/admin/creators?login=KIM_streamt", admin);
        Assert.Contains("twitch.tv/kim_streamt", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/catalog/413150\"", html, StringComparison.Ordinal);
        // Stardew Valley: Kim 15,5 von 45,5 Zuschauerstunden = 34,1 %. Pot 2.057,35 € (Beispiel) × 15,5 / 45,5 = 700,86 €.
        Assert.Contains("34,1 %", html, StringComparison.Ordinal);
        Assert.Contains("700,86 €", html, StringComparison.Ordinal);
        Assert.Contains("nicht im Katalog", html, StringComparison.Ordinal); // Hades
        Assert.Contains("Nicht bei PubPot angemeldet.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_preview_for_an_unknown_channel_says_so()
    {
        var admin = await LoginAsAdminAsync(_client);

        var html = await PageTextAsync("/admin/creators?login=gibt_es_nicht", admin);

        Assert.Contains("Zu „gibt_es_nicht“ gibt es keine Daten des Workers.", html, StringComparison.Ordinal);
        Assert.Contains("Noch keine Daten. Der Worker füllt sie", html, StringComparison.Ordinal);
    }
}
