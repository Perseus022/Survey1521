using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Survey1521.Data;
using Survey1521.Endpoints;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class InterviewModel(AppDb db, Clock clock) : PageModel
{
    public int TodayCompleted { get; private set; }
    public int TodayScreenedOut { get; private set; }

    public async Task OnGetAsync()
    {
        var agentId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        (TodayCompleted, TodayScreenedOut) = await InterviewApi.AgentTodayAsync(db, clock, agentId);
    }
}
