using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Catalog;

/// <summary>
/// Spieleseite im Katalog-Entwurf (Schritt 8.5, E-066): Titelbild, Texte, Screenshots, Fakten, dazu Platzhalter für
/// „Creator dabei“ (I-01) und den Pot (I-04) mit ausgedachten Zahlen, deutlich als Beispiel markiert.
/// Seit Schritt 10.1 (E-070): Test-Creator aus den Worker-Daten zuschalten, nur Kanäle aus der Twitch-Kategorie des Spiels.
/// Seit Schritt 10.2 (E-071): Beitrag jedes Test-Creators und seine Einnahmen aus einem Beispiel-Pot, verteilt nur
/// unter den Zugeschalteten nach Zuschauerstunden (F-032).
/// Seit Schritt 10.3 (E-072): wahlweise mit Abnahmekurve (I-06) zum Vergleich, Kurven aus der Konfiguration.
/// Seit Schritt 11.2 (E-077): Erfolgsmessung, Spieler auf Steam und Zuschauer auf Twitch im selben Zeitraum.
/// </summary>
public sealed class GameModel(AppDbContext db, CreatorStats stats, TimeProvider time, IOptions<PayoutCurveOptions> curves) : PageModel
{
    /// <summary>Obergrenze pro Spiel, damit die Seite übersichtlich und die Abfrage schnell bleibt.</summary>
    public const int MaxTestCreators = 50;

    public const int SuggestionCount = 20;

    /// <summary>Annahme für Spiele ohne Preis (kostenlos oder unveröffentlicht), damit sich die Verteilung ausprobieren lässt.</summary>
    public const decimal FreeGamePot = 1_000m;

    public const decimal MaxPot = 10_000_000m;

    /// <summary>Woher der verteilte Pot kommt.</summary>
    public enum PotSource
    {
        /// <summary>Beispielrechnung aus dem Preis (1.000 Exemplare, wie im Abschnitt „Pot“).</summary>
        Example,

        /// <summary>Feste Annahme für Spiele ohne Preis.</summary>
        Assumed,

        /// <summary>Auf der Seite eingegeben.</summary>
        Entered,
    }

    /// <summary>
    /// Zugeschalteter Kanal mit Anteil und Beispiel-Einnahmen. <see cref="Stats"/> fehlt, wenn er in der Kategorie
    /// (nicht mehr) vorkommt. Dann ist sein Anteil 0.
    /// </summary>
    public sealed record TestCreatorRow(string UserId, string Login, DateTimeOffset AddedAt, GameChannel? Stats, double Share, decimal Earnings)
    {
        /// <summary>Mit Abnahmekurve (nur wenn eine gewählt ist).</summary>
        public CurveResult? WithCurve { get; init; }
    }

    /// <summary>Zahlen eines Test-Creators mit Kurve: gewichtete Zuschauerstunden, Anteil, Einnahmen.</summary>
    public sealed record CurveResult(double ViewerHours, double Share, decimal Earnings)
    {
        /// <summary>Veränderung der Einnahmen gegenüber „ohne Kurve“ (−0,2 = 20 % weniger), ohne Einnahmen <c>null</c>.</summary>
        public double? ChangeFrom(decimal without) => without > 0 ? (double)((Earnings - without) / without) : null;
    }

    public sealed record ImageRef(Guid Id, SteamImageKind Kind, int Position);

    /// <summary>Ein Tag (deutsche Zeit) der Erfolgsmessung. Ohne Daten bleibt ein Wert leer.</summary>
    public sealed record DayRow(DateOnly Day, double? PlayersAverage, double? PlayersPeak, double? ViewersAverage, double? ViewersPeak, int? Reviews);

    public sealed record DeveloperRef(Guid Id, string Studio, string GameTitle, bool Confirmed);

    [BindProperty(SupportsGet = true)]
    public long AppId { get; set; }

    public SteamGame Game { get; private set; } = null!;

    public Guid? HeaderImageId { get; private set; }

    public IReadOnlyList<Guid> Screenshots { get; private set; } = [];

    /// <summary>Entwickler-Anmeldungen mit dieser Steam-App-ID.</summary>
    public IReadOnlyList<DeveloperRef> Developers { get; private set; } = [];

    public PotExample? Pot { get; private set; }

    /// <summary>Ring „Creator dabei“: die echte Zahl der Test-Creator von den möglichen Plätzen.</summary>
    public ParticipationExample Participation => new(TestCreators.Count, MaxTestCreators);

    /// <summary>Beispiel-Pot aus dem Formular in Euro (Feld <c>pot</c>), z. B. „2500“ oder „1.234,50“. Leer = Vorgabe.</summary>
    [BindProperty(Name = "pot", SupportsGet = true)]
    public string? PotInput { get; set; }

    /// <summary>Der Pot, der unter den Test-Creatorn verteilt wird.</summary>
    public decimal DistributedPot { get; private set; }

    public PotSource DistributedPotSource { get; private set; }

    /// <summary>Gewählte Abnahmekurve (Feld <c>curve</c>, z. B. „A“). Leer oder unbekannt = ohne Kurve.</summary>
    [BindProperty(Name = "curve", SupportsGet = true)]
    public string? CurveInput { get; set; }

    /// <summary>Alle Kurven aus der Konfiguration, in ihrer Reihenfolge.</summary>
    public IReadOnlyList<KeyValuePair<string, PayoutCurve>> Curves => [.. curves.Value.Curves];

    /// <summary>Kürzel der gewählten Kurve in der Schreibweise der Konfiguration, sonst <c>null</c>.</summary>
    public string? CurveKey => curves.Value.KeyOf(CurveInput);

    public PayoutCurve? Curve => curves.Value.Find(CurveKey);

    public double TotalWeightedViewerHours => TestCreators.Sum(c => c.WithCurve?.ViewerHours ?? 0);

    public decimal TotalWeightedEarnings => TestCreators.Sum(c => c.WithCurve?.Earnings ?? 0);

    /// <summary>Eingegebener Pot für Formulare und Links (mit Punkt), sonst <c>null</c>.</summary>
    public string? PotQueryValue => DistributedPotSource == PotSource.Entered
        ? DistributedPot.ToString("0.##", CultureInfo.InvariantCulture)
        : null;

    /// <summary>Eingabe für den Pot war da, aber kein gültiger Betrag.</summary>
    public bool PotInputInvalid { get; private set; }

    /// <summary>Summen über alle zugeschalteten Test-Creator mit Daten.</summary>
    public int TotalStreams => TestCreators.Sum(c => c.Stats?.Streams ?? 0);

    public double TotalHoursLive => TestCreators.Sum(c => c.Stats?.HoursLive ?? 0);

    public double TotalViewerHours => TestCreators.Sum(c => c.Stats?.ViewerHours ?? 0);

    public decimal TotalEarnings => TestCreators.Sum(c => c.Earnings);

    /// <summary>Zeitraum der Erfolgsmessung in Tagen (Feld <c>range</c>): 7 oder 30, alles andere heißt 7.</summary>
    [BindProperty(Name = "range", SupportsGet = true)]
    public int? RangeInput { get; set; }

    public int RangeDays => RangeInput == 30 ? 30 : 7;

    /// <summary>Zeitraum für Formulare und Links, nur wenn er von der Vorgabe abweicht.</summary>
    public string? RangeQueryValue => RangeDays == 30 ? "30" : null;

    public DateTimeOffset SuccessFrom { get; private set; }

    public DateTimeOffset SuccessTo { get; private set; }

    /// <summary>Spieler auf Steam pro Stunde (UTC), aus den Abfragen alle 15 Minuten (11.1).</summary>
    public IReadOnlyList<HourValue> PlayerHours { get; private set; } = [];

    /// <summary>Zuschauer in der Twitch-Kategorie pro Stunde, ohne Kategorie oder Worker-Datenbank <c>null</c>.</summary>
    public CategoryViewers? Viewers { get; private set; }

    /// <summary>Zahl der Reviews am ersten und letzten Tag im Zeitraum, an dem es einen Wert gibt.</summary>
    public SteamReviewCount? ReviewsFirst { get; private set; }

    public SteamReviewCount? ReviewsLatest { get; private set; }

    public IReadOnlyList<DayRow> Days { get; private set; } = [];

    /// <summary>Link auf einen Zeitraum, Pot und Kurve bleiben erhalten.</summary>
    public string RangeLink(int days)
    {
        var query = new List<string>();
        if (days == 30)
        {
            query.Add("range=30");
        }

        if (PotQueryValue is { } pot)
        {
            query.Add("pot=" + pot);
        }

        if (CurveKey is { } curve)
        {
            query.Add("curve=" + curve);
        }

        return $"/admin/catalog/{AppId}{(query.Count == 0 ? "" : "?" + string.Join("&", query))}#success";
    }

    /// <summary>Suche nach Kanalname in den Vorschlägen.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    /// <summary>Ergebnis der letzten Aktion (feste Codes, siehe <see cref="ResultMessage"/>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Result { get; set; }

    /// <summary>Twitch-ID des Kanals beim Zuschalten oder Entfernen.</summary>
    [BindProperty]
    public string? UserId { get; set; }

    public bool StatsEnabled => stats.IsEnabled;

    public IReadOnlyList<TestCreatorRow> TestCreators { get; private set; } = [];

    /// <summary>Kanäle aus der Kategorie des Spiels, die noch nicht zugeschaltet sind.</summary>
    public IReadOnlyList<GameChannel> Suggestions { get; private set; } = [];

    public string? ResultMessage => Result switch
    {
        "added" => "Kanal zugeschaltet.",
        "removed" => "Kanal entfernt.",
        "cleared" => "Alle Test-Creator entfernt.",
        "unknown" => "Diesen Kanal hat der Worker in der Twitch-Kategorie des Spiels nicht gesehen.",
        "full" => $"Höchstens {MaxTestCreators} Test-Creator pro Spiel.",
        "no_category" => "Das Spiel hat keine Twitch-Kategorie.",
        _ => null,
    };

    public bool ResultIsError => Result is "unknown" or "full" or "no_category";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Ohne Bilddaten laden: Die Bilder holt der Browser einzeln über ihre Adresse.
        var game = await db.SteamGames.AsNoTracking().SingleOrDefaultAsync(g => g.AppId == AppId, ct);
        if (game is null)
        {
            return NotFound();
        }

        Game = game;
        var images = await db.SteamGameImages.AsNoTracking().Where(i => i.AppId == AppId)
            .OrderBy(i => i.Kind).ThenBy(i => i.Position)
            .Select(i => new ImageRef(i.Id, i.Kind, i.Position))
            .ToListAsync(ct);
        HeaderImageId = images.FirstOrDefault(i => i.Kind == SteamImageKind.Header)?.Id;
        Screenshots = [.. images.Where(i => i.Kind == SteamImageKind.Screenshot).Select(i => i.Id)];
        Developers = await db.Signups.OfType<DeveloperSignup>().AsNoTracking()
            .Where(d => d.SteamAppId == AppId)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new DeveloperRef(d.Id, d.Studio, d.GameTitle, d.ConfirmedAt != null))
            .ToListAsync(ct);
        Pot = game.IsFree ? null : PotExample.For(game.PriceCents);
        var entered = ParsePot(PotInput);
        PotInputInvalid = !string.IsNullOrWhiteSpace(PotInput) && entered is null;
        (DistributedPot, DistributedPotSource) = entered is { } amount ? (amount, PotSource.Entered)
            : Pot is { } example ? (example.Pot, PotSource.Example)
            : (FreeGamePot, PotSource.Assumed);
        await LoadSuccessAsync(game.TwitchCategoryId, ct);
        await LoadTestCreatorsAsync(game.TwitchCategoryId, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        var category = await CategoryAsync(ct);
        if (category is null)
        {
            return NotFound();
        }

        if (category.Length == 0)
        {
            return Back("no_category");
        }

        var userId = UserId?.Trim();
        if (string.IsNullOrEmpty(userId) || userId.Length > 32)
        {
            return Back("unknown");
        }

        if (await db.CatalogTestCreators.AnyAsync(c => c.AppId == AppId && c.TwitchUserId == userId, ct))
        {
            return Back("added");
        }

        if (await db.CatalogTestCreators.CountAsync(c => c.AppId == AppId, ct) >= MaxTestCreators)
        {
            return Back("full");
        }

        // Nur Kanäle, die es in der Kategorie wirklich gibt. Den Namen nehmen wir aus den Daten, nicht aus dem Formular.
        var channel = (await stats.ChannelsInGameAsync(category, [userId], ct)).SingleOrDefault();
        if (channel is null)
        {
            return Back("unknown");
        }

        db.CatalogTestCreators.Add(new CatalogTestCreator
        {
            AppId = AppId,
            TwitchUserId = channel.UserId,
            TwitchLogin = channel.Login,
            AddedAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        return Back("added");
    }

    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        await db.CatalogTestCreators.Where(c => c.AppId == AppId && c.TwitchUserId == UserId).ExecuteDeleteAsync(ct);
        return Back("removed");
    }

    public async Task<IActionResult> OnPostRemoveAllAsync(CancellationToken ct)
    {
        await db.CatalogTestCreators.Where(c => c.AppId == AppId).ExecuteDeleteAsync(ct);
        return Back("cleared");
    }

    /// <summary>Twitch-Kategorie des Spiels, leer ohne Kategorie, <c>null</c> ohne Spiel.</summary>
    private async Task<string?> CategoryAsync(CancellationToken ct)
    {
        var game = await db.SteamGames.AsNoTracking().Where(g => g.AppId == AppId)
            .Select(g => new { g.TwitchCategoryId }).SingleOrDefaultAsync(ct);
        return game is null ? null : game.TwitchCategoryId ?? "";
    }

    /// <summary>
    /// Betrag in Euro aus dem Formular: deutsch („1.234,50“) oder mit Punkt („1234.50“), mehr als 0 und höchstens
    /// <see cref="MaxPot"/>, auf Cent gerundet. Sonst <c>null</c>.
    /// </summary>
    public static decimal? ParsePot(string? input)
    {
        var text = input?.Trim().TrimEnd('€').Trim().Replace(" ", "", StringComparison.Ordinal);
        if (string.IsNullOrEmpty(text) || text.Length > 20)
        {
            return null;
        }

        // Mit Komma: deutsche Schreibweise, Punkte sind Tausendertrennzeichen.
        if (text.Contains(',', StringComparison.Ordinal))
        {
            text = text.Replace(".", "", StringComparison.Ordinal).Replace(',', '.');
        }

        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            && value > 0 && value <= MaxPot
            ? Math.Round(value, 2, MidpointRounding.AwayFromZero)
            : null;
    }

    /// <summary>
    /// Zurück zur Spieleseite (Post/Redirect/Get). Die Adresse besteht nur aus Zahlen und einem festen Code. Ein
    /// eingegebener Pot bleibt erhalten, als Zahl neu geschrieben, nie als Text aus dem Formular.
    /// </summary>
    private RedirectResult Back(string result)
    {
        var pot = ParsePot(PotInput) is { } amount ? "&pot=" + amount.ToString("0.##", CultureInfo.InvariantCulture) : "";
        var curve = CurveKey is { } key ? "&curve=" + key : ""; // nur Kürzel aus der Konfiguration
        var range = RangeQueryValue is { } days ? "&range=" + days : "";
        return Redirect($"/admin/catalog/{AppId}?result={result}{pot}{curve}{range}#test-creators");
    }

    /// <summary>
    /// Erfolgsmessung (Schritt 11.2, E-077): Spieler auf Steam und Zuschauer auf Twitch in den letzten 7 oder 30 Tagen,
    /// jeweils pro Stunde, dazu Reviews. Die Tabelle fasst pro Tag in deutscher Zeit zusammen.
    /// </summary>
    private async Task LoadSuccessAsync(string? category, CancellationToken ct)
    {
        SuccessTo = time.GetUtcNow();
        SuccessFrom = SuccessTo.AddDays(-RangeDays);
        var samples = await db.SteamPlayerSamples.AsNoTracking()
            .Where(s => s.AppId == AppId && s.TakenAt >= SuccessFrom && s.TakenAt < SuccessTo)
            .Select(s => new { s.TakenAt, s.Players })
            .ToListAsync(ct);
        PlayerHours = HourlySeries.Build(samples.Select(s => (s.TakenAt, (double)s.Players)));
        Viewers = category is not null && stats.IsEnabled
            ? await stats.CategoryViewersByHourAsync(category, SuccessFrom, SuccessTo, ct)
            : null;

        var firstDay = DateOnly.FromDateTime(SuccessFrom.UtcDateTime);
        var reviews = await db.SteamReviewCounts.AsNoTracking()
            .Where(r => r.AppId == AppId && r.Day >= firstDay)
            .OrderBy(r => r.Day)
            .ToListAsync(ct);
        ReviewsFirst = reviews.FirstOrDefault();
        ReviewsLatest = reviews.LastOrDefault();

        static DateOnly DayOf(DateTimeOffset hour) => DateOnly.FromDateTime(PubPot.Web.Admin.AdminText.InBerlin(hour).DateTime);
        var players = PlayerHours.ToLookup(h => DayOf(h.Hour));
        var viewers = (Viewers?.Hours ?? []).ToLookup(h => DayOf(h.Hour));
        var reviewByDay = reviews.ToDictionary(r => r.Day, r => r.Total);
        Days = [.. players.Select(g => g.Key).Union(viewers.Select(g => g.Key)).Union(reviewByDay.Keys)
            .OrderByDescending(d => d)
            .Select(d => new DayRow(
                d,
                players[d].Any() ? players[d].Average(h => h.Average) : null,
                players[d].Any() ? players[d].Max(h => h.Peak) : null,
                viewers[d].Any() ? viewers[d].Average(h => h.Average) : null,
                viewers[d].Any() ? viewers[d].Max(h => h.Peak) : null,
                reviewByDay.TryGetValue(d, out var total) ? total : null))];
    }

    private async Task LoadTestCreatorsAsync(string? category, CancellationToken ct)
    {
        var saved = await db.CatalogTestCreators.AsNoTracking().Where(c => c.AppId == AppId)
            .OrderBy(c => c.AddedAt).ThenBy(c => c.TwitchLogin)
            .ToListAsync(ct);
        if (category is null)
        {
            TestCreators = [.. saved.Select(c => new TestCreatorRow(c.TwitchUserId, c.TwitchLogin, c.AddedAt, null, 0, 0))];
            return;
        }

        var numbers = (await stats.ChannelsInGameAsync(category, [.. saved.Select(c => c.TwitchUserId)], ct))
            .ToDictionary(c => c.UserId, StringComparer.Ordinal);

        // Größter Beitrag zuerst. Verteilt wird nur unter den Zugeschalteten, nach Zuschauerstunden (F-032).
        var ordered = saved.Select(c => (Saved: c, Stats: numbers.GetValueOrDefault(c.TwitchUserId)))
            .OrderByDescending(c => c.Stats?.ViewerHours ?? -1).ThenBy(c => c.Saved.TwitchLogin, StringComparer.Ordinal)
            .ToList();
        var weights = ordered.Select(c => c.Stats?.ViewerHours ?? 0).ToList();
        var shares = PotSplit.Shares(weights);
        var earnings = PotSplit.Split(DistributedPot, weights);

        // Mit Kurve: dieselbe Verteilung, nur mit gewichteten Zuschauerstunden (Stufen wie bei einer Steuer, E-074).
        IReadOnlyList<CurveResult?> withCurve = [.. ordered.Select(_ => (CurveResult?)null)];
        if (Curve is { } curve)
        {
            var curveWeights = ordered.Select(c => curve.Apply(c.Stats?.ViewerHours ?? 0)).ToList();
            var curveShares = PotSplit.Shares(curveWeights);
            var curveEarnings = PotSplit.Split(DistributedPot, curveWeights);
            withCurve = [.. ordered.Select((c, i) => c.Stats is null ? null : new CurveResult(curveWeights[i], curveShares[i], curveEarnings[i]))];
        }

        TestCreators = [.. ordered.Select((c, i) =>
            new TestCreatorRow(c.Saved.TwitchUserId, c.Saved.TwitchLogin, c.Saved.AddedAt, c.Stats, shares[i], earnings[i]) { WithCurve = withCurve[i] })];

        var search = Q?.Trim();
        if (search?.Length > 50)
        {
            search = search[..50];
        }

        // Ein paar mehr holen, weil schon zugeschaltete Kanäle aus der Liste fallen.
        var added = saved.Select(c => c.TwitchUserId).ToHashSet(StringComparer.Ordinal);
        Suggestions = [.. (await stats.TopChannelsInGameAsync(category, search, SuggestionCount + added.Count, ct))
            .Where(c => !added.Contains(c.UserId))
            .Take(SuggestionCount)];
    }
}
