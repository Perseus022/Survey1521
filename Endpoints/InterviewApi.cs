using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Endpoints;

/// <param name="Outcome">Set for a call without an interview (5 = no answer … 3 = refused); the answers are then ignored.</param>
/// <param name="Partial">The agent confirmed saving an unfinished interview: it is kept as Interrupted with its answers.</param>
public record SubmitInterviewRequest(Guid SubmissionKey, Dictionary<string, string[]>? Answers, int? Outcome = null, bool Partial = false);

public static class InterviewApi
{
    public static void MapInterviewApi(this WebApplication app)
    {
        app.MapPost("/api/interviews", SubmitAsync).RequireAuthorization("Interviewer");
    }

    static async Task<IResult> SubmitAsync(
        SubmitInterviewRequest request, HttpContext http, IAntiforgery antiforgery, AppDb db, Clock clock)
    {
        if (!await antiforgery.IsRequestValidAsync(http))
            return Results.Problem("Η σελίδα έληξε. Ανανεώστε τη σελίδα (F5) και ξαναδοκιμάστε.", statusCode: 400);

        if (request.SubmissionKey == Guid.Empty)
            return Results.BadRequest(new { errors = new[] { "Λείπει το αναγνωριστικό υποβολής." } });

        var agentId = int.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        // Same form sent twice (double click, network retry): return the interview already saved.
        var existing = await db.Interviews.Where(i => i.SubmissionKey == request.SubmissionKey)
            .Select(i => new { i.Id, i.Status }).FirstOrDefaultAsync();
        if (existing is not null)
            return Results.Ok(await ResponseAsync(db, clock, agentId, existing.Id, existing.Status));

        Interview interview;
        if (request.Outcome is int outcome)
        {
            // A call recorded with an outcome button: only the outcome is kept, without answers.
            if (!CallOutcomes.WithoutInterview.Contains((InterviewStatus)outcome))
                return Results.BadRequest(new { errors = new[] { "Μη έγκυρο αποτέλεσμα κλήσης." } });
            interview = new Interview
            {
                AgentId = agentId,
                SubmittedAt = clock.Now,
                Status = (InterviewStatus)outcome,
                SubmissionKey = request.SubmissionKey,
            };
        }
        else
        {
            var result = AnswerValidator.Validate(request.Answers, request.Partial);
            if (!result.IsValid)
                return Results.BadRequest(new { errors = result.Errors });

            interview = new Interview
            {
                AgentId = agentId,
                SubmittedAt = clock.Now,
                Status = result.Status,
                SubmissionKey = request.SubmissionKey,
                Answers = result.Answers,
            };
        }
        db.Interviews.Add(interview);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Lost a race with a duplicate of the same submission.
            db.ChangeTracker.Clear();
            var dup = await db.Interviews.Where(i => i.SubmissionKey == request.SubmissionKey)
                .Select(i => new { i.Id, i.Status }).FirstOrDefaultAsync();
            if (dup is null) throw;
            return Results.Ok(await ResponseAsync(db, clock, agentId, dup.Id, dup.Status));
        }

        return Results.Ok(await ResponseAsync(db, clock, agentId, interview.Id, interview.Status));
    }

    static async Task<object> ResponseAsync(AppDb db, Clock clock, int agentId, int id, InterviewStatus status)
    {
        var today = await AgentTodayAsync(db, clock, agentId);
        return new
        {
            id, status = status.ToString(), label = CallOutcomes.Label(status),
            todayCompleted = today.Completed, todayScreenedOut = today.ScreenedOut,
            todayCalls = today.Calls, todayAnswered = today.Answered,
        };
    }

    public record AgentToday(int Completed, int ScreenedOut, int Calls, int Answered);

    public static async Task<AgentToday> AgentTodayAsync(AppDb db, Clock clock, int agentId)
    {
        var today = clock.Today;
        var counts = await db.Interviews
            .Where(i => i.AgentId == agentId && i.SubmittedAt >= today)
            .GroupBy(i => i.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();
        return new AgentToday(
            counts.FirstOrDefault(c => c.Key == InterviewStatus.Completed)?.Count ?? 0,
            counts.FirstOrDefault(c => c.Key == InterviewStatus.ScreenedOut)?.Count ?? 0,
            counts.Sum(c => c.Count),
            counts.Where(c => CallOutcomes.IsAnswered(c.Key)).Sum(c => c.Count));
    }
}
