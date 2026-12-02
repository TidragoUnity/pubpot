using System.Diagnostics.Metrics;
using PubPot.Web.Creators;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Monitoring;

/// <summary>
/// Eigene Zähler der Website für Prometheus (Schritt 7.2, E-051). Labels haben nur feste Werte
/// (Art der Anmeldung, Grund, Typ), nie E-Mail, IP oder IDs. Sonst landen personenbezogene Daten in den Metriken
/// und jede neue ID erzeugt eine neue Zeitreihe.
/// </summary>
/// <remarks>
/// Beim Start meldet <see cref="Initialize"/> jede Zeitreihe einmal mit 0 (Schritt 7.10, E-059). Sonst erscheint eine
/// Reihe erst beim ersten Ereignis, gleich mit dem Wert 1, und <c>increase()</c> in Prometheus übersieht dieses erste
/// Ereignis, weil es keinen Wert davor gibt.
/// </remarks>
public sealed class PubPotMetrics
{
    public const string MeterName = "PubPot.Web";

    private readonly Counter<long> _signups;
    private readonly Counter<long> _confirmations;
    private readonly Counter<long> _spam;
    private readonly Counter<long> _mailsSent;
    private readonly Counter<long> _mailsFailed;
    private readonly Counter<long> _cleanupDeleted;
    private readonly Counter<long> _logins;
    private readonly Counter<long> _developerLogins;
    private readonly Counter<long> _gameClaims;
    private readonly Counter<long> _steamImports;
    private readonly Counter<long> _steamPolls;

    // Erst gesetzt, wenn die Steam-Abfragen laufen (Schritt 11.1). Vorher und mit SteamStats:Enabled=false gibt es
    // die Reihe nicht, sonst meldete der Alarm nach einer Stunde einen Ausfall, der keiner ist.
    private double _steamLastSuccess = double.NaN;

    public PubPotMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _signups = meter.CreateCounter<long>("pubpot.signups", "{signup}",
            "Gespeicherte Anmeldungen (neu oder geändert), nach Art.");
        _confirmations = meter.CreateCounter<long>("pubpot.signups.confirmed", "{signup}",
            "Bestätigte Anmeldungen (Double-Opt-in), nach Art.");
        _spam = meter.CreateCounter<long>("pubpot.signups.spam", "{signup}",
            "Als Spam verworfene Anmeldungen, nach Grund.");
        _mailsSent = meter.CreateCounter<long>("pubpot.mails.sent", "{mail}",
            "Erfolgreich verschickte Mails.");
        _mailsFailed = meter.CreateCounter<long>("pubpot.mails.failed", "{mail}",
            "Fehlgeschlagene Versandversuche (die Mail wird später erneut versucht).");
        _cleanupDeleted = meter.CreateCounter<long>("pubpot.cleanup.deleted", "{item}",
            "Vom Aufräumen gelöschte Einträge, nach Typ.");
        _logins = meter.CreateCounter<long>("pubpot.logins", "{login}",
            "Logins von Creatorn mit Twitch, nach Ergebnis: success, failed, cancelled.");
        _developerLogins = meter.CreateCounter<long>("pubpot.developer.logins", "{login}",
            "Logins von Entwicklern mit Steam (Schritt 13.1), nach Ergebnis: success, failed, cancelled.");
        _gameClaims = meter.CreateCounter<long>("pubpot.developer.game_claims", "{event}",
            "Nachweis von Spielen über die Support-Adresse (13.3) und von Hand (13.4), nach Ergebnis.");
        _steamImports = meter.CreateCounter<long>("pubpot.steam.imports", "{game}",
            "Importe von Steam, nach Ergebnis: imported, updated, not_found, not_a_game, failed.");
        _steamPolls = meter.CreateCounter<long>("pubpot.steam.polls", "{request}",
            "Abfragen bei Steam (Schritt 11.1), nach Art (players, reviews) und Ergebnis (ok, no_data, failed).");
        meter.CreateObservableGauge("pubpot.steam.last_success.time", ObserveSteamLastSuccess, "s",
            "Zeitpunkt der letzten Steam-Runde mit mindestens einer erfolgreichen Abfrage (Unix-Zeit, anfangs Startzeit).");
    }

    public void SignupSaved(SignupKind kind) => _signups.Add(1, Kind(kind));

    public void SignupConfirmed(SignupKind kind) => _confirmations.Add(1, Kind(kind));

    public void SpamDropped(SpamReason reason) => _spam.Add(1, Reason(reason));

    public void MailSent() => _mailsSent.Add(1);

    public void Login(LoginResult result) => _logins.Add(1, Result(result));

    public void DeveloperLogin(LoginResult result) => _developerLogins.Add(1, Result(result));

    public void GameClaim(GameClaimEvent result) => _gameClaims.Add(1, ClaimResult(result));

    public void SteamImport(SteamImportResult result) => _steamImports.Add(1, Result(result));

    public void MailFailed() => _mailsFailed.Add(1);

    public void SteamPoll(SteamPollKind kind, SteamLookup status) => _steamPolls.Add(1, PollKind(kind), PollResult(status));

    public void SteamRoundSucceeded(DateTimeOffset at) => Volatile.Write(ref _steamLastSuccess, at.ToUnixTimeMilliseconds() / 1000.0);

    /// <summary>Typ aus <see cref="CleanupType"/>. Nullen werden nicht gezählt.</summary>
    public void Deleted(string type, int count)
    {
        if (count > 0)
        {
            _cleanupDeleted.Add(count, Type(type));
        }
    }

    /// <summary>
    /// Alle Zeitreihen mit 0 anlegen. Läuft erst, wenn die App gestartet ist (<see cref="MetricsInitializer"/>):
    /// Vorher hört OpenTelemetry noch nicht zu, und die Nullen gingen verloren.
    /// </summary>
    public void Initialize()
    {
        foreach (var kind in Enum.GetValues<SignupKind>())
        {
            _signups.Add(0, Kind(kind));
            _confirmations.Add(0, Kind(kind));
        }

        foreach (var reason in Enum.GetValues<SpamReason>())
        {
            _spam.Add(0, Reason(reason));
        }

        _mailsSent.Add(0);
        _mailsFailed.Add(0);
        foreach (var type in CleanupType.All)
        {
            _cleanupDeleted.Add(0, Type(type));
        }

        foreach (var result in Enum.GetValues<LoginResult>())
        {
            _logins.Add(0, Result(result));
            _developerLogins.Add(0, Result(result));
        }

        foreach (var result in Enum.GetValues<GameClaimEvent>())
        {
            _gameClaims.Add(0, ClaimResult(result));
        }

        foreach (var result in Enum.GetValues<SteamImportResult>())
        {
            _steamImports.Add(0, Result(result));
        }

        foreach (var kind in Enum.GetValues<SteamPollKind>())
        {
            foreach (var status in Enum.GetValues<SteamLookup>())
            {
                _steamPolls.Add(0, PollKind(kind), PollResult(status));
            }
        }
    }

    private IEnumerable<Measurement<double>> ObserveSteamLastSuccess()
    {
        var value = Volatile.Read(ref _steamLastSuccess);
        return double.IsNaN(value) ? [] : [new Measurement<double>(value)];
    }

    private static KeyValuePair<string, object?> PollKind(SteamPollKind kind) =>
        new("kind", kind == SteamPollKind.Players ? "players" : "reviews");

    private static KeyValuePair<string, object?> PollResult(SteamLookup status) => new("result", status switch
    {
        SteamLookup.Found => "ok",
        SteamLookup.NotFound => "no_data",
        _ => "failed",
    });

    private static KeyValuePair<string, object?> Kind(SignupKind kind) =>
        new("kind", kind == SignupKind.Developer ? "developer" : "creator");

    private static KeyValuePair<string, object?> Reason(SpamReason reason) => new("reason", reason switch
    {
        SpamReason.Honeypot => "honeypot",
        SpamReason.TooFast => "too_fast",
        _ => "other",
    });

    private static KeyValuePair<string, object?> Type(string type) => new("type", type);

    private static KeyValuePair<string, object?> Result(SteamImportResult result) => new("result", result switch
    {
        SteamImportResult.Imported => "imported",
        SteamImportResult.Updated => "updated",
        SteamImportResult.NotFound => "not_found",
        SteamImportResult.NotAGame => "not_a_game",
        _ => "failed",
    });

    private static KeyValuePair<string, object?> ClaimResult(GameClaimEvent result) => new("result", result switch
    {
        GameClaimEvent.Sent => "sent",
        GameClaimEvent.Verified => "verified",
        GameClaimEvent.WrongCode => "wrong_code",
        GameClaimEvent.Locked => "locked",
        GameClaimEvent.Expired => "expired",
        GameClaimEvent.NoSupportEmail => "no_support_email",
        GameClaimEvent.NotFound => "not_found",
        GameClaimEvent.Limited => "limited",
        GameClaimEvent.AlreadyYours => "already_yours",
        GameClaimEvent.Requested => "requested",
        GameClaimEvent.Approved => "approved",
        GameClaimEvent.Rejected => "rejected",
        GameClaimEvent.Revoked => "revoked",
        _ => "steam_failed",
    });

    private static KeyValuePair<string, object?> Result(LoginResult result) => new("result", result switch
    {
        LoginResult.Success => "success",
        LoginResult.Cancelled => "cancelled",
        _ => "failed",
    });
}

/// <summary>Ergebnisse für <c>pubpot.developer.game_claims</c> (Schritt 13.3).</summary>
public enum GameClaimEvent
{
    Sent,
    Verified,
    WrongCode,
    Locked,
    Expired,
    NoSupportEmail,
    NotFound,
    Limited,
    AlreadyYours,
    SteamFailed,

    // Weg C, von Hand (Schritt 13.4)
    Requested,
    Approved,
    Rejected,
    Revoked,
}

/// <summary>Feste Werte für das Label <c>type</c> von <c>pubpot.cleanup.deleted</c>.</summary>
public static class CleanupType
{
    public const string UnconfirmedSignups = "unconfirmed_signups";
    public const string ExpiredLinks = "expired_links";
    public const string SentMails = "sent_mails";
    public const string FailedMails = "failed_mails";
    public const string InactiveSignups = "inactive_signups";
    public const string UnconfirmedDevelopers = "unconfirmed_developers";
    public const string InactiveDevelopers = "inactive_developers";

    public static readonly IReadOnlyList<string> All =
        [UnconfirmedSignups, ExpiredLinks, SentMails, FailedMails, InactiveSignups, UnconfirmedDevelopers, InactiveDevelopers];
}

/// <summary>Ruft <see cref="PubPotMetrics.Initialize"/> auf, sobald die App gestartet ist (E-059).</summary>
internal sealed class MetricsInitializer(PubPotMetrics metrics, IHostApplicationLifetime lifetime) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lifetime.ApplicationStarted.Register(metrics.Initialize);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public enum SpamReason
{
    Honeypot,
    TooFast,
}
