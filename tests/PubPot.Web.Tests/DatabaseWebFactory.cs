using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PubPot.Web.Data;
using PubPot.Web.Email;
using Testcontainers.PostgreSql;

namespace PubPot.Web.Tests;

/// <summary>
/// Startet die Web-App gegen ein echtes PostgreSQL 16 in Docker (Testcontainers).
/// Der Container läuft einmal pro Testlauf, Testcontainers räumt ihn danach automatisch weg.
/// Vor jedem Test leert <see cref="ResetAsync"/> die Tabellen, damit Tests sich nicht gegenseitig beeinflussen.
/// Mails landen in <see cref="Mail"/> statt bei einem echten Mailserver.
/// </summary>
public sealed class DatabaseWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16.16").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    /// <summary>Worker-Datenbank „twitch“, als Superuser (zum Anlegen und Befüllen in Tests).</summary>
    public string TwitchAdminConnectionString =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "twitch" }.ConnectionString;

    /// <summary>Wie in Compose: die Web-App liest die Worker-Daten als Benutzer „pubpot“, nur mit SELECT (E-067).</summary>
    public string TwitchReaderConnectionString =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "twitch", Username = "pubpot", Password = TwitchReaderPassword }.ConnectionString;

    private const string TwitchReaderPassword = "pubpot-test";

    public FakeEmailTransport Mail { get; } = new();

    /// <summary>Nachgebautes Twitch: Der Login für Creator ist in diesen Tests an (Schritt 8.2).</summary>
    public FakeTwitch Twitch { get; } = new();

    /// <summary>Nachgebauter Steam-Shop für den Import von Spielen (Schritt 8.4).</summary>
    public FakeSteam Steam { get; } = new();

    /// <summary>Nachgebautes „Mit Steam anmelden“: Der Login für Entwickler ist in diesen Tests an (Schritt 13.1).</summary>
    public FakeSteamLogin SteamLogin { get; } = new();

    /// <summary>Log-Einträge der App, nur zwischen <c>Logs.Start()</c> und <c>Logs.Stop()</c>.</summary>
    public LogCapture Logs { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await CreateTwitchDatabaseAsync();

        // Schema wie in Produktion über die EF-Migrationen anlegen (nicht EnsureCreated),
        // damit die Tests auch die Migrationen selbst prüfen.
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("ConnectionStrings:Twitch", TwitchReaderConnectionString);
        TestSettings.Apply(builder);
        Twitch.UseIn(builder);
        Steam.UseIn(builder);
        SteamLogin.UseIn(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailTransport>(Mail);
            services.AddTransient<IStartupFilter, FakeLocalPort>();
        });
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
    }

    /// <summary>Leert alle Tabellen und den Fake-Mailversand.</summary>
    public async Task ResetAsync()
    {
        Mail.Reset();
        Twitch.Reset();
        Steam.Reset();
        SteamLogin.Reset();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE signups, signup_confirmations, outbox_emails, steam_games, steam_game_images, developer_accounts CASCADE");
        await using var twitch = new NpgsqlConnection(TwitchAdminConnectionString);
        await twitch.OpenAsync();
        await ExecAsync(twitch, "TRUNCATE stream_samples, snapshots");
    }

    /// <summary>
    /// Worker-Datenbank wie in Compose: Benutzer „pubpot“ (sonst legt ihn das Init-Skript an), Datenbank „twitch“,
    /// dann genau die SQL-Dateien aus deploy/db/twitch, die auch migrate-twitch einspielt.
    /// </summary>
    private async Task CreateTwitchDatabaseAsync()
    {
        await using (var server = new NpgsqlConnection(ConnectionString))
        {
            await server.OpenAsync();
            await ExecAsync(server, $"CREATE ROLE pubpot LOGIN PASSWORD '{TwitchReaderPassword}'");
            await ExecAsync(server, "CREATE DATABASE twitch");
            await ExecAsync(server, "REVOKE ALL ON DATABASE twitch FROM PUBLIC");
        }

        await using var twitch = new NpgsqlConnection(TwitchAdminConnectionString);
        await twitch.OpenAsync();
        // Legt sonst migrate.sh an, das hier nicht läuft (die SQL-Dateien selbst sind dieselben).
        await ExecAsync(twitch, "CREATE TABLE schema_migrations (version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())");
        foreach (var file in Directory.GetFiles(Path.Combine(TestSupport.RepoRoot, "deploy", "db", "twitch"), "*.sql").Order(StringComparer.Ordinal))
        {
            await ExecAsync(twitch, await File.ReadAllTextAsync(file));
        }
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Eine Probe des Workers: Kanal mit Spiel und Zuschauerzahl zu einem Zeitpunkt.</summary>
    public sealed record StreamSample(DateTimeOffset At, string UserId, string Login, string GameId, string GameName, int Viewers, string StreamId = "s1");

    /// <summary>Proben in die Worker-Datenbank schreiben, eine Runde (snapshot) pro Zeitpunkt.</summary>
    public async Task AddStreamSamplesAsync(params StreamSample[] samples)
    {
        await using var twitch = new NpgsqlConnection(TwitchAdminConnectionString);
        await twitch.OpenAsync();
        foreach (var round in samples.GroupBy(s => s.At))
        {
            await using var snapshot = new NpgsqlCommand(
                "INSERT INTO snapshots (taken_at, stream_count, viewer_sum, pages, duration_ms, complete, filter) VALUES ($1, $2, $3, 1, 100, true, 'test') RETURNING id",
                twitch);
            snapshot.Parameters.AddWithValue(round.Key);
            snapshot.Parameters.AddWithValue(round.Count());
            snapshot.Parameters.AddWithValue((long)round.Sum(s => s.Viewers));
            var id = (long)(await snapshot.ExecuteScalarAsync())!;
            foreach (var s in round)
            {
                await using var insert = new NpgsqlCommand(
                    "INSERT INTO stream_samples VALUES ($1, $2, $3, $4, $5, $6, $7, 'de', $8, $9)", twitch);
                insert.Parameters.AddWithValue(id);
                insert.Parameters.AddWithValue(s.At);
                insert.Parameters.AddWithValue(s.StreamId);
                insert.Parameters.AddWithValue(s.UserId);
                insert.Parameters.AddWithValue(s.Login);
                insert.Parameters.AddWithValue(s.GameId);
                insert.Parameters.AddWithValue(s.GameName);
                insert.Parameters.AddWithValue(s.Viewers);
                insert.Parameters.AddWithValue(s.At.AddHours(-1));
                await insert.ExecuteNonQueryAsync();
            }
        }
    }

    /// <summary>Führt Code mit einem frischen DbContext aus, z. B. um in Tests die Datenbank zu prüfen.</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Holt einen Dienst aus einem frischen Scope (z. B. den OutboxProcessor) und führt Code damit aus.</summary>
    public async Task<T> WithServiceAsync<TService, T>(Func<TService, Task<T>> action)
        where TService : notnull
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>Alle Test-Klassen mit [Collection("Database")] teilen sich einen Postgres-Container.</summary>
[CollectionDefinition("Database")]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseWebFactory>;
