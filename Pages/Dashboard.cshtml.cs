using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class DashboardModel(AppDb db, Clock clock, GoalStore goals) : PageModel
{
    public record DayRow(DateTime Day, int Completed, int ScreenedOut, int Calls, int Answered, int Agents);
    public record AgentRow(string Name, string Username, bool IsActive, int TodayCompleted, int TodayCalls, int TodayAnswered, int TotalCompleted, DateTime? Last);
    public record OutcomeRow(InterviewStatus Status, int Today, int Total);

    public FieldPlan Plan { get; private set; } = null!;
    public DateTime Now { get; private set; }
    public int TotalCompleted { get; private set; }
    public int TotalCalls { get; private set; }
    public int TotalAnswered { get; private set; }
    public int TodayCompleted { get; private set; }
    public int TodayScreenedOut { get; private set; }
    public int TodayCalls { get; private set; }
    public int TodayAnswered { get; private set; }
    public int ActiveAgentsToday { get; private set; }
    public double Percent => Plan.Goal.TargetInterviews == 0 ? 0 : 100.0 * TotalCompleted / Plan.Goal.TargetInterviews;
    public List<DayRow> Days { get; private set; } = new();
    public List<AgentRow> Agents { get; private set; } = new();
    public List<OutcomeRow> Outcomes { get; private set; } = new();
    public int[] TodayByHour { get; private set; } = new int[24];

    public static double? Rate(int part, int whole) => whole == 0 ? null : 100.0 * part / whole;

    public async Task OnGetAsync()
    {
        Now = clock.Now;
        var today = Now.Date;

        // Counts per day, agent and outcome: small even with hundreds of thousands of calls.
        var counts = await FieldPlan.LoadCountsAsync(db);
        var recentCalls = await FieldPlan.LoadRecentCallsAsync(db, counts, today);
        Plan = FieldPlan.Build(await goals.GetAsync(), counts, recentCalls, today);

        int Sum(IEnumerable<CallCount> c, Func<CallCount, bool> f) => c.Where(f).Sum(x => x.Count);
        bool IsCompleted(CallCount c) => c.Status == InterviewStatus.Completed;
        bool IsAnswered(CallCount c) => CallOutcomes.IsAnswered(c.Status);

        var todayCounts = counts.Where(c => c.Day == today).ToList();
        TotalCompleted = Sum(counts, IsCompleted);
        TotalCalls = counts.Sum(c => c.Count);
        TotalAnswered = Sum(counts, IsAnswered);
        TodayCompleted = Sum(todayCounts, IsCompleted);
        TodayScreenedOut = Sum(todayCounts, c => c.Status == InterviewStatus.ScreenedOut);
        TodayCalls = todayCounts.Sum(c => c.Count);
        TodayAnswered = Sum(todayCounts, IsAnswered);
        ActiveAgentsToday = todayCounts.Select(c => c.AgentId).Distinct().Count();

        Outcomes = Enum.GetValues<InterviewStatus>()
            .Select(s => new OutcomeRow(s, Sum(todayCounts, c => c.Status == s), Sum(counts, c => c.Status == s)))
            .ToList();

        Days = counts.GroupBy(c => c.Day)
            .Select(g => new DayRow(g.Key, Sum(g, IsCompleted), Sum(g, c => c.Status == InterviewStatus.ScreenedOut),
                g.Sum(c => c.Count), Sum(g, IsAnswered), g.Select(c => c.AgentId).Distinct().Count()))
            .OrderByDescending(d => d.Day).ToList();

        var hours = await db.Interviews.AsNoTracking()
            .Where(i => i.SubmittedAt >= today && i.Status == InterviewStatus.Completed)
            .GroupBy(i => i.SubmittedAt.Hour)
            .Select(g => new { Hour = g.Key, Count = g.Count() })
            .ToListAsync();
        foreach (var h in hours) TodayByHour[h.Hour] = h.Count;

        var last = await db.Interviews.AsNoTracking()
            .GroupBy(i => i.AgentId)
            .Select(g => new { AgentId = g.Key, Last = g.Max(i => i.SubmittedAt) })
            .ToDictionaryAsync(x => x.AgentId, x => x.Last);

        var users = await db.Users.AsNoTracking().ToListAsync();
        var byAgent = counts.ToLookup(c => c.AgentId);
        Agents = users.Where(u => u.Role == Roles.Agent || byAgent.Contains(u.Id)).Select(u =>
        {
            var mine = byAgent[u.Id].ToList();
            var mineToday = mine.Where(c => c.Day == today).ToList();
            return new AgentRow(u.DisplayName, u.Username, u.IsActive,
                Sum(mineToday, IsCompleted), mineToday.Sum(c => c.Count), Sum(mineToday, IsAnswered),
                Sum(mine, IsCompleted),
                last.TryGetValue(u.Id, out var l) ? l : null);
        })
        .Where(a => a.IsActive || a.TotalCompleted > 0)
        .OrderByDescending(a => a.TodayCompleted).ThenByDescending(a => a.TotalCompleted).ThenBy(a => a.Name)
        .ToList();
    }
}
