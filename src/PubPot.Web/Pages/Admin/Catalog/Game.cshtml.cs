using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Catalog;

/// <summary>
/// Spieleseite im Katalog-Entwurf (Schritt 8.5, E-066): Titelbild, Texte, Screenshots, Fakten, dazu Platzhalter für
/// „Creator dabei“ (I-01) und den Pot (I-04) mit ausgedachten Zahlen, deutlich als Beispiel markiert.
/// Seit Schritt 10.1 (E-070): Test-Creator aus den Worker-Daten zuschalten, nur Kanäle aus der Twitch-Kategorie des Spiels.
/// </summary>
public sealed class GameModel(AppDbContext db, CreatorStats stats, TimeProvider time) : PageModel
{
    /// <summary>Obergrenze pro Spiel, damit die Seite übersichtlich und die Abfrage schnell bleibt.</summary>
    public const int MaxTestCreators = 50;

    public const int SuggestionCount = 20;

    /// <summary>Zugeschalteter Kanal. <see cref="Stats"/> fehlt, wenn er in der Kategorie (nicht mehr) vorkommt.</summary>
    public sealed record TestCreatorRow(string UserId, string Login, DateTimeOffset AddedAt, GameChannel? Stats);

    public sealed record ImageRef(Guid Id, SteamImageKind Kind, int Position);

    public sealed record DeveloperRef(Guid Id, string Studio, string GameTitle, bool Confirmed);

    [BindProperty(SupportsGet = true)]
    public long AppId { get; set; }

    public SteamGame Game { get; private set; } = null!;

    public Guid? HeaderImageId { get; private set; }

    public IReadOnlyList<Guid> Screenshots { get; private set; } = [];

    /// <summary>Entwickler-Anmeldungen mit dieser Steam-App-ID.</summary>
    public IReadOnlyList<DeveloperRef> Developers { get; private set; } = [];

    public PotExample? Pot { get; private set; }

    public ParticipationExample Participation => ParticipationExample.Default;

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

    /// <summary>Zurück zur Spieleseite (Post/Redirect/Get). Die Adresse besteht nur aus Zahl und festem Code.</summary>
    private RedirectResult Back(string result) => Redirect($"/admin/catalog/{AppId}?result={result}#test-creators");

    private async Task LoadTestCreatorsAsync(string? category, CancellationToken ct)
    {
        var saved = await db.CatalogTestCreators.AsNoTracking().Where(c => c.AppId == AppId)
            .OrderBy(c => c.AddedAt).ThenBy(c => c.TwitchLogin)
            .ToListAsync(ct);
        if (category is null)
        {
            TestCreators = [.. saved.Select(c => new TestCreatorRow(c.TwitchUserId, c.TwitchLogin, c.AddedAt, null))];
            return;
        }

        var numbers = (await stats.ChannelsInGameAsync(category, [.. saved.Select(c => c.TwitchUserId)], ct))
            .ToDictionary(c => c.UserId, StringComparer.Ordinal);
        TestCreators = [.. saved.Select(c => new TestCreatorRow(c.TwitchUserId, c.TwitchLogin, c.AddedAt, numbers.GetValueOrDefault(c.TwitchUserId)))];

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
