using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Games;

public enum SteamImportResult
{
    Imported,
    Updated,
    NotFound,
    NotAGame,
    Failed,
}

/// <summary>
/// Lädt ein Spiel von Steam und speichert es samt Bildern (Schritt 8.4, E-065): Angaben auf Deutsch und Englisch,
/// Titelbild und bis zu 4 Screenshots, dazu die passende Twitch-Kategorie. Ein erneuter Import aktualisiert alles,
/// außer einer von Hand gesetzten Twitch-Kategorie.
/// </summary>
public sealed class SteamImporter(
    SteamStoreClient steam,
    TwitchCategories twitch,
    AppDbContext db,
    TimeProvider time,
    IOptions<SteamOptions> options,
    PubPotMetrics metrics,
    ILogger<SteamImporter> log)
{
    public async Task<SteamImportResult> ImportAsync(long appId, CancellationToken ct)
    {
        SteamImportResult result;
        try
        {
            result = await ImportCoreAsync(appId, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Steam-Import von {AppId} fehlgeschlagen ({Error}).", appId, ex.GetType().Name);
            result = SteamImportResult.Failed;
        }

        metrics.SteamImport(result);
        return result;
    }

    /// <summary>Mehrere Spiele nacheinander, mit Pause dazwischen (Limit von Steam).</summary>
    public async Task<IReadOnlyList<(long AppId, SteamImportResult Result)>> ImportManyAsync(
        IReadOnlyList<long> appIds, CancellationToken ct)
    {
        var results = new List<(long, SteamImportResult)>();
        foreach (var appId in appIds.Distinct())
        {
            if (results.Count > 0 && options.Value.DelayBetweenApps > TimeSpan.Zero)
            {
                await Task.Delay(options.Value.DelayBetweenApps, time, ct);
            }

            results.Add((appId, await ImportAsync(appId, ct)));
        }

        return results;
    }

    private async Task<SteamImportResult> ImportCoreAsync(long appId, CancellationToken ct)
    {
        var (status, german) = await steam.GetAppAsync(appId, "german", ct);
        if (status != SteamLookup.Found)
        {
            return status == SteamLookup.NotFound ? SteamImportResult.NotFound : SteamImportResult.Failed;
        }

        // Nur Spiele: keine DLCs, Soundtracks, Demos oder Software.
        if (german!.Type != "game")
        {
            return SteamImportResult.NotAGame;
        }

        var (statusEn, english) = await steam.GetAppAsync(appId, "english", ct);
        if (statusEn != SteamLookup.Found)
        {
            return SteamImportResult.Failed;
        }

        var images = await DownloadImagesAsync(german, appId, ct);
        var game = await db.SteamGames.Include(g => g.Images).SingleOrDefaultAsync(g => g.AppId == appId, ct);
        var isNew = game is null;
        var now = time.GetUtcNow();
        game ??= new SteamGame { AppId = appId, Name = "", ImportedAt = now };

        game.Name = Limit(english!.Name, 200)!;
        game.ShortDescriptionDe = Limit(german.ShortDescription, 2000);
        game.ShortDescriptionEn = Limit(english.ShortDescription, 2000);
        game.GenresDe = Limit(Join(german.Genres), 500);
        game.GenresEn = Limit(Join(english.Genres), 500);
        game.Developers = Limit(Join(english.Developers), 500);
        game.Publishers = Limit(Join(english.Publishers), 500);
        game.ReleaseDate = Limit(german.ReleaseDate, 100);
        game.ComingSoon = german.ComingSoon;
        game.IsFree = german.IsFree;
        game.PriceCents = german.IsFree ? null : german.PriceCents;
        game.Currency = german.IsFree || german.PriceCents is null ? null : Limit(german.Currency, 3);
        game.Recommendations = german.Recommendations;
        game.Website = german.Website is { } site && Uri.TryCreate(site, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? Limit(site, 500) : null;
        game.UpdatedAt = now;

        // Eine von Hand gesetzte Kategorie bleibt. Sonst über den englischen Namen suchen (so heißen Kategorien bei Twitch).
        if (game.TwitchCategoryId is null && await FindCategoryAsync(game.Name, ct) is { } category)
        {
            game.TwitchCategoryId = category.Id;
            game.TwitchCategoryName = Limit(category.Name, 200);
        }

        // Bilder nur ersetzen, wenn neue da sind: Ein kurzer Ausfall der Bild-Server löscht keine vorhandenen.
        if (images.Count > 0)
        {
            db.SteamGameImages.RemoveRange(game.Images);
            game.Images.Clear();
            game.Images.AddRange(images);
            // Ausdrücklich als neu markieren: Die IDs vergeben wir selbst (Guid v7). EF hielte Bilder mit gesetzter ID
            // in einer bestehenden Liste sonst für vorhandene Zeilen und versuchte ein UPDATE.
            db.SteamGameImages.AddRange(images);
        }

        if (isNew)
        {
            db.SteamGames.Add(game);
        }

        await db.SaveChangesAsync(ct);
        log.LogInformation("Steam-Spiel {AppId} {Action} ({Images} Bilder).", appId, isNew ? "importiert" : "aktualisiert", images.Count);
        return isNew ? SteamImportResult.Imported : SteamImportResult.Updated;
    }

    private async Task<List<SteamGameImage>> DownloadImagesAsync(SteamAppDetails details, long appId, CancellationToken ct)
    {
        var images = new List<SteamGameImage>();
        if (await steam.DownloadImageAsync(details.HeaderImage, ct) is { } header)
        {
            images.Add(new SteamGameImage { AppId = appId, Kind = SteamImageKind.Header, Position = 0, ContentType = header.ContentType, Data = header.Data });
        }

        var position = 0;
        foreach (var url in details.Screenshots)
        {
            if (position >= options.Value.MaxScreenshots)
            {
                break;
            }

            if (await steam.DownloadImageAsync(url, ct) is { } shot)
            {
                images.Add(new SteamGameImage { AppId = appId, Kind = SteamImageKind.Screenshot, Position = position++, ContentType = shot.ContentType, Data = shot.Data });
            }
        }

        return images;
    }

    private async Task<TwitchCategory?> FindCategoryAsync(string name, CancellationToken ct)
    {
        if (!twitch.IsEnabled)
        {
            return null;
        }

        try
        {
            return await twitch.FindByNameAsync(name, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            // Ohne Kategorie weiter: Sie lässt sich später von Hand setzen.
            log.LogWarning("Twitch-Kategorie nicht abrufbar ({Error}).", ex.GetType().Name);
            return null;
        }
    }

    private static string? Join(IReadOnlyList<string> values) => values.Count == 0 ? null : string.Join(", ", values);

    private static string? Limit(string? value, int max) => value is null || value.Length <= max ? value : value[..max];

    /// <summary>Preis für die Anzeige, z. B. „13,99 €“. Ohne Preis <c>null</c>.</summary>
    public static string? FormatPrice(int? cents, string? currency, CultureInfo culture) =>
        cents is not { } value ? null
        : (value / 100m).ToString("0.00", culture) + " " + (currency == "EUR" ? "€" : currency);
}

/// <summary>
/// Spiele von der Kommandozeile laden, z. B. als Testdaten:
/// <c>dotnet run --project src/PubPot.Web -- import-steam 730 570</c> oder im Container
/// <c>docker compose exec web dotnet PubPot.Web.dll import-steam 730 570</c>.
/// </summary>
public static class SteamImportCommand
{
    public const string Name = "import-steam";

    public static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, TextWriter output, CancellationToken ct)
    {
        var ids = new List<long>();
        foreach (var arg in args)
        {
            if (!SteamAppIds.TryParse(arg, out var id))
            {
                output.WriteLine($"Keine App-ID und kein Steam-Link: {arg}");
                return 2;
            }

            ids.Add(id);
        }

        if (ids.Count == 0)
        {
            output.WriteLine("Aufruf: import-steam <App-ID oder Steam-Link> …   Beispiel: import-steam 730 570 413150");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        var importer = scope.ServiceProvider.GetRequiredService<SteamImporter>();
        var results = await importer.ImportManyAsync(ids, ct);
        foreach (var (appId, result) in results)
        {
            output.WriteLine($"{appId}: {SteamAppIds.Describe(result)}");
        }

        return results.All(r => r.Result is SteamImportResult.Imported or SteamImportResult.Updated) ? 0 : 1;
    }
}

/// <summary>Eingaben wie „730“ oder „https://store.steampowered.com/app/730/…“.</summary>
public static class SteamAppIds
{
    public const int MaxPerRequest = 10;

    public static bool TryParse(string? input, out long appId)
    {
        appId = 0;
        var text = input?.Trim();
        return !string.IsNullOrEmpty(text)
            && ((long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out appId) && appId is > 0 and < 10_000_000_000)
                || Signups.SteamLink.TryParse(text, out appId));
    }

    /// <summary>Mehrere Eingaben, getrennt durch Leerzeichen, Komma oder Zeilenumbruch.</summary>
    public static (List<long> Ids, List<string> Invalid) ParseMany(string? input)
    {
        var ids = new List<long>();
        var invalid = new List<string>();
        foreach (var part in (input ?? "").Split([' ', ',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParse(part, out var id))
            {
                ids.Add(id);
            }
            else
            {
                invalid.Add(part);
            }
        }

        return ([.. ids.Distinct()], invalid);
    }

    public static string Describe(SteamImportResult result) => result switch
    {
        SteamImportResult.Imported => "importiert",
        SteamImportResult.Updated => "aktualisiert",
        SteamImportResult.NotFound => "bei Steam nicht gefunden",
        SteamImportResult.NotAGame => "kein Spiel (z. B. DLC oder Soundtrack)",
        _ => "fehlgeschlagen (Steam nicht erreichbar oder Antwort unbrauchbar)",
    };
}
