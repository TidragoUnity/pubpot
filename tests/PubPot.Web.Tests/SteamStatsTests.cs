using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PubPot.Web.Data;
using PubPot.Web.Games;
using PubPot.Web.Monitoring;
using static PubPot.Web.Tests.TestSupport;

namespace PubPot.Web.Tests;

/// <summary>
/// Spielerzahlen und Reviews von Steam sammeln (Schritt 11.1, E-075). Die Runde läuft hier von Hand mit einer
/// Test-Uhr, der Hintergrunddienst ist in Tests aus. Steam ist nachgebaut (<see cref="FakeSteam"/>).
/// </summary>
[Collection("Database")]
public sealed class SteamStatsTests(DatabaseWebFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly TestClock _clock = new(T0);

    private FakeSteam Steam => factory.Steam;

    public async ValueTask InitializeAsync()
    {
        await factory.ResetAsync();
        await factory.WithServiceAsync<SteamImporter, int>(async i => (await i.ImportManyAsync([730, 413150], Ct)).Count);
        Steam.Players[730] = 69_203;
        Steam.Players[413150] = 21_000;
        Steam.Reviews[730] = 900_000;
        Steam.Requests.Clear();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<SteamStatsResult> RunAsync()
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var collector = new SteamStatsCollector(
            services.GetRequiredService<AppDbContext>(),
            services.GetRequiredService<SteamStoreClient>(),
            _clock,
            services.GetRequiredService<IOptions<SteamStatsOptions>>(),
            services.GetRequiredService<PubPotMetrics>(),
            NullLogger<SteamStatsCollector>.Instance);
        return await collector.RunAsync(Ct);
    }

    private async Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> query) =>
        await factory.WithServiceAsync<AppDbContext, T>(query);

    private int ReviewRequests() => Steam.Requests.Count(r => r.Contains("filters=recommendations", StringComparison.Ordinal));

    [Fact]
    public async Task Round_saves_players_for_every_game_and_reviews_once_per_day()
    {
        var first = await RunAsync();
        _clock.Advance(TimeSpan.FromMinutes(15));
        var second = await RunAsync();

        Assert.Equal(new SteamStatsResult(Games: 2, Players: 2, Reviews: 2, Failed: 0), first);
        Assert.Equal(new SteamStatsResult(Games: 2, Players: 2, Reviews: 0, Failed: 0), second);
        var samples = await DbAsync(db => db.SteamPlayerSamples.OrderBy(s => s.TakenAt).ThenBy(s => s.AppId).ToListAsync(Ct));
        Assert.Equal(
            [(730L, T0, 69_203), (413150L, T0, 21_000), (730L, T0.AddMinutes(15), 69_203), (413150L, T0.AddMinutes(15), 21_000)],
            samples.Select(s => (s.AppId, s.TakenAt, s.Players)));
        Assert.Equal(2, ReviewRequests()); // am selben Tag nur einmal

        // Am nächsten Tag (UTC) wieder. Die Zahl im Katalog bleibt aktuell.
        Steam.Reviews[730] = 900_500;
        _clock.Advance(TimeSpan.FromDays(1));
        await RunAsync();
        var reviews = await DbAsync(db => db.SteamReviewCounts.Where(r => r.AppId == 730).OrderBy(r => r.Day).ToListAsync(Ct));
        Assert.Equal([(new DateOnly(2026, 11, 30), 900_000), (new DateOnly(2026, 12, 1), 900_500)], reviews.Select(r => (r.Day, r.Total)));
        Assert.Equal(12_345, (await DbAsync(db => db.SteamReviewCounts.SingleAsync(r => r.AppId == 413150 && r.Day == new DateOnly(2026, 11, 30), Ct))).Total);
        Assert.Equal(900_500, (await DbAsync(db => db.SteamGames.SingleAsync(g => g.AppId == 730, Ct))).Recommendations);
    }

    [Fact]
    public async Task Games_without_numbers_store_nothing_and_count_as_no_data()
    {
        using var polls = new MetricCollector<long>(factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.steam.polls");
        Steam.Players.TryRemove(413150, out _);
        Steam.Reviews[413150] = null; // Steam liefert dann ein leeres Array statt eines Objekts

        var result = await RunAsync();

        Assert.Equal(new SteamStatsResult(Games: 2, Players: 1, Reviews: 1, Failed: 0), result);
        Assert.False(await DbAsync(db => db.SteamPlayerSamples.AnyAsync(s => s.AppId == 413150, Ct)));
        Assert.False(await DbAsync(db => db.SteamReviewCounts.AnyAsync(r => r.AppId == 413150, Ct)));
        Assert.Equal(
            ["players/no_data", "players/ok", "reviews/no_data", "reviews/ok"],
            polls.GetMeasurementSnapshot().Select(m => $"{m.Tags["kind"]}/{m.Tags["result"]}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Steam_down_counts_failures_and_keeps_the_time_of_the_last_success()
    {
        var meters = factory.Services.GetRequiredService<IMeterFactory>();
        var metrics = factory.Services.GetRequiredService<PubPotMetrics>();
        using var polls = new MetricCollector<long>(meters, PubPotMetrics.MeterName, "pubpot.steam.polls");
        using var lastSuccess = new MetricCollector<double>(meters, PubPotMetrics.MeterName, "pubpot.steam.last_success.time");
        metrics.SteamRoundSucceeded(T0.AddHours(-1));
        Steam.PlayersDown = true;
        Steam.StoreDown = true;

        var failed = await RunAsync();
        lastSuccess.RecordObservableInstruments();

        Assert.Equal(new SteamStatsResult(Games: 2, Players: 0, Reviews: 0, Failed: 4), failed);
        Assert.Equal(0, await DbAsync(db => db.SteamPlayerSamples.CountAsync(Ct)));
        Assert.All(polls.GetMeasurementSnapshot(), m => Assert.Equal("failed", m.Tags["result"]));
        Assert.Equal(T0.AddHours(-1).ToUnixTimeSeconds(), lastSuccess.LastMeasurement!.Value);

        // Klappt wieder eine Abfrage, gilt die Runde als erfolgreich.
        Steam.PlayersDown = false;
        _clock.Advance(TimeSpan.FromMinutes(15));
        await RunAsync();
        lastSuccess.RecordObservableInstruments();
        Assert.Equal(T0.AddMinutes(15).ToUnixTimeSeconds(), lastSuccess.LastMeasurement!.Value);
    }

    [Fact]
    public async Task Empty_catalog_is_a_success_without_requests()
    {
        await DbAsync(db => db.SteamGames.ExecuteDeleteAsync(Ct));
        using var lastSuccess = new MetricCollector<double>(
            factory.Services.GetRequiredService<IMeterFactory>(), PubPotMetrics.MeterName, "pubpot.steam.last_success.time");

        var result = await RunAsync();
        lastSuccess.RecordObservableInstruments();

        Assert.Equal(new SteamStatsResult(0, 0, 0, 0), result);
        Assert.Empty(Steam.Requests);
        Assert.Equal(T0.ToUnixTimeSeconds(), lastSuccess.LastMeasurement!.Value);
    }

    [Fact]
    public async Task Deleting_a_game_deletes_its_numbers()
    {
        await RunAsync();

        await DbAsync(db => db.SteamGames.Where(g => g.AppId == 730).ExecuteDeleteAsync(Ct));

        Assert.Equal([413150L], await DbAsync(db => db.SteamPlayerSamples.Select(s => s.AppId).Distinct().ToListAsync(Ct)));
        Assert.Equal([413150L], await DbAsync(db => db.SteamReviewCounts.Select(r => r.AppId).ToListAsync(Ct)));
    }

    [Fact]
    public async Task Only_app_ids_go_to_steam()
    {
        await RunAsync();

        Assert.Equal(
            [
                FakeSteam.PlayersApiUrl + "?appid=730",
                FakeSteam.StoreApiUrl + "?appids=730&filters=recommendations",
                FakeSteam.PlayersApiUrl + "?appid=413150",
                FakeSteam.StoreApiUrl + "?appids=413150&filters=recommendations",
            ],
            Steam.Requests);
    }
}
