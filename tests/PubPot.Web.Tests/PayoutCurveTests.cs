using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PubPot.Web.Games;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Abnahmekurve (I-06, Schritte 10.3 und 10.5, E-072, E-074): Zuschauerstunden in Stufen wie bei einer Steuer und der
/// Vergleich ohne/mit Kurve auf der Spieleseite. Kurven A und B wie in <c>appsettings.json</c> (Stufe 100).
/// </summary>
[Collection("Database")]
public sealed class PayoutCurveTests(DatabaseWebFactory factory) : IAsyncLifetime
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
    /// Stardew Valley: lang_dabei streamt 20 Stunden (240 Proben, zwei Streams an zwei Tagen) mit je 100 Zuschauern,
    /// kurz_da eine Stunde (12 Proben) mit 10. Ohne Kurve: 2.000 und 10 Zuschauerstunden.
    /// </summary>
    private async Task SeedAsync()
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
        foreach (var id in new[] { "777", "888" })
        {
            using var response = await PostFormAsync(_client, $"{Page}?handler=Add", [new("UserId", id)], tokenSource: Page, cookie: _admin);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }

    private async Task<string> PageTextAsync(string path) =>
        WebUtility.HtmlDecode(await GetHtmlAsync(_client, path, cookie: _admin));

    private static string Row(string html, string login)
    {
        var start = html.IndexOf($">{login}</a></th>", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Keine Zeile für {login}");
        var end = html.IndexOf("</tr>", start, StringComparison.Ordinal);
        var text = System.Text.RegularExpressions.Regex.Replace(html[(start + 1)..end], "<[^>]+>", " ");
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    }

    [Fact]
    public async Task Game_page_compares_without_and_with_curve()
    {
        await SeedAsync();

        var html = await PageTextAsync($"{Page}?curve=A");

        // Pot 2.057,35 €. Ohne Kurve 2.000 : 10, mit Kurve A 1.285 : 7,5 (nachgerechnet in Cent, größte Reste).
        // Der große Kanal fällt in die unteren Stufen, der kleine bleibt im Einstieg: Sein Anteil steigt.
        var lang = Row(html, "lang_dabei");
        Assert.StartsWith("lang_dabei 20,0 2.000 ", lang, StringComparison.Ordinal);
        Assert.Contains("99,5 % 99,4 % 2.047,11 € 2.045,41 € −0,1 %", lang, StringComparison.Ordinal);
        var kurz = Row(html, "kurz_da");
        Assert.Contains("0,5 % 0,6 % 10,24 € 11,94 € +16,6 %", kurz, StringComparison.Ordinal);
        var footer = html[html.IndexOf("<tfoot>", StringComparison.Ordinal)..html.IndexOf("</tfoot>", StringComparison.Ordinal)];
        Assert.Contains("<td>1.293</td>", footer, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(footer, "2.057,35 €"));

        // Kurve als Text und als Diagramm, die Auswahl ist gesetzt.
        Assert.Contains("Kurve A (streng):</strong> Zuschauerstunden 0–500: 75 %, 500–1.000: 100 %, 1.000–1.100: 80 %, 1.100–1.200: 70 %, 1.200–1.300: 60 %, 1.300–1.400: 50 %, 1.400–1.500: 40 %, 1.500–1.600: 30 %, ab 1.600: 20 %.", html, StringComparison.Ordinal);
        Assert.Contains("<path class=\"curve-chart__line\" d=\"M44 ", html, StringComparison.Ordinal);
        Assert.Contains("<title>1.100–1.200 Zuschauerstunden: 70 %</title>", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"A\" selected=\"selected\">Kurve A (streng)</option>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("style=", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Curve_key_ignores_case_and_unknown_keys_mean_no_curve()
    {
        await SeedAsync();

        var lower = await PageTextAsync($"{Page}?curve=b");
        var unknown = await PageTextAsync($"{Page}?curve=X");

        Assert.Contains("<option value=\"B\" selected=\"selected\">", lower, StringComparison.Ordinal);
        Assert.Contains("Kurve B (sanft):</strong>", lower, StringComparison.Ordinal);
        Assert.DoesNotContain("curve-chart__line", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain("mit Kurve", unknown, StringComparison.Ordinal);
        Assert.Contains("99,5 %", Row(unknown, "lang_dabei"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("A", "&curve=A")]
    [InlineData("b", "&curve=B")]
    [InlineData("../evil", "")]
    [InlineData("", "")]
    public async Task Actions_keep_only_known_curve_keys(string curve, string expected)
    {
        await SeedAsync();

        using var response = await PostFormAsync(_client, $"{Page}?handler=Remove", [new("UserId", "888"), new("curve", curve)], tokenSource: Page, cookie: _admin);

        Assert.Equal($"/admin/catalog/413150?result=removed{expected}#test-creators", response.Headers.Location!.OriginalString);
    }

    private static List<double> CurveA() => [0.75, 0.75, 0.75, 0.75, 0.75, 1, 1, 1, 1, 1, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2];

    private static List<double> CurveB() => [0.75, 0.75, 0.75, 0.75, 0.75, 1, 1, 1, 1, 1, 0.95, 0.9, 0.85, 0.8, 0.75, 0.7, 0.65, 0.6, 0.55, 0.5];

    // --- ohne Datenbank ---

    [Fact]
    public void Viewer_hours_count_in_steps_like_a_tax()
    {
        var a = new PayoutCurve { Name = "A", Weights = CurveA() };
        var b = new PayoutCurve { Name = "B", Weights = CurveB() };

        // 2.000 Zuschauerstunden, Stufe 100: Kurve A 5 × 75 + 5 × 100 + 80 + 70 + 60 + 50 + 40 + 30 + 4 × 20 = 1.285,
        // Kurve B 375 + 500 + 675 (95 % bis 55 %) + 100 × 50 % = 1.600.
        Assert.Equal(1285, a.Apply(2000), 9);
        Assert.Equal(1600, b.Apply(2000), 9);
        Assert.Equal(7.5, a.Apply(10), 9); // kleiner Kanal: ganz im Einstieg
        Assert.Equal(875, a.Apply(1000), 9); // Ende der 100-%-Stufen
        Assert.Equal(0, a.Apply(0));
        Assert.Equal(0, a.Apply(-5));
        Assert.Equal(123.4, new PayoutCurve().Apply(123.4), 9); // ohne Werte: alles zählt voll
        Assert.Equal(10 + (190 * 0.5), new PayoutCurve { Step = 10, Weights = [1, 0.5] }.Apply(200), 9); // letzter Wert gilt weiter
    }

    [Fact]
    public void Bigger_channels_lose_share_with_the_curve()
    {
        var a = new PayoutCurve { Name = "A", Weights = CurveA() };
        double[] viewerHours = [19_650, 3_266, 531]; // drei Kanäle aus der Auswertung in IDEEN.md, I-06

        var without = PotSplit.Shares(viewerHours);
        var with = PotSplit.Shares([.. viewerHours.Select(a.Apply)]);

        Assert.True(with[0] < without[0]);
        Assert.True(with[2] > without[2] * 1.5);
    }

    [Fact]
    public void Weight_for_step_uses_the_last_value_as_floor()
    {
        var curve = new PayoutCurve { Name = "A", Weights = CurveA() };

        Assert.Equal(0.75, curve.WeightForStep(1));
        Assert.Equal(1, curve.WeightForStep(10));
        Assert.Equal(0.8, curve.WeightForStep(11));
        Assert.Equal(0.2, curve.WeightForStep(17));
        Assert.Equal(0.2, curve.WeightForStep(500));
        Assert.Equal(1, new PayoutCurve().WeightForStep(3));
    }

    [Fact]
    public void Description_groups_equal_steps()
    {
        var german = CultureInfo.GetCultureInfo("de");

        Assert.Equal("Zuschauerstunden 0–200: 50 %, ab 200: 100 %", new PayoutCurve { Weights = [0.5, 0.5, 1] }.Describe(german));
        Assert.Equal("Zuschauerstunden ab 0: 100 %", new PayoutCurve { Weights = [1] }.Describe(german));
        Assert.Equal("Zuschauerstunden 0–2,5: 100 %, ab 2,5: 12,5 %", new PayoutCurve { Step = 2.5, Weights = [1, 0.125] }.Describe(german));
    }

    [Fact]
    public void Configured_curves_are_checked_at_start()
    {
        static PayoutCurveOptions With(string key, PayoutCurve curve) => new() { Curves = { [key] = curve } };
        var ok = new PayoutCurve { Name = "Test", Weights = [1, 0.5] };

        Assert.True(PayoutCurveOptions.IsValid(With("A", ok)));
        Assert.True(PayoutCurveOptions.IsValid(new PayoutCurveOptions()));
        Assert.False(PayoutCurveOptions.IsValid(With("A/B", ok)));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "", Weights = [1] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Weights = [] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Weights = [2.5] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Weights = [-0.1] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Weights = [.. Enumerable.Repeat(1.0, 201)] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Step = 0, Weights = [1] })));
        Assert.False(PayoutCurveOptions.IsValid(With("A", new PayoutCurve { Name = "x", Step = 1_000_001, Weights = [1] })));
    }

    [Fact]
    public void Shipped_configuration_has_curves_a_and_b()
    {
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayoutCurveOptions>>().Value;

        Assert.Equal(["A", "B"], options.Curves.Keys);
        Assert.Equal(CurveA(), options.Find("A")!.Weights);
        Assert.Equal(CurveB(), options.Find("b")!.Weights);
        Assert.All(options.Curves.Values, c => Assert.Equal(100, c.Step));
    }

    [Fact]
    public void Chart_is_a_step_line_with_invariant_numbers()
    {
        var chart = CurveChart.For(new PayoutCurve { Name = "A", Weights = CurveA() }, CultureInfo.GetCultureInfo("de"));

        Assert.Equal(21, chart.Steps); // 17 Werte + 4, mindestens 20
        Assert.Equal(21, chart.Areas.Count);
        Assert.StartsWith("M44 42.5 H58.7 ", chart.LinePath, StringComparison.Ordinal); // 75 %: 140 − 0,75 × 130
        Assert.DoesNotContain(",", chart.LinePath, StringComparison.Ordinal);
        Assert.Equal(["0", "500", "1.000", "1.500", "2.000"], chart.XTicks.Select(t => t.Label)); // Stufe 100
        Assert.Equal(["0 %", "50 %", "100 %"], chart.YTicks.Select(t => t.Label));
    }
}
