using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PubPot.Web.Admin;
using PubPot.Web.Data;
using PubPot.Web.Games;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Erfolgsmessung auf der Spieleseite (Schritt 11.2, E-077): Spieler auf Steam und Zuschauer auf Twitch pro Stunde,
/// Reviews und eine Tabelle pro Tag. Die Zeiten hängen an der echten Uhr der Test-App, also relativ zu jetzt.
/// </summary>
[Collection("Database")]
public sealed partial class SuccessMetricsTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Page = "/admin/catalog/413150";

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    private readonly HttpClient _client = CreateClient(factory);

    private string _admin = "";

    /// <summary>Volle Stunde vor zwei Tagen: weit genug weg von „jetzt“ und von der Grenze nach 7 Tagen.</summary>
    private DateTimeOffset _h;

    public async ValueTask InitializeAsync()
    {
        await factory.ResetAsync();
        _admin = await LoginAsAdminAsync(_client);
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([413150], Ct)).Count);
        _h = HourlySeries.HourOf(factory.Services.GetRequiredService<TimeProvider>().GetUtcNow()).AddDays(-2);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task SeedAsync()
    {
        await factory.WithServiceAsync<AppDbContext, int>(async db =>
        {
            // Stunde H: 100 und 200 (Ø 150), H+1: 300, dann eine Lücke, H+5: 400. Dazu ein Wert vor 10 Tagen.
            db.SteamPlayerSamples.AddRange(
                new SteamPlayerSample { AppId = 413150, TakenAt = _h, Players = 100 },
                new SteamPlayerSample { AppId = 413150, TakenAt = _h.AddMinutes(15), Players = 200 },
                new SteamPlayerSample { AppId = 413150, TakenAt = _h.AddHours(1), Players = 300 },
                new SteamPlayerSample { AppId = 413150, TakenAt = _h.AddHours(5), Players = 400 },
                new SteamPlayerSample { AppId = 413150, TakenAt = _h.AddDays(-8), Players = 9_000 });
            var day = DateOnly.FromDateTime(_h.UtcDateTime);
            db.SteamReviewCounts.AddRange(
                new SteamReviewCount { AppId = 413150, Day = day.AddDays(-1), Total = 1_000 },
                new SteamReviewCount { AppId = 413150, Day = day, Total = 1_030 });
            return await db.SaveChangesAsync(Ct);
        });

        // Twitch in Stunde H: eine Runde mit 10 + 20 Zuschauern, eine Runde ohne Stream im Spiel (zählt 0).
        await factory.AddStreamSamplesAsync(
            new Sample(_h.AddMinutes(5), "1", "eins", "490744", "Stardew Valley", 10, "a"),
            new Sample(_h.AddMinutes(5), "2", "zwei", "490744", "Stardew Valley", 20, "b"),
            new Sample(_h.AddMinutes(10), "3", "drei", "21779", "Anderes Spiel", 500, "c"));

        // Eine unvollständige Runde zählt nicht, sonst fehlten Streams.
        await using var twitch = new NpgsqlConnection(factory.TwitchAdminConnectionString);
        await twitch.OpenAsync(Ct);
        await using var round = new NpgsqlCommand(
            """
            WITH s AS (INSERT INTO snapshots (taken_at, stream_count, viewer_sum, pages, duration_ms, complete, filter)
                       VALUES ($1, 1, 1000, 1, 100, false, 'test') RETURNING id)
            INSERT INTO stream_samples SELECT id, $1, 'x', '4', 'vier', '490744', 'Stardew Valley', 'de', 1000, $1 FROM s
            """, twitch);
        round.Parameters.AddWithValue(_h.AddMinutes(20));
        await round.ExecuteNonQueryAsync(Ct);
    }

    private async Task<string> PageAsync(string query = "") =>
        WebUtility.HtmlDecode(await GetHtmlAsync(_client, Page + query, cookie: _admin));

    private static string Section(string html)
    {
        var start = html.IndexOf("id=\"success\"", StringComparison.Ordinal);
        return html[start..html.IndexOf("id=\"test-creators\"", start, StringComparison.Ordinal)];
    }

    private static string Hour(DateTimeOffset hour)
    {
        var local = AdminText.InBerlin(hour);
        return $"{local.ToString("dd.MM.", German)}, {local:HH}–{local.AddHours(1):HH} Uhr";
    }

    [Fact]
    public async Task Players_and_viewers_per_hour_with_gaps()
    {
        await SeedAsync();

        var html = Section(await PageAsync());

        // Steam: drei Stunden, zwei Linienstücke (Lücke nach H+1).
        Assert.Contains("Spieler auf Steam</strong> <span class=\"admin-muted\">3 Stunden mit Daten, Ø 283 Spieler, höchster Wert 400.</span>", html, StringComparison.Ordinal);
        Assert.Contains($"<title>{Hour(_h)}: Ø 150 Spieler, Spitze 200</title>", html, StringComparison.Ordinal);
        var players = LinePath().Matches(html)[0].Groups[1].Value;
        Assert.Equal(2, players.Count(c => c == 'M'));
        Assert.Equal(1, players.Count(c => c == 'L'));

        // Twitch: Runden mit 30 und 0 Zuschauern in Stunde H, die unvollständige Runde fehlt.
        Assert.Contains("1 Stunde mit Daten, Ø 15 Zuschauer, höchster Wert 30.", html, StringComparison.Ordinal);
        Assert.Contains($"<title>{Hour(_h)}: Ø 15 Zuschauer, Spitze 30</title>", html, StringComparison.Ordinal);
        Assert.Contains("nach seinem Filter (test)", html, StringComparison.Ordinal);
        Assert.DoesNotContain("1.000", Regex.Replace(html, "Reviews.*", "", RegexOptions.Singleline), StringComparison.Ordinal);
        Assert.DoesNotContain("style=", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reviews_show_latest_value_and_growth()
    {
        await SeedAsync();
        var day = DateOnly.FromDateTime(_h.UtcDateTime);

        var html = Section(await PageAsync());

        Assert.Contains(
            $"1.030 am {day.ToString("dd.MM.", German)}, +30 seit {day.AddDays(-1).ToString("dd.MM.", German)}",
            Regex.Replace(html, @"\s+", " "), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Table_has_one_row_per_day()
    {
        await SeedAsync();

        var html = Section(await PageAsync());

        var day = DateOnly.FromDateTime(AdminText.InBerlin(_h).DateTime);
        var row = Regex.Match(html, $"<th scope=\"row\">{Regex.Escape(day.ToString("ddd dd.MM.", German))}</th>(.*?)</tr>", RegexOptions.Singleline);
        Assert.True(row.Success);
        var cells = Regex.Matches(row.Groups[1].Value, "<td>(.*?)</td>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("283", cells[0]); // Mittel der Stundenwerte 150, 300, 400
        Assert.Equal("400", cells[1]);
        Assert.Equal("15", cells[2]);
        Assert.Equal("30", cells[3]);
    }

    [Fact]
    public async Task Thirty_days_include_older_values_and_keep_pot_and_curve()
    {
        await SeedAsync();

        var week = Section(await PageAsync());
        var month = Section(await PageAsync("?range=30&pot=500&curve=A"));

        Assert.DoesNotContain("9.000", week, StringComparison.Ordinal);
        Assert.Contains("4 Stunden mit Daten", month, StringComparison.Ordinal);
        Assert.Contains("höchster Wert 9.000", month, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/catalog/413150?pot=500&curve=A#success\"", month, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/catalog/413150?range=30&pot=500&curve=A#success\" class=\"btn btn-small btn-primary\" aria-current=\"true\"", month, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", 7)]
    [InlineData("?range=30", 30)]
    [InlineData("?range=365", 7)]
    [InlineData("?range=abc", 7)]
    public async Task Only_7_or_30_days(string query, int days)
    {
        var html = Section(await PageAsync(query));

        Assert.Contains($"in den letzten {days} Tagen", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Actions_keep_the_range()
    {
        using var response = await PostFormAsync(_client, $"{Page}?handler=Remove", [new("UserId", "1"), new("range", "30")], tokenSource: Page, cookie: _admin);

        Assert.Equal("/admin/catalog/413150?result=removed&range=30#test-creators", response.Headers.Location!.OriginalString);
    }

    // --- ohne Datenbank ---

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.4, 1)]
    [InlineData(7, 10)]
    [InlineData(15, 20)]
    [InlineData(21, 25)]
    [InlineData(283, 500)]
    [InlineData(69_203, 100_000)]
    [InlineData(1_000, 1_000)]
    public void Axis_ends_at_a_round_number(double value, double expected) =>
        Assert.Equal(expected, TimeSeriesChart.NiceMax(value));

    [Fact]
    public void Chart_breaks_the_line_at_gaps_and_marks_each_day()
    {
        var from = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(7);
        HourValue[] hours = [new(from.AddHours(1), 10, 10), new(from.AddHours(2), 20, 25), new(from.AddHours(10), 5, 5)];

        var chart = TimeSeriesChart.For(hours, from, to, "Spieler", German);

        Assert.Equal(20, chart.Max);
        Assert.Matches(@"^M[\d.]+ [\d.]+ h0\.01 L[\d.]+ [\d.]+ M[\d.]+ [\d.]+ h0\.01$", chart.LinePath);
        Assert.DoesNotContain(",", chart.LinePath, StringComparison.Ordinal);
        Assert.Equal(3, chart.Areas.Count);
        Assert.Equal(7, chart.XTicks.Count); // Mitternacht in Berlin, 24.11. bis 30.11.
        Assert.Equal("24.11.", chart.XTicks[0].Label);
        Assert.Equal(["0", "10", "20"], chart.YTicks.Select(t => t.Label));
    }

    [Fact]
    public void Thirty_days_mark_every_fifth_day()
    {
        var from = new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

        var chart = TimeSeriesChart.For([], from, from.AddDays(30), "Spieler", German);

        Assert.Equal(["01.11.", "06.11.", "11.11.", "16.11.", "21.11.", "26.11."], chart.XTicks.Select(t => t.Label));
        Assert.Equal("Keine Daten im Zeitraum.", chart.Summary);
    }

    [GeneratedRegex("<path class=\"time-chart__line\" d=\"([^\"]*)\"")]
    private static partial Regex LinePath();
}
