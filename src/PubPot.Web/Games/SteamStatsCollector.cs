using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Monitoring;

namespace PubPot.Web.Games;

/// <summary>Einstellungen für das Sammeln von Steam-Zahlen (Abschnitt "SteamStats", Schritt 11.1, E-075).</summary>
public sealed class SteamStatsOptions
{
    public const string SectionName = "SteamStats";

    public bool Enabled { get; set; } = true;

    /// <summary>Abstand zwischen zwei Runden. Bei einigen Dutzend Spielen weit unter den Grenzen von Steam.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Pause zwischen zwei Anfragen an Steam, damit eine Runde nie als Spitze ankommt.</summary>
    public TimeSpan DelayBetweenRequests { get; set; } = TimeSpan.FromSeconds(0.5);
}

/// <summary>Ergebnis einer Runde: gespeicherte Spielerzahlen und Reviews, fehlgeschlagene Anfragen.</summary>
public sealed record SteamStatsResult(int Games, int Players, int Reviews, int Failed);

/// <summary>Art einer Abfrage bei Steam, für die Metriken.</summary>
public enum SteamPollKind
{
    Players,
    Reviews,
}

/// <summary>
/// Eine Runde: Für jedes Katalogspiel die aktuelle Spielerzahl, dazu einmal am Tag (UTC) die Zahl der Reviews
/// (Schritt 11.1, E-075). Fällt eine Anfrage aus, geht es mit dem nächsten Spiel weiter.
/// </summary>
public sealed class SteamStatsCollector(
    AppDbContext db,
    SteamStoreClient steam,
    TimeProvider time,
    IOptions<SteamStatsOptions> options,
    PubPotMetrics metrics,
    ILogger<SteamStatsCollector> log)
{
    public async Task<SteamStatsResult> RunAsync(CancellationToken ct)
    {
        var takenAt = time.GetUtcNow();
        var today = DateOnly.FromDateTime(takenAt.UtcDateTime);
        var appIds = await db.SteamGames.AsNoTracking().OrderBy(g => g.AppId).Select(g => g.AppId).ToListAsync(ct);
        var reviewedToday = (await db.SteamReviewCounts.AsNoTracking().Where(r => r.Day == today)
            .Select(r => r.AppId).ToListAsync(ct)).ToHashSet();

        int players = 0, reviews = 0, failed = 0, succeeded = 0;
        var first = true;
        foreach (var appId in appIds)
        {
            if (!first)
            {
                await Task.Delay(options.Value.DelayBetweenRequests, time, ct);
            }

            first = false;
            var count = await PollAsync(SteamPollKind.Players, appId, c => steam.GetCurrentPlayersAsync(appId, c), ct);
            Count(count.Status);
            if (count is { Status: SteamLookup.Found, Value: { } p })
            {
                db.SteamPlayerSamples.Add(new SteamPlayerSample { AppId = appId, TakenAt = takenAt, Players = p });
                players++;
            }

            if (reviewedToday.Contains(appId))
            {
                continue;
            }

            await Task.Delay(options.Value.DelayBetweenRequests, time, ct);
            var total = await PollAsync(SteamPollKind.Reviews, appId, c => steam.GetReviewCountAsync(appId, c), ct);
            Count(total.Status);
            if (total is { Status: SteamLookup.Found, Value: { } r })
            {
                db.SteamReviewCounts.Add(new SteamReviewCount { AppId = appId, Day = today, Total = r });
                // Der Katalog zeigt die Zahl auch, so bleibt sie aktuell, ohne das Spiel neu zu importieren.
                await db.SteamGames.Where(g => g.AppId == appId)
                    .ExecuteUpdateAsync(u => u.SetProperty(g => g.Recommendations, r), ct);
                reviews++;
            }
        }

        await db.SaveChangesAsync(ct);

        // Die Runde gilt als erfolgreich, wenn mindestens eine Anfrage klappte oder es nichts abzufragen gab.
        // Meldet Steam eine Stunde lang nur Fehler, löst der Alarm aus (E-075).
        if (appIds.Count == 0 || succeeded > 0)
        {
            metrics.SteamRoundSucceeded(time.GetUtcNow());
        }

        if (failed > 0)
        {
            log.LogWarning("Steam-Abfragen: {Failed} fehlgeschlagen, {Succeeded} erfolgreich ({Games} Spiele).", failed, succeeded, appIds.Count);
        }

        return new SteamStatsResult(appIds.Count, players, reviews, failed);

        void Count(SteamLookup status)
        {
            if (status == SteamLookup.Failed)
            {
                failed++;
            }
            else
            {
                succeeded++;
            }
        }
    }

    /// <summary>Eine Anfrage mit Zählung. Netzwerkfehler, Zeitüberschreitung und kaputtes JSON zählen als fehlgeschlagen.</summary>
    private async Task<(SteamLookup Status, int? Value)> PollAsync(
        SteamPollKind kind, long appId, Func<CancellationToken, Task<(SteamLookup Status, int? Value)>> request, CancellationToken ct)
    {
        (SteamLookup Status, int? Value) result;
        try
        {
            result = await request(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(ex, "Steam-Abfrage {Kind} für {AppId} fehlgeschlagen.", kind, appId);
            result = (SteamLookup.Failed, null);
        }

        metrics.SteamPoll(kind, result.Status);
        return result;
    }
}

/// <summary>Hintergrunddienst: fragt kurz nach dem Start und dann alle <see cref="SteamStatsOptions.Interval"/> ab.</summary>
public sealed class SteamStatsService(
    IServiceScopeFactory scopes,
    IOptions<SteamStatsOptions> options,
    PubPotMetrics metrics,
    TimeProvider time,
    ILogger<SteamStatsService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Ab jetzt gibt es den Zeitpunkt der letzten erfolgreichen Runde. Ausgangswert ist die Startzeit, damit der
        // Alarm die Stunde ab dem Start zählt, nicht ab „nie“ (wie beim Worker, E-052).
        metrics.SteamRoundSucceeded(time.GetUtcNow());

        // Kurz warten, damit der Start (Migrationen, Healthchecks) nicht mit den Abfragen konkurriert.
        await Task.Delay(TimeSpan.FromSeconds(60), time, stoppingToken);

        using var timer = new PeriodicTimer(options.Value.Interval, time);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SteamStatsCollector>().RunAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Steam-Runde fehlgeschlagen, nächster Versuch beim nächsten Takt.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
