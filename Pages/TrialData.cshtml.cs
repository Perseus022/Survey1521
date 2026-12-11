using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Pages;

/// <summary>Lets a manager delete the trial submissions before the field starts.</summary>
public class TrialDataModel(AppDb db, Clock clock, ILogger<TrialDataModel> log) : PageModel
{
    public const string ConfirmWord = "ΔΙΑΓΡΑΦΗ";

    public record DayRow(DateTime Day, int Calls, int Completed);
    public record Selection(int Calls, int Completed, DateTime? First, DateTime? Last);

    public List<DayRow> Days { get; private set; } = new();
    public int TotalCalls { get; private set; }

    /// <summary>Last day to delete, inclusive. Null until the manager checks a date.</summary>
    [BindProperty(SupportsGet = true)] public DateTime? UpTo { get; set; }
    public Selection? Selected { get; private set; }

    [TempData] public string? Message { get; set; }
    public string? Error { get; set; }

    public async Task OnGetAsync()
    {
        var asked = UpTo;
        await LoadAsync();
        if (asked is DateTime d) Selected = await SelectAsync(d);
    }

    public async Task<IActionResult> OnPostDeleteAsync(int expectedCalls, string? confirm)
    {
        if (UpTo is not DateTime upTo)
            return RedirectToPage();

        var current = await SelectAsync(upTo);
        if (Plain(confirm) != Plain(ConfirmWord))
            Error = $"Για να γίνει η διαγραφή, γράψτε «{ConfirmWord}» στο πεδίο επιβεβαίωσης.";
        else if (current.Calls != expectedCalls)
            Error = $"Οι υποβολές έως αυτή την ημερομηνία άλλαξαν ({expectedCalls:N0} → {current.Calls:N0}) από τον έλεγχο. Ελέγξτε ξανά και επιβεβαιώστε.";

        if (Error is not null)
        {
            await LoadAsync();
            Selected = current;
            return Page();
        }

        var before = upTo.Date.AddDays(1);
        int deleted;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Answers.Where(a => db.Interviews.Any(i => i.Id == a.InterviewId && i.SubmittedAt < before)).ExecuteDeleteAsync();
            deleted = await db.Interviews.Where(i => i.SubmittedAt < before).ExecuteDeleteAsync();
            await tx.CommitAsync();
        }

        log.LogWarning("Trial data deleted by {User} at {Time}: {Count} submissions up to and including {UpTo:yyyy-MM-dd}.",
            User.FindFirstValue(ClaimTypes.Name), clock.Now, deleted, upTo);

        Message = $"Διαγράφηκαν {deleted:N0} υποβολές έως και {upTo:dd/MM/yyyy}.";
        return RedirectToPage();
    }

    /// <summary>Upper case without accents, so "διαγραφή" is accepted as well as "ΔΙΑΓΡΑΦΗ".</summary>
    static string Plain(string? text) => new string((text ?? "").Trim().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToUpperInvariant();

    async Task LoadAsync()
    {
        var rows = await db.Interviews.AsNoTracking()
            .GroupBy(i => i.SubmittedAt.Date)
            .Select(g => new { Day = g.Key, Calls = g.Count(), Completed = g.Count(i => i.Status == InterviewStatus.Completed) })
            .OrderBy(r => r.Day)
            .ToListAsync();
        Days = rows.Select(r => new DayRow(r.Day, r.Calls, r.Completed)).ToList();
        TotalCalls = Days.Sum(d => d.Calls);
        UpTo ??= Days.Count > 0 ? Days[^1].Day : clock.Today;
    }

    async Task<Selection> SelectAsync(DateTime upTo)
    {
        var before = upTo.Date.AddDays(1);
        var q = db.Interviews.AsNoTracking().Where(i => i.SubmittedAt < before);
        var calls = await q.CountAsync();
        if (calls == 0) return new Selection(0, 0, null, null);
        return new Selection(
            calls,
            await q.CountAsync(i => i.Status == InterviewStatus.Completed),
            await q.MinAsync(i => i.SubmittedAt),
            await q.MaxAsync(i => i.SubmittedAt));
    }
}
