using Microsoft.Extensions.Options;
using Npgsql;

namespace PubPot.Web.Creators;

/// <summary>Einstellungen für die Zuschauerzahlen (Abschnitt "CreatorStats", Schritt 8.6, E-067).</summary>
public sealed class CreatorStatsOptions
{
    public const string SectionName = "CreatorStats";

    /// <summary>
    /// Abstand der Worker-Abfragen in Minuten (wie <c>Worker__IntervalMinutes</c>). Jede Probe steht für so viel
    /// Stream-Zeit: 12 Proben im Abstand von 5 Minuten sind eine Stunde live.
    /// </summary>
    public double SampleMinutes { get; set; } = 5;
}

/// <summary>Zahlen eines Kanals zu einem Spiel (Twitch-Kategorie), aus den Proben des Workers.</summary>
public sealed record GameStats(
    string GameId,
    string GameName,
    int Streams,
    double HoursLive,
    double AverageViewers,
    int PeakViewers,
    double ViewerHours,
    DateTimeOffset LastSeen);

public sealed record ChannelStats(string UserId, string Login, IReadOnlyList<GameStats> Games)
{
    public double HoursLive => Games.Sum(g => g.HoursLive);

    public double ViewerHours => Games.Sum(g => g.ViewerHours);
}

/// <summary>Ein Kanal in einer Twitch-Kategorie (Spiel). Alle Zahlen nur aus Streams in dieser Kategorie.</summary>
public sealed record GameChannel(
    string UserId,
    string Login,
    int Streams,
    double HoursLive,
    double AverageViewers,
    int PeakViewers,
    double ViewerHours);

public enum StatsStatus
{
    Found,
    NoData,

    /// <summary>Worker-Datenbank nicht eingerichtet oder nicht erreichbar.</summary>
    Unavailable,
}

/// <summary>
/// Liest Zuschauerzahlen aus der Datenbank des Workers (Schritt 8.6, E-067), mit dem Benutzer der Web-App, der dort
/// nur <c>SELECT</c> auf <c>snapshots</c> und <c>stream_samples</c> hat. Ohne <c>ConnectionStrings:Twitch</c> ist
/// alles aus. Fehler (Datenbank weg, Rechte fehlen) ergeben „nicht verfügbar“ statt einer Fehlerseite.
/// </summary>
/// <remarks>
/// Wie in der Auswertung der Studie (<c>analysis.sql</c>): Ø-Zuschauer = Mittel aller Proben, in denen der Kanal live
/// war. Zuschauerstunden = Summe der Zuschauer je Probe mal Abstand. Beides ist die übliche Definition (TwitchTracker).
/// </remarks>
public sealed class CreatorStats : IDisposable
{
    private readonly NpgsqlDataSource? _source;
    private readonly double _sampleHours;
    private readonly ILogger<CreatorStats> _log;

    public CreatorStats(IConfiguration configuration, IOptions<CreatorStatsOptions> options, ILogger<CreatorStats> log)
    {
        _log = log;
        _sampleHours = options.Value.SampleMinutes / 60.0;
        var connectionString = configuration.GetConnectionString("Twitch");
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            // Wie bei der Hauptdatenbank: kein Kerberos, sonst eine verwirrende Meldung im schlanken Container.
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { GssEncryptionMode = GssEncryptionMode.Disable };
            _source = NpgsqlDataSource.Create(builder.ConnectionString);
        }
    }

    public bool IsEnabled => _source is not null;

    /// <summary>Zahlen zur Twitch-ID (aus dem Login, „Mein Bereich“).</summary>
    public Task<(StatsStatus Status, ChannelStats? Stats)> ForUserIdAsync(string userId, CancellationToken ct) =>
        QueryAsync(ct, async connection =>
        {
            var login = await ScalarAsync<string>(connection,
                "SELECT user_login FROM stream_samples WHERE user_id = $1 ORDER BY taken_at DESC LIMIT 1", ct, userId);
            return login is null ? null : new ChannelStats(userId, login, await GamesAsync(connection, userId, ct));
        });

    /// <summary>Zahlen zum Login-Namen (Admin-Vorschau). Gilt die zuletzt gesehene Twitch-ID mit diesem Namen.</summary>
    public Task<(StatsStatus Status, ChannelStats? Stats)> ForLoginAsync(string login, CancellationToken ct) =>
        QueryAsync(ct, async connection =>
        {
            var normalized = login.Trim().TrimStart('@').ToLowerInvariant();
            var userId = await ScalarAsync<string>(connection,
                "SELECT user_id FROM stream_samples WHERE user_login = $1 ORDER BY taken_at DESC LIMIT 1", ct, normalized);
            return userId is null ? null : new ChannelStats(userId, normalized, await GamesAsync(connection, userId, ct));
        });

    /// <summary>Kanäle mit den meisten Zuschauerstunden, zum Ausprobieren der Vorschau.</summary>
    public async Task<IReadOnlyList<(string Login, double ViewerHours)>> TopChannelsAsync(int count, CancellationToken ct)
    {
        var (_, rows) = await QueryAsync(ct, async connection =>
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT max(user_login), sum(viewer_count)
                FROM stream_samples
                GROUP BY user_id
                ORDER BY sum(viewer_count) DESC
                LIMIT $1
                """, connection);
            command.Parameters.AddWithValue(count);
            var list = new List<(string, double)>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add((reader.GetString(0), reader.GetInt64(1) * _sampleHours));
            }

            return list.Count == 0 ? null : list;
        });
        return rows ?? [];
    }

    /// <summary>Zuschauerstunden aller Kanäle pro Spiel. Grundlage der Beispielrechnung: Anteil eines Kanals am Spiel.</summary>
    public async Task<IReadOnlyDictionary<string, double>> GameViewerHoursAsync(IReadOnlyCollection<string> gameIds, CancellationToken ct)
    {
        if (gameIds.Count == 0)
        {
            return new Dictionary<string, double>();
        }

        var (_, totals) = await QueryAsync(ct, async connection =>
        {
            await using var command = new NpgsqlCommand(
                "SELECT game_id, sum(viewer_count) FROM stream_samples WHERE game_id = ANY($1) GROUP BY game_id", connection);
            command.Parameters.AddWithValue(gameIds.ToArray());
            var result = new Dictionary<string, double>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result[reader.GetString(0)] = reader.GetInt64(1) * _sampleHours;
            }

            return result;
        });
        return totals ?? new Dictionary<string, double>();
    }

    /// <summary>
    /// Kanäle, die in einer Twitch-Kategorie gestreamt haben, die meisten Zuschauerstunden zuerst (Vorschläge für
    /// Test-Creator, Schritt 10.1). Mit <paramref name="search"/> nur Kanäle, deren Name den Text enthält.
    /// </summary>
    public async Task<IReadOnlyList<GameChannel>> TopChannelsInGameAsync(string gameId, string? search, int count, CancellationToken ct)
    {
        var pattern = LikePattern(search);
        var (_, rows) = await QueryAsync(ct, connection => GameChannelsAsync(connection,
            pattern is null ? "" : "HAVING bool_or(user_login LIKE $2)",
            ct, gameId, pattern, count));
        return rows ?? [];
    }

    /// <summary>Zahlen bestimmter Kanäle in einer Twitch-Kategorie (zugeschaltete Test-Creator). Kanäle ohne Proben fehlen.</summary>
    public async Task<IReadOnlyList<GameChannel>> ChannelsInGameAsync(string gameId, IReadOnlyCollection<string> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var (_, rows) = await QueryAsync(ct, connection => GameChannelsAsync(connection,
            "HAVING user_id = ANY($2)", ct, gameId, userIds.ToArray(), userIds.Count));
        return rows ?? [];
    }

    /// <summary>
    /// Zuschauerstunden mit Abnahmekurve (I-06, Schritt 10.3, E-072): Jede Probe zählt mit dem Wert der Stunde, in der
    /// der Kanal mit diesem Spiel gerade ist. Seine bisherige Zeit in der Kategorie zählt mit, über alle Streams.
    /// <paramref name="weights"/>[0] gilt für Stunde 1, nach dem letzten Wert gilt dieser weiter.
    /// </summary>
    /// <remarks>
    /// Probe Nr. n (ab 0, nach Zeit) liegt in Stunde floor(n × Abstand / 60) + 1. Bei 5 Minuten sind die Proben 0 bis 11
    /// Stunde 1, 12 bis 23 Stunde 2 usw. Das kleine Plus gleicht Rundungsfehler aus (60 / 60 darf nicht 0,999… ergeben).
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, double>> WeightedViewerHoursAsync(
        string gameId, IReadOnlyCollection<string> userIds, IReadOnlyList<double> weights, CancellationToken ct)
    {
        if (userIds.Count == 0 || weights.Count == 0)
        {
            return new Dictionary<string, double>();
        }

        var (_, result) = await QueryAsync(ct, async connection =>
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT user_id,
                       sum(viewer_count * ($3::float8[])[least(floor(n * $4 / 60.0 + 1e-9)::int + 1, cardinality($3::float8[]))])
                FROM (
                    SELECT user_id, viewer_count,
                           row_number() OVER (PARTITION BY user_id ORDER BY taken_at, stream_id) - 1 AS n
                    FROM stream_samples
                    WHERE game_id = $1 AND user_id = ANY($2)
                ) samples
                GROUP BY user_id
                """, connection);
            command.Parameters.AddWithValue(gameId);
            command.Parameters.AddWithValue(userIds.ToArray());
            command.Parameters.AddWithValue(weights.ToArray());
            command.Parameters.AddWithValue(_sampleHours * 60);
            var hours = new Dictionary<string, double>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                hours[reader.GetString(0)] = reader.GetDouble(1) * _sampleHours;
            }

            return hours;
        });
        return result ?? new Dictionary<string, double>();
    }

    public void Dispose() => _source?.Dispose();

    /// <summary>Suchtext als Muster für <c>LIKE</c>: klein geschrieben, ohne @, Platzhalter maskiert. Leer = keine Suche.</summary>
    public static string? LikePattern(string? search)
    {
        var text = search?.Trim().TrimStart('@').ToLowerInvariant();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var escaped = text.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
        return $"%{escaped}%";
    }

    /// <remarks>
    /// <paramref name="having"/> ist immer ein fester Text aus dieser Klasse, nie eine Eingabe. Werte gehen nur als
    /// Parameter an die Datenbank. Der Kanalname ist der zuletzt gesehene, falls er sich geändert hat.
    /// </remarks>
    private async Task<List<GameChannel>?> GameChannelsAsync(
        NpgsqlConnection connection, string having, CancellationToken ct, string gameId, object? filter, int count)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT user_id, (array_agg(user_login ORDER BY taken_at DESC))[1],
                   count(DISTINCT stream_id), count(*), avg(viewer_count), max(viewer_count), sum(viewer_count)
            FROM stream_samples
            WHERE game_id = $1
            GROUP BY user_id
            {having}
            ORDER BY sum(viewer_count) DESC, user_id
            LIMIT {(filter is null ? "$2" : "$3")}
            """, connection);
        command.Parameters.AddWithValue(gameId);
        if (filter is not null)
        {
            command.Parameters.AddWithValue(filter);
        }

        command.Parameters.AddWithValue(count);
        var list = new List<GameChannel>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new GameChannel(
                UserId: reader.GetString(0),
                Login: reader.GetString(1),
                Streams: (int)reader.GetInt64(2),
                HoursLive: reader.GetInt64(3) * _sampleHours,
                AverageViewers: (double)reader.GetDecimal(4),
                PeakViewers: reader.GetInt32(5),
                ViewerHours: reader.GetInt64(6) * _sampleHours));
        }

        return list;
    }

    private async Task<List<GameStats>> GamesAsync(NpgsqlConnection connection, string userId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT game_id,
                   (array_agg(game_name ORDER BY taken_at DESC))[1],
                   count(DISTINCT stream_id),
                   count(*),
                   avg(viewer_count),
                   max(viewer_count),
                   sum(viewer_count),
                   max(taken_at)
            FROM stream_samples
            WHERE user_id = $1
            GROUP BY game_id
            ORDER BY sum(viewer_count) DESC, game_id
            """, connection);
        command.Parameters.AddWithValue(userId);
        var games = new List<GameStats>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            games.Add(new GameStats(
                GameId: reader.GetString(0),
                GameName: reader.IsDBNull(1) || reader.GetString(1).Length == 0 ? "(ohne Kategorie)" : reader.GetString(1),
                Streams: (int)reader.GetInt64(2),
                HoursLive: reader.GetInt64(3) * _sampleHours,
                AverageViewers: (double)reader.GetDecimal(4),
                PeakViewers: reader.GetInt32(5),
                ViewerHours: reader.GetInt64(6) * _sampleHours,
                LastSeen: reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return games;
    }

    private static async Task<T?> ScalarAsync<T>(NpgsqlConnection connection, string sql, CancellationToken ct, string value)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(value);
        return await command.ExecuteScalarAsync(ct) is T result ? result : default;
    }

    private async Task<(StatsStatus, T?)> QueryAsync<T>(CancellationToken ct, Func<NpgsqlConnection, Task<T?>> query)
        where T : class
    {
        if (_source is null)
        {
            return (StatsStatus.Unavailable, null);
        }

        try
        {
            await using var connection = await _source.OpenConnectionAsync(ct);
            var result = await query(connection);
            return (result is null ? StatsStatus.NoData : StatsStatus.Found, result);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException && !ct.IsCancellationRequested)
        {
            // Nur Art und Code des Fehlers: Die Meldungen können Teile der Verbindung enthalten.
            _log.LogWarning("Worker-Datenbank nicht verfügbar ({Error} {Code}).", ex.GetType().Name, (ex as PostgresException)?.SqlState);
            return (StatsStatus.Unavailable, null);
        }
    }
}
