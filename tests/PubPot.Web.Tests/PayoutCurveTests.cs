using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PubPot.Web.Creators;
using PubPot.Web.Games;
using static PubPot.Web.Tests.TestSupport;
using Sample = PubPot.Web.Tests.DatabaseWebFactory.StreamSample;

namespace PubPot.Web.Tests;

/// <summary>
/// Abnahmekurve (I-06, Schritt 10.3, E-072): gewichtete Zuschauerstunden in der Worker-Datenbank und der Vergleich
/// ohne/mit Kurve auf der Spieleseite. Kurven A und B wie in <c>appsettings.json</c>.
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
    /// Stardew Valley: lang_dabei streamt 20 Stunden (240 Proben, zwei Streams an zwei Tagen) mit je 10 Zuschauern,
    /// kurz_da eine Stunde (12 Proben) mit 10. Ohne Kurve: 200 und 10 Zuschauerstunden.
    /// </summary>
    private async Task SeedAsync()
    {
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([413150], Ct)).Count);
        var samples = new List<Sample>();
        for (var i = 0; i < 240; i++)
        {
            var day = i < 120 ? 0 : 1;
            samples.Add(new Sample(T0.AddDays(day).AddMinutes(5 * (i % 120)), "777", "lang_dabei", "490744", "Stardew Valley", 10, $"l{day}"));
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

    private Task<IReadOnlyDictionary<string, double>> WeightedAsync(IReadOnlyList<double> weights) =>
        factory.WithServiceAsync<CreatorStats, IReadOnlyDictionary<string, double>>(
            s => s.WeightedViewerHoursAsync("490744", ["777", "888", "999"], weights, Ct));

    [Fact]
    public async Task Weighted_viewer_hours_follow_the_curve_over_all_streams()
    {
        await SeedAsync();
        var a = CurveA();
        var b = new List<double> { 0.75, 0.75, 0.75, 0.75, 0.75, 1, 1, 1, 1, 1, 0.95, 0.9, 0.85, 0.8, 0.75, 0.7, 0.65, 0.6, 0.55, 0.5 };

        var withA = await WeightedAsync(a);
        var withB = await WeightedAsync(b);
        var flat = await WeightedAsync([1]);

        // 20 Stunden mit 10 Zuschauern: Kurve A zählt wie 12,85 Stunden, Kurve B wie 16 (Rechnung in IDEEN.md, I-06).
        // Die Zählung läuft über beide Streams weiter: Stunde 11 ist die erste Stunde des zweiten Tages.
        Assert.Equal(128.5, withA["777"], 9);
        Assert.Equal(160, withB["777"], 9);
        Assert.Equal(200, flat["777"], 9);
        Assert.Equal(7.5, withA["888"], 9); // eine Stunde: Einstieg mit 75 %
        Assert.False(withA.ContainsKey("999"));
    }

    [Fact]
    public async Task Last_weight_continues_after_the_end_of_the_list()
    {
        await SeedAsync();

        var weighted = await WeightedAsync([1, 0.5]);

        Assert.Equal(10 + (19 * 5), weighted["777"], 9); // Stunde 1 voll, die 19 Stunden danach halb
    }

    [Fact]
    public async Task Game_page_compares_without_and_with_curve()
    {
        await SeedAsync();

        var html = await PageTextAsync($"{Page}?curve=A");

        // Pot 2.057,35 €. Ohne Kurve 200 : 10, mit Kurve A 128,5 : 7,5 (nachgerechnet in Cent, größte Reste).
        var lang = Row(html, "lang_dabei");
        Assert.StartsWith("lang_dabei 20,0 200 ", lang, StringComparison.Ordinal);
        Assert.Contains("95,2 % 94,5 % 1.959,38 € 1.943,89 € −0,8 %", lang, StringComparison.Ordinal);
        var kurz = Row(html, "kurz_da");
        Assert.Contains("4,8 % 5,5 % 97,97 € 113,46 € +15,8 %", kurz, StringComparison.Ordinal);
        var footer = html[html.IndexOf("<tfoot>", StringComparison.Ordinal)..html.IndexOf("</tfoot>", StringComparison.Ordinal)];
        Assert.Contains("<td>136</td>", footer, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(footer, "2.057,35 €"));

        // Kurve als Text und als Diagramm, die Auswahl ist gesetzt.
        Assert.Contains("Kurve A (streng):</strong> Stunde 1–5: 75 %, 6–10: 100 %, 11: 80 %, 12: 70 %, 13: 60 %, 14: 50 %, 15: 40 %, 16: 30 %, ab 17: 20 %.", html, StringComparison.Ordinal);
        Assert.Contains("<path class=\"curve-chart__line\" d=\"M44 ", html, StringComparison.Ordinal);
        Assert.Contains("<title>Stunde 12: 70 %</title>", html, StringComparison.Ordinal);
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
        Assert.Contains("95,2 %", Row(unknown, "lang_dabei"), StringComparison.Ordinal);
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

    // --- ohne Datenbank ---

    [Fact]
    public void Weight_for_hour_uses_the_last_value_as_floor()
    {
        var curve = new PayoutCurve { Name = "A", Weights = CurveA() };

        Assert.Equal(0.75, curve.WeightForHour(1));
        Assert.Equal(1, curve.WeightForHour(10));
        Assert.Equal(0.8, curve.WeightForHour(11));
        Assert.Equal(0.2, curve.WeightForHour(17));
        Assert.Equal(0.2, curve.WeightForHour(500));
        Assert.Equal(1, new PayoutCurve().WeightForHour(3)); // ohne Werte: alles zählt voll
    }

    [Fact]
    public void Description_groups_equal_hours()
    {
        var german = CultureInfo.GetCultureInfo("de");

        Assert.Equal("Stunde 1–2: 50 %, ab 3: 100 %", new PayoutCurve { Weights = [0.5, 0.5, 1] }.Describe(german));
        Assert.Equal("Stunde ab 1: 100 %", new PayoutCurve { Weights = [1] }.Describe(german));
        Assert.Equal("Stunde 1: 100 %, ab 2: 12,5 %", new PayoutCurve { Weights = [1, 0.125] }.Describe(german));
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
    }

    [Fact]
    public void Shipped_configuration_has_curves_a_and_b()
    {
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayoutCurveOptions>>().Value;

        Assert.Equal(["A", "B"], options.Curves.Keys);
        Assert.Equal(CurveA(), options.Find("A")!.Weights);
        Assert.Equal(0.5, options.Find("b")!.WeightForHour(30));
    }

    [Fact]
    public void Chart_is_a_step_line_with_invariant_numbers()
    {
        var chart = CurveChart.For(new PayoutCurve { Name = "A", Weights = CurveA() }, CultureInfo.GetCultureInfo("de"));

        Assert.Equal(21, chart.Hours); // 17 Werte + 4, mindestens 20
        Assert.Equal(21, chart.Areas.Count);
        Assert.StartsWith("M44 42.5 H58.7 ", chart.LinePath, StringComparison.Ordinal); // 75 %: 140 − 0,75 × 130
        Assert.DoesNotContain(",", chart.LinePath, StringComparison.Ordinal);
        Assert.Equal(["0", "5 h", "10 h", "15 h", "20 h"], chart.XTicks.Select(t => t.Label));
        Assert.Equal(["0 %", "50 %", "100 %"], chart.YTicks.Select(t => t.Label));
    }
}
