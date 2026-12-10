namespace Survey1521.Survey;

public class SurveyOptions
{
    public int TargetInterviews { get; set; } = 28000;
    public int FieldDays { get; set; } = 15;
    /// <summary>Time zone used for submission times and "today". Windows and IANA ids both work.</summary>
    public string TimeZone { get; set; } = "Europe/Athens";

    public int DailyTarget => (int)Math.Ceiling(TargetInterviews / (double)Math.Max(1, FieldDays));
}

public class Clock(Microsoft.Extensions.Options.IOptions<SurveyOptions> options)
{
    readonly TimeZoneInfo _tz = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _tz);
    public DateTime Today => Now.Date;
}
