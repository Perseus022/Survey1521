using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class DashboardModel(AppDb db, Clock clock, IOptions<SurveyOptions> options) : PageModel
{
    public record DayRow(DateTime Day, int Completed, int ScreenedOut, int Agents);
    public record AgentRow(string Name, string Username, bool IsActive, int TodayCompleted, int TodayScreenedOut, int TotalCompleted, DateTime? Last);

    public SurveyOptions Options { get; } = options.Value;
    public DateTime Now { get; private set; }
    public int TotalCompleted { get; private set; }
    public int TotalScreenedOut { get; private set; }
    public int TodayCompleted { get; private set; }
    public int TodayScreenedOut { get; private set; }
    public int ActiveAgentsToday { get; private set; }
    public int Remaining => Math.Max(0, Options.TargetInterviews - TotalCompleted);
    public double Percent => Options.TargetInterviews == 0 ? 0 : 100.0 * TotalCompleted / Options.TargetInterviews;
    public int FieldDay { get; private set; }
    public int DaysLeft { get; private set; }
    public int NeededPerDay { get; private set; }
    public List<DayRow> Days { get; private set; } = new();
    public List<AgentRow> Agents { get; private set; } = new();
    public int[] TodayByHour { get; private set; } = new int[24];

    public async Task OnGetAsync()
    {
        Now = clock.Now;
        var today = Now.Date;

        var rows = await db.Interviews.AsNoTracking()
            .Select(i => new { i.SubmittedAt, i.AgentId, i.Status })
            .ToListAsync();

        TotalCompleted = rows.Count(r => r.Status == InterviewStatus.Completed);
        TotalScreenedOut = rows.Count - TotalCompleted;
        var todayRows = rows.Where(r => r.SubmittedAt >= today).ToList();
        TodayCompleted = todayRows.Count(r => r.Status == InterviewStatus.Completed);
        TodayScreenedOut = todayRows.Count - TodayCompleted;
        ActiveAgentsToday = todayRows.Select(r => r.AgentId).Distinct().Count();
        foreach (var r in todayRows.Where(r => r.Status == InterviewStatus.Completed)) TodayByHour[r.SubmittedAt.Hour]++;

        Days = rows.GroupBy(r => r.SubmittedAt.Date)
            .Select(g => new DayRow(g.Key,
                g.Count(r => r.Status == InterviewStatus.Completed),
                g.Count(r => r.Status == InterviewStatus.ScreenedOut),
                g.Select(r => r.AgentId).Distinct().Count()))
            .OrderByDescending(d => d.Day).ToList();

        // The field period starts on the first day with a submission.
        var firstDay = Days.Count == 0 ? today : Days.Min(d => d.Day);
        FieldDay = (today - firstDay).Days + 1;
        DaysLeft = Math.Max(1, Options.FieldDays - FieldDay + 1); // today included
        var completedBeforeToday = TotalCompleted - TodayCompleted;
        NeededPerDay = (int)Math.Ceiling(Math.Max(0, Options.TargetInterviews - completedBeforeToday) / (double)DaysLeft);

        var users = await db.Users.AsNoTracking().ToListAsync();
        var byAgent = rows.ToLookup(r => r.AgentId);
        Agents = users.Where(u => u.Role == Roles.Agent || byAgent.Contains(u.Id)).Select(u =>
        {
            var mine = byAgent[u.Id].ToList();
            var mineToday = mine.Where(r => r.SubmittedAt >= today).ToList();
            return new AgentRow(u.DisplayName, u.Username, u.IsActive,
                mineToday.Count(r => r.Status == InterviewStatus.Completed),
                mineToday.Count(r => r.Status == InterviewStatus.ScreenedOut),
                mine.Count(r => r.Status == InterviewStatus.Completed),
                mine.Count == 0 ? null : mine.Max(r => r.SubmittedAt));
        })
        .Where(a => a.IsActive || a.TotalCompleted > 0)
        .OrderByDescending(a => a.TodayCompleted).ThenByDescending(a => a.TotalCompleted).ThenBy(a => a.Name)
        .ToList();
    }
}
