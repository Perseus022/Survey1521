using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Survey1521.Data;
using Survey1521.Endpoints;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class InterviewModel(AppDb db, Clock clock) : PageModel
{
    public InterviewApi.AgentToday Today { get; private set; } = new(0, 0, 0, 0);

    public async Task OnGetAsync()
    {
        var agentId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        Today = await InterviewApi.AgentTodayAsync(db, clock, agentId);
    }
}
