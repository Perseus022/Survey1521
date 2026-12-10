namespace Survey1521.Survey;

/// <summary>Configuration. Target, field days and productivity are only the initial goals: the manager changes them on the Settings page.</summary>
public class SurveyOptions
{
    public int TargetInterviews { get; set; } = 28000;
    public int FieldDays { get; set; } = 15;
    // Planning assumptions until the manager saves goals (then measured figures replace them as calls come in).
    public int AnswerRatePct { get; set; } = 30;
    public int CompletionOfAnsweredPct { get; set; } = 60;
    public double InterviewMinutes { get; set; } = 8;
    public double AnsweredOtherMinutes { get; set; } = 2;
    public double UnansweredMinutes { get; set; } = 1;
    public double AgentHoursPerDay { get; set; } = 6;
    /// <summary>Time zone used for submission times and "today". Windows and IANA ids both work.</summary>
    public string TimeZone { get; set; } = "Europe/Athens";
}

public class Clock(Microsoft.Extensions.Options.IOptions<SurveyOptions> options)
{
    readonly TimeZoneInfo _tz = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _tz);
    public DateTime Today => Now.Date;
}
