using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using PubPot.Web.Data;
using PubPot.Web.Games;
using PubPot.Web.Monitoring;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Spiele von Steam laden (Schritt 8.4, E-065): Import gegen einen nachgebauten Steam-Shop, Bilder nur von Steam,
/// Twitch-Kategorie, Admin-Seite, Bild-Adresse nur für Admins und der Befehl <c>import-steam</c>.
/// </summary>
[Collection("Database")]
public sealed class SteamImportTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Page = "/admin/games";

    private readonly HttpClient _client = CreateClient(factory);

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private FakeSteam Steam => factory.Steam;

    private Task<SteamImportResult> ImportAsync(long appId) =>
        factory.WithServiceAsync<SteamImporter, SteamImportResult>(i => i.ImportAsync(appId, Ct));

    private Task<SteamGame?> GameAsync(long appId) =>
        factory.WithDbAsync(db => db.SteamGames.Include(g => g.Images).AsNoTracking().SingleOrDefaultAsync(g => g.AppId == appId, Ct));

    [Fact]
    public async Task Import_stores_texts_in_both_languages_images_and_twitch_category()
    {
        Assert.Equal(SteamImportResult.Imported, await ImportAsync(730));

        var game = (await GameAsync(730))!;
        Assert.Equal("Counter-Strike 2", game.Name);
        Assert.Equal("Ein ausgedachtes Spiel \"zum Testen\".", game.ShortDescriptionDe); // Tags weg, Entities aufgelöst
        Assert.Equal("A made-up game \"for testing\".", game.ShortDescriptionEn);
        Assert.Equal("Action, Kostenlos spielbar", game.GenresDe);
        Assert.Equal("Action, Free To Play", game.GenresEn);
        Assert.Equal("Test Studio", game.Developers);
        Assert.Equal("21. Aug. 2012", game.ReleaseDate);
        Assert.True(game.IsFree);
        Assert.Null(game.PriceCents);
        Assert.Equal(12345, game.Recommendations);
        Assert.Equal("32399", game.TwitchCategoryId);
        Assert.Equal("Counter-Strike 2", game.TwitchCategoryName);

        // Titelbild und höchstens 4 der 6 Screenshots, in Reihenfolge.
        Assert.Single(game.Images, i => i.Kind == SteamImageKind.Header);
        Assert.Equal([0, 1, 2, 3], game.Images.Where(i => i.Kind == SteamImageKind.Screenshot).Select(i => i.Position).Order());
        Assert.All(game.Images, i => Assert.Equal(FakeSteam.Jpeg, i.Data));
    }

    [Fact]
    public async Task Paid_game_gets_its_price_from_the_cents_not_the_broken_formatted_text()
    {
        await ImportAsync(413150);

        var game = (await GameAsync(413150))!;
        Assert.Equal(1399, game.PriceCents);
        Assert.Equal("EUR", game.Currency);
        Assert.Equal("13,99 €", SteamImporter.FormatPrice(game.PriceCents, game.Currency, CultureInfo.GetCultureInfo("de")));
    }

    [Fact]
    public async Task Reimport_updates_replaces_images_and_keeps_a_manual_twitch_category()
    {
        await ImportAsync(730);
        await factory.WithDbAsync(db => db.SteamGames.Where(g => g.AppId == 730)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.TwitchCategoryId, "111").SetProperty(g => g.TwitchCategoryName, "Von Hand"), Ct));
        Steam.Apps[730] = Steam.Apps[730] with { Name = "Counter-Strike 2 (neu)", Screenshots = FakeSteam.Screens(730, 2) };

        Assert.Equal(SteamImportResult.Updated, await ImportAsync(730));

        var game = (await GameAsync(730))!;
        Assert.Equal("Counter-Strike 2 (neu)", game.Name);
        Assert.Equal(3, game.Images.Count);
        Assert.Equal("111", game.TwitchCategoryId);
    }

    [Fact]
    public async Task Reimport_without_reachable_images_keeps_the_old_ones()
    {
        await ImportAsync(730);
        Steam.ImagesDown = true;

        Assert.Equal(SteamImportResult.Updated, await ImportAsync(730));
        Assert.Equal(5, (await GameAsync(730))!.Images.Count);
    }

    [Theory]
    [InlineData(123456, SteamImportResult.NotFound)]
    [InlineData(999, SteamImportResult.NotAGame)]
    public async Task Unknown_ids_and_non_games_are_not_stored(long appId, SteamImportResult expected)
    {
        Assert.Equal(expected, await ImportAsync(appId));
        Assert.Null(await GameAsync(appId));
    }

    [Fact]
    public async Task Steam_down_fails_without_saving_and_is_counted()
    {
        using var imports = new MetricCollector<long>(
            factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.steam.imports");
        Steam.StoreDown = true;

        Assert.Equal(SteamImportResult.Failed, await ImportAsync(730));
        Assert.Null(await GameAsync(730));
        Assert.Equal("failed", Assert.Single(imports.GetMeasurementSnapshot()).Tags["result"]);
    }

    /// <summary>Bild-Adressen stehen in der Antwort. Wir laden nur https von *.steamstatic.com (Schutz vor SSRF).</summary>
    [Theory]
    [InlineData("https://evil.example/header.jpg")]
    [InlineData("http://shared.akamai.steamstatic.com/header.jpg")]
    [InlineData("https://shared.akamai.steamstatic.com.evil.example/header.jpg")]
    [InlineData("https://shared.akamai.steamstatic.com:8443/header.jpg")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    public async Task Images_from_other_hosts_are_never_requested(string url)
    {
        Steam.Apps[730] = Steam.Apps[730] with { HeaderImage = url, Screenshots = [url] };

        Assert.Equal(SteamImportResult.Imported, await ImportAsync(730));

        Assert.Empty((await GameAsync(730))!.Images);
        Assert.DoesNotContain(Steam.Requests, r => r.StartsWith(url, StringComparison.Ordinal));
        Assert.False(SteamStoreClient.IsSteamImageUrl(url));
    }

    [Fact]
    public async Task Too_large_or_non_image_answers_are_skipped()
    {
        var shots = FakeSteam.Screens(730, 6);
        Steam.ImageOverrides[FakeSteam.Header(730)] = (HttpStatusCode.OK, "image/jpeg", new byte[2_000_001]);
        Steam.ImageOverrides[shots[0]] = (HttpStatusCode.OK, "text/html", "<html>"u8.ToArray());
        Steam.ImageOverrides[shots[1]] = (HttpStatusCode.NotFound, "image/jpeg", FakeSteam.Jpeg);

        await ImportAsync(730);

        var images = (await GameAsync(730))!.Images;
        Assert.DoesNotContain(images, i => i.Kind == SteamImageKind.Header);
        Assert.Equal(4, images.Count); // Screenshots 2 bis 5 rücken nach
    }

    [Fact]
    public async Task Admin_page_needs_the_admin_login()
    {
        using var anonymous = await GetAsync(_client, Page);
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Equal("/admin/login", anonymous.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Admin_imports_by_id_and_store_link_and_sees_the_result()
    {
        var admin = await LoginAsAdminAsync(_client);

        using var response = await PostFormAsync(_client, Page + "?handler=Import",
            [new("Ids", "730, https://store.steampowered.com/app/413150/Stardew_Valley/ 123456")], cookie: admin);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var html = WebUtility.HtmlDecode(await GetHtmlAsync(_client, response.Headers.Location!.OriginalString, cookie: admin));
        Assert.Contains("Counter-Strike 2 (730): importiert", html, StringComparison.Ordinal);
        Assert.Contains("Stardew Valley (413150): importiert", html, StringComparison.Ordinal);
        Assert.Contains("123456: bei Steam nicht gefunden", html, StringComparison.Ordinal);
        Assert.Contains("13,99 €", html, StringComparison.Ordinal);
        Assert.Contains("kostenlos", html, StringComparison.Ordinal);
        Assert.Matches(@"<img class=""game-thumb"" src=""/admin/games/images/[0-9a-f-]{36}""", html);
    }

    [Theory]
    [InlineData("730 kein-link", "Keine App-ID und kein Steam-Link: kein-link")]
    [InlineData("", "Bitte mindestens eine App-ID")]
    [InlineData("1 2 3 4 5 6 7 8 9 10 11", "Höchstens 10 Spiele auf einmal")]
    public async Task Invalid_input_imports_nothing(string ids, string error)
    {
        var admin = await LoginAsAdminAsync(_client);

        using var response = await PostFormAsync(_client, Page + "?handler=Import", [new("Ids", ids)], cookie: admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(error, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.Empty(await factory.WithDbAsync(db => db.SteamGames.ToListAsync(Ct)));
    }

    [Fact]
    public async Task Images_are_served_only_to_the_admin()
    {
        await ImportAsync(730);
        var imageId = (await GameAsync(730))!.Images.Single(i => i.Kind == SteamImageKind.Header).Id;
        var url = GameImageEndpoint.Url(imageId);

        using var anonymous = await GetAsync(_client, url);
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);

        var admin = await LoginAsAdminAsync(_client);
        using var image = await GetAsync(_client, url, cookie: admin);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal(FakeSteam.Jpeg, await image.Content.ReadAsByteArrayAsync(Ct));

        using var missing = await GetAsync(_client, GameImageEndpoint.Url(Guid.NewGuid()), cookie: admin);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Admin_sets_clears_and_cannot_invent_twitch_categories()
    {
        await ImportAsync(730);
        var admin = await LoginAsAdminAsync(_client);

        async Task<string> SetAsync(string id)
        {
            using var response = await PostFormAsync(_client, Page + "?handler=Twitch",
                [new("AppId", "730"), new("CategoryId", id)], tokenSource: Page, cookie: admin);
            return response.Headers.Location!.OriginalString;
        }

        Assert.EndsWith("result=730.twitch_saved", await SetAsync("490744"));
        Assert.Equal("Stardew Valley", (await GameAsync(730))!.TwitchCategoryName);

        Assert.EndsWith("result=730.twitch_unknown", await SetAsync("424242"));
        Assert.EndsWith("result=730.twitch_unknown", await SetAsync("abc"));
        Assert.Equal("490744", (await GameAsync(730))!.TwitchCategoryId);

        Assert.EndsWith("result=730.twitch_saved", await SetAsync(""));
        Assert.Null((await GameAsync(730))!.TwitchCategoryId);
    }

    [Fact]
    public async Task Admin_refreshes_and_deletes_a_game_with_its_images()
    {
        await ImportAsync(730);
        var admin = await LoginAsAdminAsync(_client);

        using (var refresh = await PostFormAsync(_client, Page + "?handler=Refresh", [new("AppId", "730")], tokenSource: Page, cookie: admin))
        {
            Assert.EndsWith("result=730.updated", refresh.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        using (var delete = await PostFormAsync(_client, Page + "?handler=Delete", [new("AppId", "730")], tokenSource: Page, cookie: admin))
        {
            Assert.EndsWith("result=730.deleted", delete.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        Assert.Null(await GameAsync(730));
        Assert.Empty(await factory.WithDbAsync(db => db.SteamGameImages.ToListAsync(Ct)));
    }

    /// <summary>Nur bekannte Ergebnis-Codes ergeben Text, beliebiger Text in der Adresse erscheint nie auf der Seite.</summary>
    [Fact]
    public async Task Result_in_the_address_cannot_inject_text()
    {
        var admin = await LoginAsAdminAsync(_client);

        var html = await GetHtmlAsync(_client, Page + "?result=730.Hallo-Welt,abc.imported", cookie: admin);

        Assert.DoesNotContain("Hallo-Welt", html, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Command_line_imports_and_reports_each_game()
    {
        using var output = new StringWriter();

        var ok = await SteamImportCommand.RunAsync(factory.Services, ["730", "https://store.steampowered.com/app/413150/"], output, Ct);
        var partly = await SteamImportCommand.RunAsync(factory.Services, ["999"], output, Ct);
        var invalid = await SteamImportCommand.RunAsync(factory.Services, ["kein-link"], output, Ct);

        Assert.Equal(0, ok);
        Assert.Equal(1, partly);
        Assert.Equal(2, invalid);
        Assert.Contains("730: importiert", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("999: kein Spiel", output.ToString(), StringComparison.Ordinal);
        Assert.NotNull(await GameAsync(413150));
    }
}

/// <summary>Eingaben für den Import, ohne Datenbank.</summary>
public sealed class SteamAppIdTests
{
    [Theory]
    [InlineData("730", 730L)]
    [InlineData(" https://store.steampowered.com/app/413150/Stardew_Valley/ ", 413150L)]
    [InlineData("store.steampowered.com/app/570", 570L)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("12abc", null)]
    [InlineData("https://evil.example/app/730", null)]
    [InlineData("99999999999", null)]
    public void Parses_ids_and_store_links(string input, long? expected)
    {
        var ok = SteamAppIds.TryParse(input, out var id);
        Assert.Equal(expected is not null, ok);
        if (expected is { } value)
        {
            Assert.Equal(value, id);
        }
    }

    [Fact]
    public void Parses_lists_and_reports_invalid_parts()
    {
        var (ids, invalid) = SteamAppIds.ParseMany("730, 570\n730;x 413150");

        Assert.Equal([730L, 570L, 413150L], ids);
        Assert.Equal(["x"], invalid);
    }
}
