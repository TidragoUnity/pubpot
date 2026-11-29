using Microsoft.EntityFrameworkCore;
using PubPot.Web.Admin;
using PubPot.Web.Data;

namespace PubPot.Web.Games;

/// <summary>
/// Liefert die kopierten Steam-Bilder aus der Datenbank, vorerst nur für den Admin-Bereich (F-030, E-065).
/// Der Pfad liegt unter /admin: Dort greifen 404 ohne Admin-Passwort, no-store und noindex (UseAdminGate).
/// </summary>
public static class GameImageEndpoint
{
    public const string PathPrefix = "/admin/games/images/";

    public static void MapGameImages(this IEndpointRouteBuilder app) =>
        app.MapGet(PathPrefix + "{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
                await db.SteamGameImages.AsNoTracking().Where(i => i.Id == id)
                    .Select(i => new { i.ContentType, i.Data }).SingleOrDefaultAsync(ct) is { } image
                    ? Results.File(image.Data, image.ContentType)
                    : Results.NotFound())
            .RequireAuthorization(AdminAuth.Policy);

    public static string Url(Guid imageId) => PathPrefix + imageId;
}
