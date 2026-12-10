using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class SettingsModel(AppDb db, Clock clock, GoalStore goals) : PageModel
{
    public class GoalInput
    {
        [Range(1, 1_000_000, ErrorMessage = "Ο στόχος πρέπει να είναι από 1 έως 1.000.000.")]
        public int TargetInterviews { get; set; }

        [Range(1, 365, ErrorMessage = "Η διάρκεια πρέπει να είναι από 1 έως 365 εργάσιμες.")]
        public int FieldDays { get; set; }

        public DateTime? StartDate { get; set; }

        [Range(5, 7, ErrorMessage = "Μη έγκυρη επιλογή εργάσιμων ημερών.")]
        public int WorkDaysPerWeek { get; set; } = 7;

        [Range(1, 100, ErrorMessage = "Το ποσοστό απάντησης πρέπει να είναι από 1 έως 100%.")]
        public int AnswerRatePct { get; set; }

        [Range(1, 100, ErrorMessage = "Το ποσοστό συνεντεύξεων επί των απαντημένων πρέπει να είναι από 1 έως 100%.")]
        public int CompletionOfAnsweredPct { get; set; }

        [Range(0.5, 120, ErrorMessage = "Η διάρκεια συνέντευξης πρέπει να είναι από 0,5 έως 120 λεπτά.")]
        public double InterviewMinutes { get; set; }

        [Range(0.1, 60, ErrorMessage = "Η διάρκεια απαντημένης κλήσης χωρίς συνέντευξη πρέπει να είναι από 0,1 έως 60 λεπτά.")]
        public double AnsweredOtherMinutes { get; set; }

        [Range(0.1, 30, ErrorMessage = "Η διάρκεια αναπάντητης κλήσης πρέπει να είναι από 0,1 έως 30 λεπτά.")]
        public double UnansweredMinutes { get; set; }

        [Range(0.5, 16, ErrorMessage = "Οι ώρες κλήσεων πρέπει να είναι από 0,5 έως 16.")]
        public double AgentHoursPerDay { get; set; }

        [Range(1, 1000, ErrorMessage = "Οι διαθέσιμοι συνεντευκτές πρέπει να είναι από 1 έως 1.000.")]
        public int? AgentsAvailable { get; set; }

        public SurveyGoal ToGoal() => new()
        {
            Id = GoalStore.GoalId,
            TargetInterviews = TargetInterviews,
            FieldDays = FieldDays,
            StartDate = StartDate?.Date,
            WorkDaysPerWeek = WorkDaysPerWeek is 5 or 6 ? WorkDaysPerWeek : 7,
            AnswerRatePct = AnswerRatePct,
            CompletionOfAnsweredPct = CompletionOfAnsweredPct,
            InterviewMinutes = InterviewMinutes,
            AnsweredOtherMinutes = AnsweredOtherMinutes,
            UnansweredMinutes = UnansweredMinutes,
            AgentHoursPerDay = AgentHoursPerDay,
            AgentsAvailable = AgentsAvailable,
        };

        public static GoalInput From(SurveyGoal g) => new()
        {
            TargetInterviews = g.TargetInterviews,
            FieldDays = g.FieldDays,
            StartDate = g.StartDate,
            WorkDaysPerWeek = g.WorkDaysPerWeek,
            AnswerRatePct = g.AnswerRatePct,
            CompletionOfAnsweredPct = g.CompletionOfAnsweredPct,
            InterviewMinutes = g.InterviewMinutes,
            AnsweredOtherMinutes = g.AnsweredOtherMinutes,
            UnansweredMinutes = g.UnansweredMinutes,
            AgentHoursPerDay = g.AgentHoursPerDay,
            AgentsAvailable = g.AgentsAvailable,
        };
    }

    [BindProperty] public GoalInput Input { get; set; } = new();
    public FieldPlan Plan { get; private set; } = null!;
    public SurveyGoal Saved { get; private set; } = null!;
    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync()
    {
        Saved = await goals.GetAsync();
        Input = GoalInput.From(Saved);
        Plan = await FieldPlan.LoadAsync(db, Saved, clock.Today);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Validate();
        if (!ModelState.IsValid)
        {
            Saved = await goals.GetAsync();
            Plan = await FieldPlan.LoadAsync(db, Input.ToGoal(), clock.Today);
            return Page();
        }

        var goal = await db.Goals.FirstOrDefaultAsync(g => g.Id == GoalStore.GoalId);
        if (goal is null) db.Goals.Add(goal = new SurveyGoal { Id = GoalStore.GoalId });
        var input = Input.ToGoal();
        goal.TargetInterviews = input.TargetInterviews;
        goal.FieldDays = input.FieldDays;
        goal.StartDate = input.StartDate;
        goal.WorkDaysPerWeek = input.WorkDaysPerWeek;
        goal.AnswerRatePct = input.AnswerRatePct;
        goal.CompletionOfAnsweredPct = input.CompletionOfAnsweredPct;
        goal.InterviewMinutes = input.InterviewMinutes;
        goal.AnsweredOtherMinutes = input.AnsweredOtherMinutes;
        goal.UnansweredMinutes = input.UnansweredMinutes;
        goal.AgentHoursPerDay = input.AgentHoursPerDay;
        goal.AgentsAvailable = input.AgentsAvailable;
        goal.UpdatedAt = clock.Now;
        goal.UpdatedBy = User.FindFirstValue(ClaimTypes.Name);
        await db.SaveChangesAsync();

        Message = "Οι στόχοι αποθηκεύτηκαν. Η σελίδα «Πρόοδος» χρησιμοποιεί πλέον τις νέες τιμές.";
        return RedirectToPage();
    }

    /// <summary>Estimates for the values in the form, before they are saved.</summary>
    public async Task<IActionResult> OnGetPreviewAsync([FromQuery] GoalInput input)
    {
        Input = input;
        ModelState.Clear();
        TryValidateModel(input, nameof(Input));
        Validate();
        if (!ModelState.IsValid)
            return new JsonResult(new { ok = false, errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct() });

        var p = await FieldPlan.LoadAsync(db, input.ToGoal(), clock.Today);
        var el = CultureInfo.GetCultureInfo("el-GR");
        string D(DateTime d) => d.ToString("ddd dd/MM/yyyy", el);
        return new JsonResult(new
        {
            ok = true,
            period = $"{D(p.Start)} – {D(p.PlannedEnd)}",
            provisional = p.StartIsProvisional,
            dailyTarget = p.OriginalDailyTarget.ToString("N0", el),
            agentsForDaily = p.OriginalAgentsNeeded,
            neededToday = p.Done ? "—" : p.NeededPerDay.ToString("N0", el),
            daysLeft = p.DaysLeft,
            agentsNeeded = p.Done ? 0 : p.AgentsNeeded,
            perAgent = p.PerAgentDay.ToString("N1", el),
            perAgentMeasured = p.MeasuredPerAgentDay is not null,
            minutesPerCall = p.AssumedMinutesPerCall.ToString("N1", el),
            callsPerAgent = p.AssumedCallsPerAgentDay.ToString("N0", el),
            assumedPerAgent = p.AssumedPerAgentDay.ToString("N1", el),
            callsNeeded = p.Done ? "—" : p.CallsNeededPerDay.ToString("N0", el),
            measured = Measured(p, el),
            projected = p.ProjectedEnd is DateTime pe ? D(pe) : null,
            daysLate = p.DaysLate,
            withAgents = p.EndWithAvailableAgents is DateTime wa ? D(wa) : null,
            withAgentsLate = p.EndWithAvailableAgents > p.PlannedEnd,
            done = p.Done,
            overdue = p.Overdue,
        });
    }

    /// <summary>One line with the figures measured from the recent calls, or null without calls.</summary>
    public static string? Measured(FieldPlan p, CultureInfo el)
    {
        if (p.MeasuredAnswerRate is not double answer) return null;
        string M(double? v) => v is double x ? x.ToString("0.0", el) + "′" : "—";
        var completion = p.MeasuredCompletionOfAnswered is double c ? (100 * c).ToString("0", el) + "%" : "—";
        return $"Μετρημένα τις τελευταίες {p.RecentCallDays} {(p.RecentCallDays == 1 ? "ημέρα" : "ημέρες")} ({p.RecentCalls.ToString("N0", el)} κλήσεις): " +
               $"απάντησαν {(100 * answer).ToString("0", el)}%, συνέντευξη {completion} των απαντημένων, " +
               $"διάρκεια {M(p.Durations.Interview)} / {M(p.Durations.AnsweredOther)} / {M(p.Durations.Unanswered)}.";
    }

    void Validate()
    {
        var today = clock.Today;
        if (Input.StartDate is DateTime s && (s < today.AddYears(-1) || s > today.AddYears(1)))
            ModelState.AddModelError("Input.StartDate", "Η ημερομηνία έναρξης πρέπει να είναι μέσα σε ένα έτος από σήμερα.");
    }
}
