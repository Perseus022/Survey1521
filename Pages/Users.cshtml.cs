using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Security;

namespace Survey1521.Pages;

public partial class UsersModel(AppDb db) : PageModel
{
    public List<AppUser> Users { get; private set; } = new();
    public int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [BindProperty] public string NewUsername { get; set; } = "";
    [BindProperty] public string NewDisplayName { get; set; } = "";
    [BindProperty] public string NewRole { get; set; } = Roles.Agent;
    [BindProperty] public string NewPassword { get; set; } = "";

    [TempData] public string? Message { get; set; }
    public string? Error { get; set; }

    [GeneratedRegex("^[a-zA-Z0-9._-]{2,50}$")]
    private static partial Regex UsernamePattern();

    public async Task OnGetAsync() => await LoadAsync();

    async Task LoadAsync() =>
        Users = await db.Users.AsNoTracking().OrderBy(u => u.Role).ThenBy(u => u.Username).ToListAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var username = NewUsername.Trim();
        if (!UsernamePattern().IsMatch(username))
            Error = "Το όνομα χρήστη πρέπει να έχει 2–50 λατινικούς χαρακτήρες, αριθμούς ή . _ -";
        else if (string.IsNullOrWhiteSpace(NewDisplayName))
            Error = "Συμπληρώστε το ονοματεπώνυμο.";
        else if (!Roles.All.Contains(NewRole))
            Error = "Μη έγκυρος ρόλος.";
        else if (NewPassword.Length < PasswordHasher.MinLength)
            Error = $"Ο κωδικός πρέπει να έχει τουλάχιστον {PasswordHasher.MinLength} χαρακτήρες.";
        else if (await db.Users.AnyAsync(u => u.Username == username))
            Error = $"Υπάρχει ήδη χρήστης «{username}».";

        if (Error is not null)
        {
            await LoadAsync();
            return Page();
        }

        db.Users.Add(new AppUser
        {
            Username = username,
            DisplayName = NewDisplayName.Trim(),
            Role = NewRole,
            PasswordHash = PasswordHasher.Hash(NewPassword),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        Message = $"Δημιουργήθηκε ο χρήστης «{username}».";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostResetPasswordAsync(int id, string password)
    {
        var user = await db.Users.FindAsync(id);
        if (user is null) return NotFound();
        if ((password ?? "").Length < PasswordHasher.MinLength)
        {
            Error = $"Ο κωδικός πρέπει να έχει τουλάχιστον {PasswordHasher.MinLength} χαρακτήρες.";
            await LoadAsync();
            return Page();
        }
        user.PasswordHash = PasswordHasher.Hash(password!);
        await db.SaveChangesAsync();
        Message = $"Άλλαξε ο κωδικός του χρήστη «{user.Username}».";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleActiveAsync(int id)
    {
        var user = await db.Users.FindAsync(id);
        if (user is null) return NotFound();
        if (user.Id == CurrentUserId)
        {
            Error = "Δεν μπορείτε να απενεργοποιήσετε τον δικό σας λογαριασμό.";
            await LoadAsync();
            return Page();
        }
        user.IsActive = !user.IsActive;
        await db.SaveChangesAsync();
        Message = user.IsActive ? $"Ενεργοποιήθηκε ο χρήστης «{user.Username}»." : $"Απενεργοποιήθηκε ο χρήστης «{user.Username}».";
        return RedirectToPage();
    }
}
