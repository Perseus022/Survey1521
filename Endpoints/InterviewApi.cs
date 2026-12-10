using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Endpoints;

public record SubmitInterviewRequest(Guid SubmissionKey, Dictionary<string, string[]>? Answers);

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

        var result = AnswerValidator.Validate(request.Answers);
        if (!result.IsValid)
            return Results.BadRequest(new { errors = result.Errors });

        var interview = new Interview
        {
            AgentId = agentId,
            SubmittedAt = clock.Now,
            Status = result.Status,
            SubmissionKey = request.SubmissionKey,
            Answers = result.Answers,
        };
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
        var (completed, screened) = await AgentTodayAsync(db, clock, agentId);
        return new { id, status = status.ToString(), todayCompleted = completed, todayScreenedOut = screened };
    }

    public static async Task<(int Completed, int ScreenedOut)> AgentTodayAsync(AppDb db, Clock clock, int agentId)
    {
        var today = clock.Today;
        var counts = await db.Interviews
            .Where(i => i.AgentId == agentId && i.SubmittedAt >= today)
            .GroupBy(i => i.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();
        return (counts.FirstOrDefault(c => c.Key == InterviewStatus.Completed)?.Count ?? 0,
                counts.FirstOrDefault(c => c.Key == InterviewStatus.ScreenedOut)?.Count ?? 0);
    }
}
