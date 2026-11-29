using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Catalog;

/// <summary>
/// Spieleseite im Katalog-Entwurf (Schritt 8.5, E-066): Titelbild, Texte, Screenshots, Fakten, dazu Platzhalter für
/// „Creator dabei“ (I-01) und den Pot (I-04) mit ausgedachten Zahlen, deutlich als Beispiel markiert.
/// </summary>
public sealed class GameModel(AppDbContext db) : PageModel
{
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
        return Page();
    }
}
