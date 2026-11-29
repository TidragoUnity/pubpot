using System.Net;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Games;
using PubPot.Web.Pages.Admin.Catalog;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Test-Creator im Katalog-Entwurf (Schritt 10.1, E-070): Vorschläge aus der Twitch-Kategorie des Spiels, Suche,
/// Zuschalten, Entfernen. Nur Kanäle, die der Worker in der Kategorie gesehen hat.
/// </summary>
[Collection("Database")]
public sealed class CatalogTestCreatorTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private const string Page = "/admin/catalog/413150";

    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);

    private readonly HttpClient _client = CreateClient(factory);

    private string _admin = "";

    public async ValueTask InitializeAsync()
    {
        await factory.ResetAsync();
        _admin = await LoginAsAdminAsync(_client);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Stardew Valley (Kategorie 490744): kim_streamt 12 Proben mit 20 Zuschauern (1 h, 20 Zuschauerstunden),
    /// alex_spielt 6 Proben mit 50 (0,5 h, 25), sam_100 eine Probe mit 12 (1). nur_hades streamt ein anderes Spiel.
    /// </summary>
    private async Task SeedAsync()
    {
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([413150], Ct)).Count);
        var samples = new List<Sample>();
        for (var i = 0; i < 12; i++)
        {
            samples.Add(new Sample(T0.AddMinutes(5 * i), "111", "kim_streamt", "490744", "Stardew Valley", 20, "k1"));
            if (i < 6)
            {
                samples.Add(new Sample(T0.AddMinutes(5 * i), "222", "alex_spielt", "490744", "Stardew Valley", 50, "a1"));
            }

            samples.Add(new Sample(T0.AddMinutes(5 * i), "444", "nur_hades", "1234", "Hades", 500, "h1"));
        }

        samples.Add(new Sample(T0, "333", "sam_100", "490744", "Stardew Valley", 12, "x1"));
        await factory.AddStreamSamplesAsync([.. samples]);
    }

    private async Task<string> PageTextAsync(string path = Page) =>
        WebUtility.HtmlDecode(await GetHtmlAsync(_client, path, cookie: _admin));

    private async Task PostAsync(string handler, string? userId = null, string? expectedResult = null)
    {
        List<KeyValuePair<string, string>> fields = userId is null ? [] : [new("UserId", userId)];
        using var response = await PostFormAsync(_client, $"{Page}?handler={handler}", fields, tokenSource: Page, cookie: _admin);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        if (expectedResult is not null)
        {
            Assert.Equal($"/admin/catalog/413150?result={expectedResult}#test-creators", response.Headers.Location!.OriginalString);
        }
    }

    private Task<List<string>> SavedAsync() =>
        factory.WithDbAsync(db => db.CatalogTestCreators.OrderBy(c => c.TwitchLogin).Select(c => c.TwitchLogin).ToListAsync(Ct));

    /// <summary>Der Teil der Seite mit den Vorschlägen (ab der Überschrift „… zuschalten“).</summary>
    private static string Suggestions(string html) =>
        html[html.IndexOf("zuschalten</h3>", StringComparison.Ordinal)..];

    [Fact]
    public async Task Suggestions_come_from_the_games_category_most_viewer_hours_first()
    {
        await SeedAsync();

        var html = await PageTextAsync();
        var suggestions = Suggestions(html);

        var alex = suggestions.IndexOf("alex_spielt", StringComparison.Ordinal);
        var kim = suggestions.IndexOf("kim_streamt", StringComparison.Ordinal);
        var sam = suggestions.IndexOf("sam_100", StringComparison.Ordinal);
        Assert.True(alex >= 0 && alex < kim && kim < sam, "Reihenfolge nach Zuschauerstunden: alex (25), kim (20), sam (1)");
        Assert.DoesNotContain("nur_hades", suggestions, StringComparison.Ordinal);
        Assert.Contains("Kanäle aus „Stardew Valley“ zuschalten", html, StringComparison.Ordinal);
        Assert.Contains("<td>0,5</td>", suggestions, StringComparison.Ordinal); // alex: 6 Proben à 5 Minuten
        Assert.Contains("<td>25</td>", suggestions, StringComparison.Ordinal);
        Assert.Contains("Noch keine Test-Creator zugeschaltet.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("KIM", "kim_streamt")]
    [InlineData("@alex", "alex_spielt")]
    [InlineData("_1", "sam_100")] // Unterstrich ist bei LIKE ein Platzhalter und muss maskiert sein
    public async Task Search_filters_by_channel_name(string search, string expected)
    {
        await SeedAsync();

        var suggestions = Suggestions(await PageTextAsync($"{Page}?q={Uri.EscapeDataString(search)}"));

        Assert.Contains(expected, suggestions, StringComparison.Ordinal);
        foreach (var other in new[] { "kim_streamt", "alex_spielt", "sam_100" }.Where(o => o != expected))
        {
            Assert.DoesNotContain(other, suggestions, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Search_without_match_says_so()
    {
        await SeedAsync();

        var html = await PageTextAsync($"{Page}?q=gibtsnicht");

        Assert.Contains("Kein weiterer Kanal mit „gibtsnicht“", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_saves_the_channel_with_its_name_from_the_data_and_shows_its_numbers()
    {
        await SeedAsync();

        await PostAsync("Add", "111", "added");

        Assert.Equal(["kim_streamt"], await SavedAsync());
        var html = await PageTextAsync(Page + "?result=added");
        var start = html.IndexOf("Zugeschaltete Test-Creator", StringComparison.Ordinal);
        var list = html[start..html.IndexOf("zuschalten</h3>", StringComparison.Ordinal)];
        Assert.Contains("href=\"/admin/creators?login=kim_streamt\"", list, StringComparison.Ordinal);
        Assert.Contains("<td>1,0</td>", list, StringComparison.Ordinal);
        Assert.Contains("<td>20</td>", list, StringComparison.Ordinal);
        Assert.Contains("Kanal zugeschaltet.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("kim_streamt", Suggestions(html), StringComparison.Ordinal); // nicht mehr vorgeschlagen
        Assert.DoesNotContain("style=", html, StringComparison.Ordinal);

        // Zweimal zuschalten ändert nichts.
        await PostAsync("Add", "111", "added");
        Assert.Equal(["kim_streamt"], await SavedAsync());

        Assert.Contains("Test-Creator: 1", await PageTextAsync("/admin/catalog"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("444")] // streamt nur ein anderes Spiel
    [InlineData("999")] // gibt es gar nicht
    [InlineData("")]
    public async Task Only_channels_seen_in_the_category_can_be_added(string userId)
    {
        await SeedAsync();

        await PostAsync("Add", userId, "unknown");

        Assert.Empty(await SavedAsync());
        Assert.Contains("nicht gesehen", await PageTextAsync(Page + "?result=unknown"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Game_without_category_explains_where_to_set_it()
    {
        await SeedAsync();
        await factory.WithDbAsync(db => db.SteamGames.ExecuteUpdateAsync(s => s.SetProperty(g => g.TwitchCategoryId, (string?)null), Ct));

        var html = await PageTextAsync();
        await PostAsync("Add", "111", "no_category");

        Assert.Contains("Ohne Twitch-Kategorie gibt es keine Kanäle", html, StringComparison.Ordinal);
        Assert.DoesNotContain("zuschalten</h3>", html, StringComparison.Ordinal);
        Assert.Empty(await SavedAsync());
    }

    [Fact]
    public async Task Remove_and_remove_all()
    {
        await SeedAsync();
        foreach (var id in new[] { "111", "222", "333" })
        {
            await PostAsync("Add", id, "added");
        }

        Assert.Equal(["alex_spielt", "kim_streamt", "sam_100"], await SavedAsync());

        await PostAsync("Remove", "222", "removed");
        Assert.Equal(["kim_streamt", "sam_100"], await SavedAsync());

        await PostAsync("RemoveAll", expectedResult: "cleared");
        Assert.Empty(await SavedAsync());
    }

    [Fact]
    public async Task Limit_per_game()
    {
        await SeedAsync();
        await factory.WithDbAsync(async db =>
        {
            db.CatalogTestCreators.AddRange(Enumerable.Range(0, GameModel.MaxTestCreators)
                .Select(i => new CatalogTestCreator { AppId = 413150, TwitchUserId = $"x{i}", TwitchLogin = $"x{i}" }));
            return await db.SaveChangesAsync(Ct);
        });

        await PostAsync("Add", "111", "full");

        Assert.Contains("keine Daten in dieser Kategorie", await PageTextAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_the_game_deletes_its_test_creators()
    {
        await SeedAsync();
        await PostAsync("Add", "111", "added");

        await factory.WithDbAsync(db => db.SteamGames.Where(g => g.AppId == 413150).ExecuteDeleteAsync(Ct));

        Assert.Empty(await SavedAsync());
    }

    [Fact]
    public async Task Actions_need_the_admin_login()
    {
        await SeedAsync();

        using var anonymous = await PostFormAsync(_client, $"{Page}?handler=Add", [new("UserId", "111")], tokenSource: "/de/signup/creator");

        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Equal("/admin/login", anonymous.Headers.Location!.AbsolutePath);
        Assert.Empty(await SavedAsync());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("Kim", "%kim%")]
    [InlineData("@a_b%c\\", "%a\\_b\\%c\\\\%")]
    public void Like_pattern_is_lower_case_and_escaped(string? search, string? expected) =>
        Assert.Equal(expected, CreatorStats.LikePattern(search));
}
