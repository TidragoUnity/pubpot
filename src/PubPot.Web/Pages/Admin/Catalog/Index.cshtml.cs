using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;

namespace PubPot.Web.Pages.Admin.Catalog;

/// <summary>
/// Katalog-Vorschau als Kacheln wie im Steam-Shop (Schritt 8.5, E-066). Nur im Admin-Bereich (F-030): Die Spiele
/// machen nicht wirklich mit, die Seite ist ein Entwurf für die Gestaltung der späteren Spieleseiten (I-04).
/// </summary>
public sealed class IndexModel(AppDbContext db) : PageModel
{
    public sealed record Tile(
        long AppId,
        string Name,
        string? Genres,
        string? ReleaseDate,
        bool ComingSoon,
        bool IsFree,
        int? PriceCents,
        string? Currency,
        string? Description,
        string? TwitchCategoryName,
        Guid? HeaderImageId,
        int DeveloperSignups,
        int TestCreators);

    public IReadOnlyList<Tile> Tiles { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) =>
        Tiles = await db.SteamGames.AsNoTracking()
            .OrderBy(g => g.Name)
            .Select(g => new Tile(
                g.AppId, g.Name, g.GenresDe, g.ReleaseDate, g.ComingSoon, g.IsFree, g.PriceCents, g.Currency,
                g.ShortDescriptionDe, g.TwitchCategoryName,
                g.Images.Where(i => i.Kind == SteamImageKind.Header).Select(i => (Guid?)i.Id).FirstOrDefault(),
                db.Signups.OfType<DeveloperSignup>().Count(d => d.SteamAppId == g.AppId),
                db.CatalogTestCreators.Count(c => c.AppId == g.AppId)))
            .ToListAsync(ct);
}
