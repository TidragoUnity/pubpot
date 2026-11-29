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

    // --- Schritt 10.2: Beitrag und Beispiel-Einnahmen (E-071) ---

    /// <summary>Zeile der Tabelle mit den zugeschalteten Test-Creatorn, als Text ohne Tags.</summary>
    private static string Row(string html, string login)
    {
        var start = html.IndexOf($">{login}</a></th>", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Keine Zeile für {login}");
        var end = html.IndexOf("</tr>", start, StringComparison.Ordinal);
        var text = System.Text.RegularExpressions.Regex.Replace(html[(start + 1)..end], "<[^>]+>", " ");
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    }

    private async Task AddAllAsync()
    {
        foreach (var id in new[] { "111", "222", "333" })
        {
            await PostAsync("Add", id, "added");
        }
    }

    [Fact]
    public async Task Contribution_shares_and_example_earnings_among_the_test_creators()
    {
        await SeedAsync();
        await AddAllAsync();

        var html = await PageTextAsync();

        // Stardew Valley: Beispiel-Pot 2.057,35 € (wie im Abschnitt „Pot“). Zuschauerstunden alex 25, kim 20, sam 1 = 46.
        // 205.735 Cent × 25/46 = 111.812,5, × 20/46 = 89.450, × 1/46 = 4.472,5. Ein Cent bleibt übrig, bei gleichem Rest
        // bekommt ihn der erste in der Liste (alex).
        Assert.Contains("Verteilt werden <strong>2.057,35 €</strong>", html, StringComparison.Ordinal);
        Assert.Equal("alex_spielt 1 0,5 50,0 50 25 54,3 % 1.118,13 € Entfernen alex_spielt", Row(html, "alex_spielt"));
        Assert.Equal("kim_streamt 1 1,0 20,0 20 20 43,5 % 894,50 € Entfernen kim_streamt", Row(html, "kim_streamt"));
        Assert.Equal("sam_100 1 0,1 12,0 12 1 2,2 % 44,72 € Entfernen sam_100", Row(html, "sam_100"));
        Assert.True(html.IndexOf(">alex_spielt</a>", StringComparison.Ordinal) < html.IndexOf(">kim_streamt</a>", StringComparison.Ordinal),
            "Größter Beitrag zuerst");
        var footer = html[html.IndexOf("<tfoot>", StringComparison.Ordinal)..html.IndexOf("</tfoot>", StringComparison.Ordinal)];
        Assert.Contains("Zusammen (3)", footer, StringComparison.Ordinal);
        Assert.Contains("<td>46</td>", footer, StringComparison.Ordinal);
        Assert.Contains("<td>100 %</td>", footer, StringComparison.Ordinal);
        Assert.Contains("<td>2.057,35 €</td>", footer, StringComparison.Ordinal);

        // Ring „Creator dabei“ mit der echten Zahl: 3 von 50 = 6 %.
        Assert.Contains("3 von 50", html, StringComparison.Ordinal);
        Assert.Contains("stroke-dasharray=\"6 94\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("style=", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("1.000,00")]
    [InlineData("1000 €")]
    public async Task Entered_pot_is_distributed_and_kept_after_actions(string pot)
    {
        await SeedAsync();
        await AddAllAsync();

        var html = await PageTextAsync($"{Page}?pot={Uri.EscapeDataString(pot)}");

        // 100.000 Cent: alex 54.347,8, kim 43.478,3, sam 2.173,9. Zwei Cent übrig: sam (,9) und alex (,8).
        Assert.Contains("Verteilt werden <strong>1.000,00 €</strong>", html, StringComparison.Ordinal);
        Assert.Contains("(von dir eingegeben)", html, StringComparison.Ordinal);
        Assert.Contains("543,48 €", Row(html, "alex_spielt"), StringComparison.Ordinal);
        Assert.Contains("434,78 €", Row(html, "kim_streamt"), StringComparison.Ordinal);
        Assert.Contains("21,74 €", Row(html, "sam_100"), StringComparison.Ordinal);
        Assert.Contains("name=\"pot\" value=\"1000\"", html, StringComparison.Ordinal);

        // Nach dem Entfernen bleibt der eingegebene Pot stehen.
        using var response = await PostFormAsync(_client, $"{Page}?handler=Remove", [new("UserId", "333"), new("pot", pot)], tokenSource: Page, cookie: _admin);
        Assert.Equal("/admin/catalog/413150?result=removed&pot=1000#test-creators", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Invalid_pot_falls_back_to_the_example()
    {
        await SeedAsync();

        var html = await PageTextAsync($"{Page}?pot=viel");

        Assert.Contains("Kein gültiger Betrag für den Pot", html, StringComparison.Ordinal);
        Assert.Contains("Verteilt werden <strong>2.057,35 €</strong>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Free_game_uses_an_assumed_pot()
    {
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([730], Ct)).Count);

        var html = await PageTextAsync("/admin/catalog/730");

        Assert.Contains("Verteilt werden <strong>1.000,00 €</strong>", html, StringComparison.Ordinal);
        Assert.Contains("(Annahme für Spiele ohne Preis)", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2500", 2500d)]
    [InlineData("2500.5", 2500.5)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData(" 99,999 € ", 100d)]
    [InlineData("10000000", 10_000_000d)]
    [InlineData("10000000,01", null)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("1e3", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Pot_input_accepts_german_and_dotted_amounts(string? input, double? expected) =>
        Assert.Equal(expected is null ? null : (decimal)expected, GameModel.ParsePot(input));
}

/// <summary>Aufteilung eines Pots auf den Cent genau (Schritt 10.2, E-071), ohne Datenbank.</summary>
public sealed class PotSplitTests
{
    [Fact]
    public void Remaining_cents_go_to_the_largest_remainders()
    {
        // 100,00 € auf drei gleiche Teile: 33,33 € je, ein Cent übrig, geht an den ersten.
        Assert.Equal([33.34m, 33.33m, 33.33m], PotSplit.Split(100m, [1, 1, 1]));

        // 1,00 € im Verhältnis 1 : 2: 33,33 und 66,67 (Rest ,33 gegen ,67).
        Assert.Equal([0.33m, 0.67m], PotSplit.Split(1m, [1, 2]));
    }

    [Fact]
    public void Zero_weights_get_nothing_and_no_weights_at_all_means_nothing_is_paid()
    {
        Assert.Equal([0m, 10m], PotSplit.Split(10m, [0, 5]));
        Assert.Equal([0m, 0m], PotSplit.Split(10m, [0, 0]));
        Assert.Empty(PotSplit.Split(10m, []));
        Assert.Equal([0d, 0d], PotSplit.Shares([0, 0]));
    }

    [Fact]
    public void Sum_always_equals_the_pot()
    {
        var random = new Random(42);
        for (var run = 0; run < 200; run++)
        {
            var weights = Enumerable.Range(0, random.Next(1, 40)).Select(_ => random.NextDouble() * 1000 / 12).ToList();
            var pot = random.Next(1, 10_000_000) / 100m;

            var split = PotSplit.Split(pot, weights);

            Assert.Equal(pot, split.Sum());
            Assert.All(split, amount => Assert.True(amount >= 0));
        }
    }

    [Fact]
    public void Negative_or_broken_weights_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PotSplit.Split(10m, [1, -1]));
        Assert.Throws<ArgumentException>(() => PotSplit.Split(10m, [double.NaN]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PotSplit.Split(-1m, [1]));
    }
}
