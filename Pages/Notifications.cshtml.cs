using System.Security.Claims;
using BookingMusicStudio.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages;

[Authorize]
public sealed class NotificationsModel(
    ApplicationDbContext db,
    IConfiguration configuration) : PageModel
{
    public List<NotificationDisplay> Items { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostReadAsync(int id, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var notification = await db.Notifications
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (notification is null)
            return NotFound();
        notification.IsRead = true;
        await db.SaveChangesAsync(ct);
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var notifications = await db.Notifications
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(100)
            .ToListAsync(ct);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        Items = notifications.Select(x => new NotificationDisplay(x.Id, x.Title, x.Body, x.IsRead, x.CreatedAt,
            TimeZoneInfo.ConvertTimeFromUtc(x.CreatedAt, zone).ToString("yyyy年M月d日 HH:mm"))).ToList();
    }

    public sealed record NotificationDisplay(int Id, string Title, string Body, bool IsRead, DateTime CreatedAt, string LocalDate);
}
