using System.Net;
using System.Text.RegularExpressions;
using PubPot.Web.Games;
using PubPot.Web.Pages.Admin.Catalog;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Reichweiten-Rechner (Schritt 11.3, E-078): Hochrechnung der Test-Creator auf eine Kampagnendauer, pro gemessener
/// Stunde des Workers, mit Kurve auf die Summe der ganzen Kampagne.
/// </summary>
[Collection("Database")]
public sealed partial class CampaignProjectionTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Page = "/admin/catalog/413150";

    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    private readonly HttpClient _client = CreateClient(factory);

    private string _admin = "";

    public async ValueTask InitializeAsync()
    {
        await factory.ResetAsync();
        _admin = await LoginAsAdminAsync(_client);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Stardew Valley: lang_dabei 240 Proben mit je 100 Zuschauern (2.000 Zuschauerstunden), kurz_da 12 Proben mit 10
    /// (10 Zuschauerstunden). Jede Probe ist eine eigene Runde: 252 Runden × 5 Minuten = 21 gemessene Stunden.
    /// Mit 21 Tagen (504 Stunden) also genau × 24: 48.000 und 240 Zuschauerstunden.
    /// </summary>
    private async Task SeedAsync(bool addCreators = true)
    {
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([413150], Ct)).Count);
        var samples = new List<Sample>();
        for (var i = 0; i < 240; i++)
        {
            var day = i < 120 ? 0 : 1;
            samples.Add(new Sample(T0.AddDays(day).AddMinutes(5 * (i % 120)), "777", "lang_dabei", "490744", "Stardew Valley", 100, $"l{day}"));
        }

        for (var i = 0; i < 12; i++)
        {
            samples.Add(new Sample(T0.AddDays(3).AddMinutes(5 * i), "888", "kurz_da", "490744", "Stardew Valley", 10, "k1"));
        }

        await factory.AddStreamSamplesAsync([.. samples]);
        if (!addCreators)
        {
            return;
        }

        foreach (var id in new[] { "777", "888" })
        {
            using var response = await PostFormAsync(_client, $"{Page}?handler=Add", [new("UserId", id)], tokenSource: Page, cookie: _admin);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }

    private async Task<string> ProjectionAsync(string query)
    {
        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, Page + query, cookie: _admin));
        var start = html.IndexOf("id=\"projection-heading\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "Keine Hochrechnung auf der Seite");
        var end = html.IndexOf("</table>", start, StringComparison.Ordinal);
        return Spaces().Replace(Tags().Replace(html[(start + 1)..end], " "), " ");
    }

    [Fact]
    public async Task Projects_viewer_hours_and_cost_per_100_viewer_hours()
    {
        await SeedAsync();

        var text = await ProjectionAsync("?days=21");

        Assert.Contains("Hochrechnung auf 21 Tage Schätzung", text, StringComparison.Ordinal);
        Assert.Contains("Grundlage: 21,0 Stunden mit Messung (252 Runden des Workers vom 26.11. bis 29.11.)", text, StringComparison.Ordinal);
        Assert.Contains("Erwartete Zuschauerstunden 48.240 von 2 Kanälen", text, StringComparison.Ordinal);
        Assert.Contains("Kosten pro 100 Zuschauerstunden 4,26 € bei 2.057,35 € Pot", text, StringComparison.Ordinal); // 2.057,35 € ÷ 482,4
        Assert.Contains("lang_dabei 48.000 2.047,11 €", text, StringComparison.Ordinal);
        Assert.Contains("kurz_da 240 10,24 €", text, StringComparison.Ordinal);
        Assert.DoesNotContain("mit Kurve", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Curve_counts_the_whole_campaign()
    {
        await SeedAsync();

        var text = await ProjectionAsync("?days=21&curve=A");

        // Kurve A auf 48.000: 375 + 500 + 330 + 46.400 × 20 % = 10.485. Auf 240: alles im Einstieg, 180.
        // In der Kampagne fällt der große Kanal fast ganz auf die Untergrenze, der kleine gewinnt deutlich mehr als in
        // den 3 Tagen der Messung (+16,6 %, PayoutCurveTests).
        Assert.Contains("Mit Kurve A (streng) gezählt 10.665 (22,1 % der Zuschauerstunden)", text, StringComparison.Ordinal);
        Assert.Contains("lang_dabei 48.000 10.485 2.047,11 € 2.022,63 € −1,2 %", text, StringComparison.Ordinal);
        Assert.Contains("kurz_da 240 180 10,24 € 34,72 € +239,1 %", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", 30)]
    [InlineData("?days=1", 1)]
    [InlineData("?days=365", 365)]
    [InlineData("?days=0", 30)]
    [InlineData("?days=366", 30)]
    [InlineData("?days=-5", 30)]
    [InlineData("?days=2,5", 30)]
    [InlineData("?days=abc", 30)]
    public async Task Duration_is_1_to_365_days(string query, int expected)
    {
        await SeedAsync();

        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, Page + query, cookie: _admin));

        Assert.Contains($"Hochrechnung auf {expected} {(expected == 1 ? "Tag" : "Tage")}", html, StringComparison.Ordinal);
        Assert.Equal(query is "" or "?days=1" or "?days=365" ? false : true, html.Contains("Keine gültige Kampagnendauer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_projection_without_test_creators()
    {
        await SeedAsync(addCreators: false);

        var html = await GetHtmlAsync(_client, Page, cookie: _admin);

        Assert.DoesNotContain("projection-heading", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Actions_and_links_keep_the_duration()
    {
        await SeedAsync();

        using var response = await PostFormAsync(_client, $"{Page}?handler=Remove", [new("UserId", "888"), new("days", "90")], tokenSource: Page, cookie: _admin);
        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, Page + "?days=90", cookie: _admin));

        Assert.Equal("/admin/catalog/413150?result=removed&days=90#test-creators", response.Headers.Location!.OriginalString);
        Assert.Contains("href=\"/admin/catalog/413150?range=30&days=90#success\"", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"hidden\" name=\"days\" value=\"90\" />", html, StringComparison.Ordinal);
        Assert.Contains("<input id=\"days\" name=\"days\" value=\"90\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("30", 30)]
    [InlineData(" 7 ", 7)]
    [InlineData("+7", null)]
    [InlineData("7.0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Parse_days(string? input, int? expected) => Assert.Equal(expected, GameModel.ParseDays(input));

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
