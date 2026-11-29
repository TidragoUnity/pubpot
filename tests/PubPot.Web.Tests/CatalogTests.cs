using System.Net;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Games;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Katalog-Vorschau im Admin-Bereich (Schritt 8.5, E-066): Kacheln, Spieleseite, Beispiel-Platzhalter und die
/// Verbindung zu Entwickler-Anmeldungen über die Steam-App-ID.
/// </summary>
[Collection("Database")]
public sealed class CatalogTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task ImportAsync(params long[] appIds) =>
        factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync(appIds, Ct)).Count);

    private async Task<string> AdminPageAsync(string path)
    {
        var admin = await LoginAsAdminAsync(_client);
        return WebUtility.HtmlDecode(await GetHtmlAsync(_client, path, cookie: admin));
    }

    private async Task<Guid> DeveloperSignupAsync(long steamAppId, string studio = "Test Studio")
    {
        using var response = await PostFormAsync(_client, "/de/signup/developer",
        [
            new("Input.Name", "Dana Dev"),
            new("Input.Email", $"{studio.Replace(' ', '.')}@example.com"),
            new("Input.Studio", studio),
            new("Input.GameTitle", "Ein Spiel"),
            new("Input.SteamLink", $"https://store.steampowered.com/app/{steamAppId}/"),
            new("Input.Release", "released"),
            new("Input.HasDemo", "false"),
            new("Input.NextFestPilot", "false"),
            new("Input.HasPublisher", "false"),
            new("Input.Consent", "true"),
        ]);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return await factory.WithDbAsync(db => db.Signups.OfType<DeveloperSignup>().Where(d => d.Studio == studio).Select(d => d.Id).SingleAsync(Ct));
    }

    [Theory]
    [InlineData("/admin/catalog")]
    [InlineData("/admin/catalog/730")]
    public async Task Catalog_needs_the_admin_login(string path)
    {
        using var response = await GetAsync(_client, path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/login", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Tiles_show_image_price_genres_and_example_badges()
    {
        await ImportAsync(730, 413150);
        await DeveloperSignupAsync(413150);

        var html = await AdminPageAsync("/admin/catalog");

        Assert.Contains("href=\"/admin/catalog/730\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/catalog/413150\"", html, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(html, @"<img class=""catalog-card__image"" src=""/admin/games/images/"));
        Assert.Contains("kostenlos", html, StringComparison.Ordinal);
        Assert.Contains("13,99 €", html, StringComparison.Ordinal);
        Assert.Contains("Action, Kostenlos spielbar", html, StringComparison.Ordinal);
        Assert.Contains("Twitch: Counter-Strike 2", html, StringComparison.Ordinal);
        Assert.Contains("Test-Creator: 0", html, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(html, "Entwickler angemeldet"));
    }

    [Fact]
    public async Task Empty_catalog_points_to_the_import()
    {
        var html = await AdminPageAsync("/admin/catalog");

        Assert.Contains("Noch keine Spiele", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Game_page_shows_texts_screenshots_facts_and_the_example_pot()
    {
        await ImportAsync(413150);
        var signup = await DeveloperSignupAsync(413150, "Concerned Studio");

        var html = await AdminPageAsync("/admin/catalog/413150");

        Assert.Contains("Ein ausgedachtes Spiel \"zum Testen\".", html, StringComparison.Ordinal);
        Assert.Contains("A made-up game \"for testing\".", html, StringComparison.Ordinal);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(html, "alt=\"Screenshot \\d von Stardew Valley\""));
        Assert.Contains("12.345", html, StringComparison.Ordinal); // Bewertungen
        Assert.Contains("Stardew Valley (ID 490744)", html, StringComparison.Ordinal);
        Assert.Contains($"href=\"/admin/signups/{signup}\"", html, StringComparison.Ordinal);
        Assert.Contains("Concerned Studio: Ein Spiel", html, StringComparison.Ordinal);

        // 1.000 × 13,99 € = 13.990,00 €, ohne 19 % USt. und 30 % für Steam = 8.229,41 €, davon 25 % = 2.057,35 €
        Assert.Contains("13.990,00 €", html, StringComparison.Ordinal);
        Assert.Contains("8.229,41 €", html, StringComparison.Ordinal);
        Assert.Contains("2.057,35 €", html, StringComparison.Ordinal);
        Assert.Contains("stroke-dasharray=\"0 100\"", html, StringComparison.Ordinal); // noch keine Test-Creator
        Assert.DoesNotContain("style=", html, StringComparison.Ordinal); // CSP: keine Inline-Styles
    }

    [Fact]
    public async Task Free_game_explains_that_sales_create_no_pot()
    {
        await ImportAsync(730);

        var html = await AdminPageAsync("/admin/catalog/730");

        Assert.Contains("Kostenlos oder ohne Preis", html, StringComparison.Ordinal);
        Assert.Contains("noch kein Entwickler angemeldet", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_game_is_not_found()
    {
        var admin = await LoginAsAdminAsync(_client);

        using var response = await GetAsync(_client, "/admin/catalog/424242", cookie: admin);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Developer_signup_links_to_its_game_or_loads_it_from_steam()
    {
        var signup = await DeveloperSignupAsync(413150);
        var admin = await LoginAsAdminAsync(_client);

        var before = await GetHtmlAsync(_client, $"/admin/signups/{signup}", cookie: admin);
        Assert.Contains("Von Steam laden", before, StringComparison.Ordinal);

        using var load = await PostFormAsync(_client, $"/admin/signups/{signup}?handler=Steam", [],
            tokenSource: $"/admin/signups/{signup}", cookie: admin);
        Assert.Equal(HttpStatusCode.Redirect, load.StatusCode);
        Assert.EndsWith("steam=imported", load.Headers.Location!.OriginalString, StringComparison.Ordinal);

        var after = WebUtility.HtmlDecode(await GetHtmlAsync(_client, load.Headers.Location.OriginalString, cookie: admin));
        Assert.Contains("Spiel von Steam geladen.", after, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/catalog/413150\"", after, StringComparison.Ordinal);
        Assert.Contains("Stardew Valley im Katalog", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Loading_a_missing_game_shows_a_hint()
    {
        var signup = await DeveloperSignupAsync(123456);
        var admin = await LoginAsAdminAsync(_client);

        using var load = await PostFormAsync(_client, $"/admin/signups/{signup}?handler=Steam", [],
            tokenSource: $"/admin/signups/{signup}", cookie: admin);
        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, load.Headers.Location!.OriginalString, cookie: admin));

        Assert.Contains("Dieses Spiel gibt es bei Steam nicht", html, StringComparison.Ordinal);
    }
}

/// <summary>Beispielrechnungen, ohne Datenbank.</summary>
public sealed class PotExampleTests
{
    [Fact]
    public void Pot_is_a_quarter_of_the_net_revenue()
    {
        var pot = PotExample.For(1399)!;

        Assert.Equal(13990m, pot.GrossRevenue);
        Assert.Equal(8229.41m, pot.NetRevenue);
        Assert.Equal(2057.35m, pot.Pot);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void Free_or_unpriced_games_have_no_pot(int? cents) => Assert.Null(PotExample.For(cents));

    [Theory]
    [InlineData(12, 30, 40, "40 60")]
    [InlineData(0, 30, 0, "0 100")]
    [InlineData(45, 30, 100, "100 0")]
    [InlineData(1, 0, 0, "0 100")]
    public void Ring_shows_the_share_of_taken_slots(int taken, int slots, int percent, string dash)
    {
        var ring = new ParticipationExample(taken, slots);

        Assert.Equal(percent, ring.Percent);
        Assert.Equal(dash, ring.DashArray);
    }
}
