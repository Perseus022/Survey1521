using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Security;

namespace Survey1521.Pages;

public class LoginModel(AppDb db) : PageModel
{
    [BindProperty] public string Username { get; set; } = "";
    [BindProperty] public string Password { get; set; } = "";
    public string? Error { get; set; }

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        var name = Username.Trim();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == name);
        if (user is null || !user.IsActive || !PasswordHasher.Verify(Password, user.PasswordHash))
        {
            Error = "Λάθος όνομα χρήστη ή κωδικός, ή ο λογαριασμός είναι ανενεργός.";
            return Page();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("display_name", user.DisplayName),
            new(ClaimTypes.Role, user.Role),
        };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return Redirect(user.Role == Roles.Manager ? "/Dashboard" : "/Interview");
    }
}
