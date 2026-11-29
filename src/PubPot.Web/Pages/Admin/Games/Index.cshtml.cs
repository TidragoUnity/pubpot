using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Games;

/// <summary>
/// Spiele von Steam laden und verwalten (Schritt 8.4, E-065): App-ID oder Steam-Link eingeben, aktualisieren,
/// Twitch-Kategorie korrigieren, löschen. Die Übersicht als Katalog folgt in 8.5.
/// </summary>
public sealed class IndexModel(AppDbContext db, SteamImporter importer, TwitchCategories twitch) : PageModel
{
    public sealed record GameRow(
        long AppId,
        string Name,
        string? Genres,
        string? ReleaseDate,
        bool IsFree,
        int? PriceCents,
        string? Currency,
        string? TwitchCategoryId,
        string? TwitchCategoryName,
        DateTimeOffset UpdatedAt,
        Guid? HeaderImageId,
        int Screenshots);

    /// <summary>Eingabe: App-IDs oder Steam-Links, getrennt durch Leerzeichen, Komma oder Zeilenumbruch.</summary>
    [BindProperty]
    public string? Ids { get; set; }

    [BindProperty]
    public long AppId { get; set; }

    [BindProperty]
    public string? CategoryId { get; set; }

    /// <summary>Ergebnis nach Post/Redirect/Get, z. B. <c>730.imported,570.not_found</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Result { get; set; }

    public IReadOnlyList<GameRow> Games { get; private set; } = [];

    public IReadOnlyList<string> Messages { get; private set; } = [];

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public bool TwitchEnabled => twitch.IsEnabled;

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostImportAsync(CancellationToken ct)
    {
        var (ids, invalid) = SteamAppIds.ParseMany(Ids);
        List<string> errors = [.. invalid.Select(i => $"Keine App-ID und kein Steam-Link: {i}")];
        if (ids.Count == 0 && errors.Count == 0)
        {
            errors.Add("Bitte mindestens eine App-ID oder einen Steam-Link eingeben.");
        }

        if (ids.Count > SteamAppIds.MaxPerRequest)
        {
            errors.Add($"Höchstens {SteamAppIds.MaxPerRequest} Spiele auf einmal (Limit von Steam).");
        }

        if (errors.Count > 0)
        {
            Errors = errors;
            await LoadAsync(ct);
            return Page();
        }

        var results = await importer.ImportManyAsync(ids, ct);
        return RedirectWithResult(results.Select(r => (r.AppId, Code(r.Result))));
    }

    public async Task<IActionResult> OnPostRefreshAsync(CancellationToken ct) =>
        RedirectWithResult([(AppId, Code(await importer.ImportAsync(AppId, ct)))]);

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        var deleted = await db.SteamGames.Where(g => g.AppId == AppId).ExecuteDeleteAsync(ct);
        return RedirectWithResult([(AppId, deleted > 0 ? "deleted" : "missing")]);
    }

    /// <summary>Twitch-Kategorie von Hand setzen (ID aus der Twitch-Adresse) oder mit leerem Feld entfernen.</summary>
    public async Task<IActionResult> OnPostTwitchAsync(CancellationToken ct)
    {
        var game = await db.SteamGames.SingleOrDefaultAsync(g => g.AppId == AppId, ct);
        if (game is null)
        {
            return RedirectWithResult([(AppId, "missing")]);
        }

        var id = CategoryId?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            game.TwitchCategoryId = null;
            game.TwitchCategoryName = null;
        }
        else if (id.Length > 32 || !id.All(char.IsAsciiDigit) || await twitch.FindByIdAsync(id, ct) is not { } category)
        {
            return RedirectWithResult([(AppId, "twitch_unknown")]);
        }
        else
        {
            game.TwitchCategoryId = category.Id;
            game.TwitchCategoryName = category.Name.Length > 200 ? category.Name[..200] : category.Name;
        }

        await db.SaveChangesAsync(ct);
        return RedirectWithResult([(AppId, "twitch_saved")]);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Games = await db.SteamGames.AsNoTracking()
            .OrderBy(g => g.Name)
            .Select(g => new GameRow(
                g.AppId, g.Name, g.GenresDe, g.ReleaseDate, g.IsFree, g.PriceCents, g.Currency,
                g.TwitchCategoryId, g.TwitchCategoryName, g.UpdatedAt,
                g.Images.Where(i => i.Kind == SteamImageKind.Header).Select(i => (Guid?)i.Id).FirstOrDefault(),
                g.Images.Count(i => i.Kind == SteamImageKind.Screenshot)))
            .ToListAsync(ct);

        var names = Games.ToDictionary(g => g.AppId, g => g.Name);
        Messages = [.. (Result ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('.', 2))
            .Where(p => p.Length == 2 && long.TryParse(p[0], CultureInfo.InvariantCulture, out _))
            .Take(SteamAppIds.MaxPerRequest)
            .Select(p => Describe(long.Parse(p[0], CultureInfo.InvariantCulture), p[1], names))
            .OfType<string>()];
    }

    private RedirectToPageResult RedirectWithResult(IEnumerable<(long AppId, string Code)> results) =>
        RedirectToPage(new { result = string.Join(',', results.Select(r => $"{r.AppId.ToString(CultureInfo.InvariantCulture)}.{r.Code}")) });

    private static string Code(SteamImportResult result) => result switch
    {
        SteamImportResult.Imported => "imported",
        SteamImportResult.Updated => "updated",
        SteamImportResult.NotFound => "not_found",
        SteamImportResult.NotAGame => "not_a_game",
        _ => "failed",
    };

    /// <summary>Nur bekannte Codes ergeben einen Text. Was jemand sonst in die Adresse schreibt, wird ignoriert.</summary>
    private static string? Describe(long appId, string code, Dictionary<long, string> names)
    {
        var game = names.TryGetValue(appId, out var name) ? $"{name} ({appId})" : appId.ToString(CultureInfo.InvariantCulture);
        return code switch
        {
            "imported" => $"{game}: {SteamAppIds.Describe(SteamImportResult.Imported)}",
            "updated" => $"{game}: {SteamAppIds.Describe(SteamImportResult.Updated)}",
            "not_found" => $"{game}: {SteamAppIds.Describe(SteamImportResult.NotFound)}",
            "not_a_game" => $"{game}: {SteamAppIds.Describe(SteamImportResult.NotAGame)}",
            "failed" => $"{game}: {SteamAppIds.Describe(SteamImportResult.Failed)}",
            "deleted" => $"{game}: gelöscht",
            "missing" => $"{game}: nicht (mehr) vorhanden",
            "twitch_saved" => $"{game}: Twitch-Kategorie gespeichert",
            "twitch_unknown" => $"{game}: Diese Twitch-Kategorie gibt es nicht",
            _ => null,
        };
    }
}
