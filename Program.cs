using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Endpoints;
using Survey1521.Security;
using Survey1521.Survey;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<SurveyOptions>(builder.Configuration.GetSection("Survey"));
builder.Services.AddSingleton<Clock>();
builder.Services.AddScoped<GoalStore>();

builder.Services.AddDbContext<AppDb>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("SurveyDb")
                   ?? throw new InvalidOperationException("Connection string 'SurveyDb' is missing.")));

// Keys that protect the sign-in cookie are kept on disk, so agents stay signed in when the app restarts.
var keysPath = builder.Configuration["DataProtectionKeysPath"] is { Length: > 0 } p
    ? p : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Survey1521")
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Login";
        o.AccessDeniedPath = "/"; // the home page sends each role to its own start page
        o.Cookie.Name = "Survey1521.Auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.ExpireTimeSpan = TimeSpan.FromHours(10);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = ctx => ApiAwareRedirect(ctx, StatusCodes.Status401Unauthorized);
        o.Events.OnRedirectToAccessDenied = ctx => ApiAwareRedirect(ctx, StatusCodes.Status403Forbidden);
        o.Events.OnValidatePrincipal = async ctx =>
        {
            // A disabled account, or one whose role changed, is signed out at its next request.
            var id = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var role = ctx.Principal?.FindFirstValue(ClaimTypes.Role);
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDb>();
            var ok = int.TryParse(id, out var userId) &&
                     await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.Role == role);
            if (!ok)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("Manager", p => p.RequireRole(Roles.Manager));
    o.AddPolicy("Interviewer", p => p.RequireRole(Roles.Agent, Roles.Manager));
});

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/");
    o.Conventions.AllowAnonymousToPage("/Login");
    o.Conventions.AuthorizePage("/Interview", "Interviewer");
    o.Conventions.AuthorizePage("/Dashboard", "Manager");
    o.Conventions.AuthorizePage("/Results", "Manager");
    o.Conventions.AuthorizePage("/Users", "Manager");
    o.Conventions.AuthorizePage("/Settings", "Manager");
    o.Conventions.AuthorizePage("/TrialData", "Manager");
});
builder.Services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.MapInterviewApi();
app.MapExports();

await InitializeDatabaseAsync(app);

app.Run();

static Task ApiAwareRedirect(RedirectContext<CookieAuthenticationOptions> ctx, int status)
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/export"))
        ctx.Response.StatusCode = status;
    else
        ctx.Response.Redirect(ctx.RedirectUri);
    return Task.CompletedTask;
}

static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    var log = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    // Creates the tables if the database does not exist or is empty.
    await db.Database.EnsureCreatedAsync();

    // EnsureCreated does not add tables to an existing database: add the goals table if it is missing.
    await db.Database.ExecuteSqlRawAsync("""
        IF OBJECT_ID(N'dbo.SurveyGoals', N'U') IS NULL
        CREATE TABLE dbo.SurveyGoals (
            Id int NOT NULL CONSTRAINT PK_SurveyGoals PRIMARY KEY,
            TargetInterviews int NOT NULL,
            FieldDays int NOT NULL,
            StartDate date NULL,
            WorkDaysPerWeek int NOT NULL,
            AnswerRatePct int NOT NULL,
            CompletionOfAnsweredPct int NOT NULL,
            InterviewMinutes float NOT NULL,
            AnsweredOtherMinutes float NOT NULL,
            UnansweredMinutes float NOT NULL,
            AgentHoursPerDay float NOT NULL,
            AgentsAvailable int NULL,
            UpdatedAt datetime2 NOT NULL,
            UpdatedBy nvarchar(50) NULL)
        """);

    if (!await db.Users.AnyAsync())
    {
        var password = app.Configuration["Seed:AdminPassword"];
        var generated = string.IsNullOrWhiteSpace(password);
        if (generated) password = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(9));

        db.Users.Add(new AppUser
        {
            Username = "admin",
            DisplayName = "Διαχειριστής",
            Role = Roles.Manager,
            PasswordHash = PasswordHasher.Hash(password!),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        if (generated)
            log.LogWarning("Created the first manager account 'admin' with password: {Password} — change it after signing in.", password);
        else
            log.LogInformation("Created the first manager account 'admin' with the password from Seed:AdminPassword.");
    }
}
