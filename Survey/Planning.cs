using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Survey1521.Data;

namespace Survey1521.Survey;

/// <summary>Reads the manager's goals; until they are saved once, the values from appsettings.json apply.</summary>
public class GoalStore(AppDb db, IOptions<SurveyOptions> options)
{
    public const int GoalId = 1;

    public async Task<SurveyGoal> GetAsync()
    {
        var goal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.Id == GoalId);
        if (goal is not null) return goal;
        var o = options.Value;
        return new SurveyGoal
        {
            Id = GoalId,
            TargetInterviews = o.TargetInterviews,
            FieldDays = o.FieldDays,
            WorkDaysPerWeek = 7,
            AnswerRatePct = o.AnswerRatePct,
            CompletionOfAnsweredPct = o.CompletionOfAnsweredPct,
            InterviewMinutes = o.InterviewMinutes,
            AnsweredOtherMinutes = o.AnsweredOtherMinutes,
            UnansweredMinutes = o.UnansweredMinutes,
            AgentHoursPerDay = o.AgentHoursPerDay,
        };
    }
}

/// <summary>Working-day calendar for the field period.</summary>
public static class WorkCalendar
{
    public static bool IsWorkDay(DateTime day, int workDaysPerWeek) => workDaysPerWeek switch
    {
        5 => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        6 => day.DayOfWeek != DayOfWeek.Sunday,
        _ => true,
    };

    /// <summary>The n-th working day counting from <paramref name="from"/> (itself included when it is a working day).</summary>
    public static DateTime NthWorkDay(DateTime from, int n, int workDaysPerWeek)
    {
        var d = from.Date;
        while (!IsWorkDay(d, workDaysPerWeek)) d = d.AddDays(1);
        for (var i = 1; i < Math.Max(1, n); i++)
        {
            d = d.AddDays(1);
            while (!IsWorkDay(d, workDaysPerWeek)) d = d.AddDays(1);
        }
        return d;
    }

    /// <summary>Working days from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    public static int Count(DateTime from, DateTime to, int workDaysPerWeek)
    {
        var n = 0;
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            if (IsWorkDay(d, workDaysPerWeek)) n++;
        return n;
    }
}

/// <summary>Number of calls with one outcome by one agent on one day.</summary>
public record CallCount(DateTime Day, int AgentId, InterviewStatus Status, int Count);

/// <summary>Average minutes per call, measured from the time between an agent's consecutive calls.</summary>
public record CallDurations(double? Interview, double? AnsweredOther, double? Unanswered, int Samples)
{
    /// <summary>A longer gap is a break, not a call.</summary>
    public const double MaxGapMinutes = 30;

    public static CallDurations Measure(IEnumerable<(int AgentId, DateTime At, InterviewStatus Status)> calls)
    {
        var sums = new double[3];
        var counts = new int[3];
        foreach (var agentDay in calls.GroupBy(c => (c.AgentId, c.At.Date)))
        {
            DateTime? previous = null;
            foreach (var c in agentDay.OrderBy(c => c.At))
            {
                if (previous is DateTime p)
                {
                    var minutes = (c.At - p).TotalMinutes;
                    if (minutes > 0 && minutes <= MaxGapMinutes)
                    {
                        var k = c.Status == InterviewStatus.Completed ? 0 : CallOutcomes.IsAnswered(c.Status) ? 1 : 2;
                        sums[k] += minutes;
                        counts[k]++;
                    }
                }
                previous = c.At;
            }
        }
        double? Avg(int k) => counts[k] == 0 ? null : sums[k] / counts[k];
        return new CallDurations(Avg(0), Avg(1), Avg(2), counts.Sum());
    }
}

/// <summary>Plan and estimates for the field period, from the goals and the calls recorded so far.</summary>
public class FieldPlan
{
    /// <summary>Recent days with calls used for the measured figures.</summary>
    public const int PaceWindow = 5;

    public required SurveyGoal Goal { get; init; }
    public DateTime Start { get; init; }
    public bool StartIsProvisional { get; init; }
    public DateTime PlannedEnd { get; init; }
    public int OriginalDailyTarget { get; init; }
    public int OriginalAgentsNeeded { get; init; }

    public int TotalCompleted { get; init; }
    public int Remaining => Math.Max(0, Goal.TargetInterviews - TotalCompleted);
    public bool Done => Remaining == 0;

    public bool NotStarted { get; init; }
    public bool Overdue { get; init; }
    /// <summary>Working-day number of today in the field period (0 before the start).</summary>
    public int FieldDay { get; init; }
    /// <summary>Working days left, today included when it is a working day.</summary>
    public int DaysLeft { get; init; }
    /// <summary>Completed interviews needed on each working day left to reach the target on time.</summary>
    public int NeededPerDay { get; init; }

    // ---- Productivity: assumed (from the goals) and measured (from recent calls) ----

    public double AssumedAnswerRate => Goal.AnswerRatePct / 100.0;
    public double AssumedCompletionOfAnswered => Goal.CompletionOfAnsweredPct / 100.0;
    /// <summary>Average minutes per call with the assumed rates and durations.</summary>
    public double AssumedMinutesPerCall =>
        AssumedAnswerRate * (AssumedCompletionOfAnswered * Goal.InterviewMinutes + (1 - AssumedCompletionOfAnswered) * Goal.AnsweredOtherMinutes)
        + (1 - AssumedAnswerRate) * Goal.UnansweredMinutes;
    public double AssumedCallsPerAgentDay => AssumedMinutesPerCall <= 0 ? 0 : Goal.AgentHoursPerDay * 60 / AssumedMinutesPerCall;
    public double AssumedPerAgentDay => AssumedCallsPerAgentDay * AssumedAnswerRate * AssumedCompletionOfAnswered;

    /// <summary>Calls in the recent days with calls (today included).</summary>
    public int RecentCalls { get; init; }
    public int RecentCallDays { get; init; }
    public double? MeasuredAnswerRate { get; init; }
    public double? MeasuredCompletionOfAnswered { get; init; }
    public double? MeasuredCompletedPerCall { get; init; }
    public CallDurations Durations { get; init; } = new(null, null, null, 0);

    /// <summary>Average completed per day over the last full days with completed interviews; null without data.</summary>
    public double? Pace { get; init; }
    public int PaceDays { get; init; }
    /// <summary>Measured completed interviews per agent per day (full days only); null without data.</summary>
    public double? MeasuredPerAgentDay { get; init; }
    public double? MeasuredCallsPerAgentDay { get; init; }

    // The plan always uses the manager's expected rates; the measured ones are shown next to them for comparison.
    public double PerAgentDay => AssumedPerAgentDay;
    public double CompletedPerCall => AssumedAnswerRate * AssumedCompletionOfAnswered;
    public int AgentsNeeded => PerAgentDay <= 0 ? 0 : (int)Math.Ceiling(NeededPerDay / PerAgentDay);
    public int CallsNeededPerDay => CompletedPerCall <= 0 ? 0 : (int)Math.Ceiling(NeededPerDay / CompletedPerCall);

    /// <summary>Finish date if the measured pace continues; null without a pace.</summary>
    public DateTime? ProjectedEnd { get; init; }
    /// <summary>Working days the projection is later (+) or earlier (−) than planned.</summary>
    public int? DaysLate { get; init; }

    /// <summary>Finish date with the agents the manager expects, at the expected per-agent rate.</summary>
    public DateTime? EndWithAvailableAgents { get; init; }

    /// <summary>Loads the call counts from the database and builds the plan for <paramref name="goal"/>.</summary>
    public static async Task<FieldPlan> LoadAsync(AppDb db, SurveyGoal goal, DateTime today)
    {
        var counts = await LoadCountsAsync(db);
        return Build(goal, counts, await LoadRecentCallsAsync(db, counts, today), today);
    }

    public static async Task<List<CallCount>> LoadCountsAsync(AppDb db)
    {
        var rows = await db.Interviews.AsNoTracking()
            .GroupBy(i => new { Day = i.SubmittedAt.Date, i.AgentId, i.Status })
            .Select(g => new { g.Key.Day, g.Key.AgentId, g.Key.Status, Count = g.Count() })
            .ToListAsync();
        return rows.Select(r => new CallCount(r.Day, r.AgentId, r.Status, r.Count)).ToList();
    }

    /// <summary>Individual calls of the recent days, for the measured call durations.</summary>
    public static async Task<List<(int, DateTime, InterviewStatus)>> LoadRecentCallsAsync(AppDb db, List<CallCount> counts, DateTime today)
    {
        var days = RecentDays(counts, today);
        if (days.Count == 0) return new();
        var from = days.Min();
        var rows = await db.Interviews.AsNoTracking().Where(i => i.SubmittedAt >= from)
            .Select(i => new { i.AgentId, i.SubmittedAt, i.Status }).ToListAsync();
        return rows.Where(r => days.Contains(r.SubmittedAt.Date)).Select(r => (r.AgentId, r.SubmittedAt, r.Status)).ToList();
    }

    /// <summary>The last days with calls, today included.</summary>
    static List<DateTime> RecentDays(List<CallCount> counts, DateTime today) =>
        counts.Select(c => c.Day).Where(d => d <= today).Distinct().OrderByDescending(d => d).Take(PaceWindow).ToList();

    public static FieldPlan Build(SurveyGoal goal, List<CallCount> counts,
        IEnumerable<(int AgentId, DateTime At, InterviewStatus Status)> recentCalls, DateTime today)
    {
        var w = goal.WorkDaysPerWeek;
        var fieldDays = Math.Max(1, goal.FieldDays);
        var completedByDay = counts.Where(c => c.Status == InterviewStatus.Completed)
            .GroupBy(c => c.Day).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));
        var total = completedByDay.Values.Sum();
        var completedToday = completedByDay.GetValueOrDefault(today);
        var remaining = Math.Max(0, goal.TargetInterviews - total);

        var firstCall = counts.Count == 0 ? (DateTime?)null : counts.Min(c => c.Day);
        var start = WorkCalendar.NthWorkDay(goal.StartDate ?? firstCall ?? today, 1, w);
        var plannedEnd = WorkCalendar.NthWorkDay(start, fieldDays, w);

        var notStarted = today < start;
        var fieldDay = notStarted ? 0 : WorkCalendar.Count(start, today, w);
        var daysLeft = notStarted ? fieldDays : WorkCalendar.Count(today, plannedEnd, w);
        var overdue = !notStarted && daysLeft == 0 && remaining > 0;

        // Today's goal counts what is still needed at the start of today, so it does not drop during the day.
        var neededFromToday = Math.Max(0, goal.TargetInterviews - (total - completedToday));
        var neededPerDay = overdue ? remaining
            : (int)Math.Ceiling(neededFromToday / (double)Math.Max(1, daysLeft));

        // Rates over the recent days with calls, today included.
        var recentDays = RecentDays(counts, today).ToHashSet();
        var recent = counts.Where(c => recentDays.Contains(c.Day)).ToList();
        var calls = recent.Sum(c => c.Count);
        var answered = recent.Where(c => CallOutcomes.IsAnswered(c.Status)).Sum(c => c.Count);
        var completedRecent = recent.Where(c => c.Status == InterviewStatus.Completed).Sum(c => c.Count);

        // Pace and per-agent figures over full days only (today is not over yet).
        var fullDays = completedByDay.Where(d => d.Key < today && d.Value > 0)
            .OrderByDescending(d => d.Key).Take(PaceWindow).Select(d => d.Key).ToHashSet();
        double? pace = fullDays.Count == 0 ? null : fullDays.Average(d => completedByDay[d]);
        var full = counts.Where(c => fullDays.Contains(c.Day)).ToList();
        var agentDays = full.Select(c => (c.Day, c.AgentId)).Distinct().Count();
        double? perAgent = agentDays == 0 ? null : full.Where(c => c.Status == InterviewStatus.Completed).Sum(c => c.Count) / (double)agentDays;
        double? callsPerAgent = agentDays == 0 ? null : full.Sum(c => c.Count) / (double)agentDays;

        var plan = new FieldPlan { Goal = goal };
        var perAgentRate = plan.AssumedPerAgentDay;

        DateTime? projectedEnd = null;
        int? daysLate = null;
        if (remaining > 0 && pace is > 0)
        {
            // Today counts as a working day of its own: what was already done today is part of it.
            var from = WorkCalendar.IsWorkDay(today, w) ? today : WorkCalendar.NthWorkDay(today, 1, w);
            var needed = (int)Math.Ceiling((remaining + (from == today ? completedToday : 0)) / pace.Value);
            projectedEnd = WorkCalendar.NthWorkDay(notStarted ? start : from, needed, w);
            daysLate = projectedEnd > plannedEnd
                ? WorkCalendar.Count(plannedEnd.AddDays(1), projectedEnd.Value, w)
                : -WorkCalendar.Count(projectedEnd.Value.AddDays(1), plannedEnd, w);
        }

        DateTime? endWithAgents = null;
        if (goal.AgentsAvailable is > 0 && perAgentRate > 0 && remaining > 0)
        {
            var from = notStarted ? start : today;
            var n = (int)Math.Ceiling((remaining + (notStarted ? 0 : completedToday)) / (goal.AgentsAvailable.Value * perAgentRate));
            endWithAgents = WorkCalendar.NthWorkDay(from, n, w);
        }

        var originalDaily = (int)Math.Ceiling(goal.TargetInterviews / (double)fieldDays);
        return new FieldPlan
        {
            Goal = goal,
            Start = start,
            StartIsProvisional = goal.StartDate is null && firstCall is null,
            PlannedEnd = plannedEnd,
            OriginalDailyTarget = originalDaily,
            OriginalAgentsNeeded = plan.AssumedPerAgentDay <= 0 ? 0 : (int)Math.Ceiling(originalDaily / plan.AssumedPerAgentDay),
            TotalCompleted = total,
            NotStarted = notStarted,
            Overdue = overdue,
            FieldDay = fieldDay,
            DaysLeft = daysLeft,
            NeededPerDay = neededPerDay,
            RecentCalls = calls,
            RecentCallDays = recentDays.Count,
            MeasuredAnswerRate = calls == 0 ? null : answered / (double)calls,
            MeasuredCompletionOfAnswered = answered == 0 ? null : completedRecent / (double)answered,
            MeasuredCompletedPerCall = calls == 0 ? null : completedRecent / (double)calls,
            Durations = CallDurations.Measure(recentCalls),
            Pace = pace,
            PaceDays = fullDays.Count,
            MeasuredPerAgentDay = perAgent,
            MeasuredCallsPerAgentDay = callsPerAgent,
            ProjectedEnd = projectedEnd,
            DaysLate = daysLate,
            EndWithAvailableAgents = endWithAgents,
        };
    }
}
