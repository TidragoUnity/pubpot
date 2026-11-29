using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Creators;

/// <summary>
/// Vorschau der Creator-Übersicht für einen beliebigen Kanal aus den Worker-Daten (Schritt 8.6, E-067): echte
/// Zuschauerzahlen pro Spiel, dazu eine Beispielrechnung für Einnahmen. So lässt sich die Übersicht ohne eigenen
/// Stream ausprobieren.
/// </summary>
public sealed class IndexModel(CreatorStats stats, AppDbContext db) : PageModel
{
    /// <summary>Spiel eines Kanals mit Beispiel-Einnahme, falls das Spiel im Katalog einen Preis hat.</summary>
    public sealed record GameRow(GameStats Stats, long? CatalogAppId, double ShareOfGame, decimal? ExampleEarnings);

    public sealed record SignupRef(Guid Id, string Name);

    /// <summary>Login-Name des Kanals, z. B. <c>kim_streamt</c> (wie in twitch.tv/…).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Login { get; set; }

    public bool Enabled => stats.IsEnabled;

    public StatsStatus Status { get; private set; } = StatsStatus.NoData;

    public ChannelStats? Channel { get; private set; }

    public IReadOnlyList<GameRow> Games { get; private set; } = [];

    public IReadOnlyList<(string Login, double ViewerHours)> TopChannels { get; private set; } = [];

    public SignupRef? Signup { get; private set; }

    public decimal ExampleTotal => Games.Sum(g => g.ExampleEarnings ?? 0);

    public async Task OnGetAsync(CancellationToken ct)
    {
        TopChannels = await stats.TopChannelsAsync(20, ct);
        var login = Login?.Trim();
        if (string.IsNullOrEmpty(login) || login.Length > 50)
        {
            return;
        }

        (Status, Channel) = await stats.ForLoginAsync(login, ct);
        if (Channel is null)
        {
            return;
        }

        // Spiele im Katalog: über die Twitch-Kategorie (8.4). Nur dort gibt es einen Preis für die Beispielrechnung.
        var gameIds = Channel.Games.Select(g => g.GameId).ToList();
        var catalog = await db.SteamGames.AsNoTracking()
            .Where(g => g.TwitchCategoryId != null && gameIds.Contains(g.TwitchCategoryId))
            .Select(g => new { g.AppId, g.TwitchCategoryId, g.IsFree, g.PriceCents })
            .ToListAsync(ct);
        var totals = await stats.GameViewerHoursAsync(gameIds, ct);
        Games = [.. Channel.Games.Select(game =>
        {
            var match = catalog.FirstOrDefault(c => c.TwitchCategoryId == game.GameId);
            var share = totals.TryGetValue(game.GameId, out var total) && total > 0 ? game.ViewerHours / total : 0;
            var pot = match is { IsFree: false } ? PotExample.For(match.PriceCents) : null;
            return new GameRow(game, match?.AppId, share, pot is null ? null : Math.Round(pot.Pot * (decimal)share, 2));
        })];

        var channelId = Channel.UserId;
        Signup = await db.Signups.OfType<CreatorSignup>().AsNoTracking()
            .Where(c => c.TwitchUserId == channelId)
            .Select(c => new SignupRef(c.Id, c.Name))
            .SingleOrDefaultAsync(ct);
    }
}
