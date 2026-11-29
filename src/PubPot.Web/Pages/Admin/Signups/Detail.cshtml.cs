using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PubPot.Web.Admin;
using PubPot.Web.Data;
using PubPot.Web.Games;

namespace PubPot.Web.Pages.Admin.Signups;

/// <summary>
/// Eine Anmeldung mit allen Angaben. Hier werden Pipeline-Status, Notiz und nächster Schritt gepflegt.
/// In der URL steht nur die ID, nie Name oder E-Mail.
/// </summary>
public sealed class DetailModel(AdminSignups signups, AppDbContext db, SteamImporter importer) : PageModel
{
    /// <summary>Das Spiel einer Entwickler-Anmeldung, falls schon von Steam geladen (Schritt 8.5).</summary>
    public sealed record SteamGameRef(long AppId, string Name, Guid? HeaderImageId);
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>Nach dem Speichern (Post/Redirect/Get) für den Hinweis „Gespeichert“.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Saved { get; set; }

    [BindProperty]
    public PipelineStatus? Status { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    [BindProperty]
    public DateOnly? NextStepOn { get; set; }

    // Voller Name: "Signup" ist hier auch der Namespace der öffentlichen Seiten (PubPot.Web.Pages.Signup).
    public Data.Signup Signup { get; private set; } = null!;

    public bool HasPendingChanges { get; private set; }

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public SteamGameRef? Game { get; private set; }

    /// <summary>Ergebnis von „Von Steam laden“ (Post/Redirect/Get), nur feste Werte.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Steam { get; set; }

    public string? SteamMessage => Steam switch
    {
        "imported" or "updated" => "Spiel von Steam geladen.",
        "not_found" => "Dieses Spiel gibt es bei Steam nicht (falsche App-ID?).",
        "not_a_game" => "Unter dieser App-ID steht bei Steam kein Spiel (z. B. ein DLC).",
        "failed" => "Steam war nicht erreichbar. Bitte später noch einmal.",
        _ => null,
    };

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Status = Signup.PipelineStatus;
        Note = Signup.AdminNote;
        NextStepOn = Signup.NextStepOn;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Errors = Validate();
        if (Errors.Count > 0)
        {
            return Page();
        }

        if (!await signups.UpdatePipelineAsync(Id, new PipelineUpdate(Status!.Value, Note, NextStepOn), ct))
        {
            return NotFound(); // inzwischen gelöscht
        }

        return RedirectToPage(new { id = Id, saved = true });
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        var signup = await signups.FindAsync(Id, ct);
        if (signup is null)
        {
            return false;
        }

        Signup = signup;
        HasPendingChanges = await signups.HasPendingChangesAsync(Id, ct);
        if (signup is DeveloperSignup dev)
        {
            Game = await db.SteamGames.AsNoTracking().Where(g => g.AppId == dev.SteamAppId)
                .Select(g => new SteamGameRef(g.AppId, g.Name,
                    g.Images.Where(i => i.Kind == SteamImageKind.Header).Select(i => (Guid?)i.Id).FirstOrDefault()))
                .SingleOrDefaultAsync(ct);
        }

        return true;
    }

    /// <summary>Das Spiel dieser Entwickler-Anmeldung von Steam laden (oder aktualisieren).</summary>
    public async Task<IActionResult> OnPostSteamAsync(CancellationToken ct)
    {
        if (await signups.FindAsync(Id, ct) is not DeveloperSignup dev)
        {
            return NotFound();
        }

        var result = await importer.ImportAsync(dev.SteamAppId, ct);
        var code = result switch
        {
            SteamImportResult.Imported => "imported",
            SteamImportResult.Updated => "updated",
            SteamImportResult.NotFound => "not_found",
            SteamImportResult.NotAGame => "not_a_game",
            _ => "failed",
        };
        return RedirectToPage(new { id = Id, steam = code });
    }

    private List<string> Validate()
    {
        // Fehler der Umwandlung (z. B. ungültiges Datum) kommen schon aus dem Model Binding.
        var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();

        if (Status is not { } status || !Enum.IsDefined(status))
        {
            errors.Add("Bitte einen Status wählen.");
        }

        if (Note is { Length: > AppDbContext.AdminNoteMaxLength })
        {
            errors.Add($"Die Notiz darf höchstens {AppDbContext.AdminNoteMaxLength} Zeichen lang sein.");
        }

        if (NextStepOn is { Year: < 2000 or > 2100 })
        {
            errors.Add("Das Datum des nächsten Schritts ist ungültig.");
        }

        return errors.Distinct().ToList();
    }
}
