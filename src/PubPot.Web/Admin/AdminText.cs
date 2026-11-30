using System.Globalization;
using PubPot.Web.Data;

namespace PubPot.Web.Admin;

/// <summary>Deutsche Bezeichnungen und Formate für den Admin-Bereich (nur Deutsch, E-024).</summary>
public static class AdminText
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Zeitzone für die Anzeige. Gespeichert wird immer UTC.</summary>
    private static readonly TimeZoneInfo Berlin = FindBerlin();

    public static IReadOnlyList<PipelineStatus> Statuses { get; } = Enum.GetValues<PipelineStatus>();

    public static string Label(PipelineStatus status) => status switch
    {
        PipelineStatus.New => "neu",
        PipelineStatus.Contacted => "kontaktiert",
        PipelineStatus.Conversation => "Gespräch",
        PipelineStatus.Pilot => "Pilot",
        PipelineStatus.Declined => "abgesagt",
        _ => status.ToString(),
    };

    public static string Label(SignupKind kind) => kind switch
    {
        SignupKind.Developer => "Entwickler",
        SignupKind.Creator => "Creator",
        _ => kind.ToString(),
    };

    public static string Label(AudienceSize size) => size switch
    {
        AudienceSize.Under10 => "unter 10",
        AudienceSize.From10To24 => "10–24",
        AudienceSize.From25To49 => "25–49",
        AudienceSize.From50To99 => "50–99",
        AudienceSize.From100 => "100 und mehr",
        _ => size.ToString(),
    };

    /// <summary>"Twitch, YouTube" statt der gespeicherten Bitmaske.</summary>
    public static string Label(CreatorPlatforms platforms) =>
        platforms == CreatorPlatforms.None
            ? "–"
            : string.Join(", ", Enum.GetValues<CreatorPlatforms>()
                .Where(p => p != CreatorPlatforms.None && platforms.HasFlag(p)));

    public static string YesNo(bool value) => value ? "ja" : "nein";

    public static string Month(DateOnly value) => value.ToString("MMMM yyyy", German);

    public static string LanguageLabel(string language) => language switch
    {
        "de" => "Deutsch",
        "en" => "Englisch",
        _ => language,
    };

    /// <summary>Gespeichert wird UTC, angezeigt deutsche Zeit (auch in Mails an die Angemeldeten).</summary>
    public static DateTimeOffset InBerlin(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Berlin);

    /// <summary>Uhrzeit in Berlin (ohne Zeitzone, z. B. Mitternacht eines Tages) als Zeitpunkt.</summary>
    public static DateTimeOffset FromBerlin(System.DateTime local)
    {
        var unspecified = System.DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Berlin.GetUtcOffset(unspecified));
    }

    public static string Date(DateTimeOffset value) => InBerlin(value).ToString("dd.MM.yyyy", German);

    public static string DateTime(DateTimeOffset value) => InBerlin(value).ToString("dd.MM.yyyy HH:mm", German);

    public static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", German);

    private static TimeZoneInfo FindBerlin()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        }
        catch (TimeZoneNotFoundException)
        {
            // Container ohne Zeitzonen-Daten: lieber UTC anzeigen als abstürzen.
            return TimeZoneInfo.Utc;
        }
    }
}
