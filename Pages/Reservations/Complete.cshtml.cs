using System.Security.Claims;
using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages.Reservations;

[Authorize]
public sealed class CompleteModel(
    ApplicationDbContext db,
    IConfiguration configuration) : PageModel
{
    public Reservation? Reservation { get; private set; }
    public string LocalStart { get; private set; } = "";
    public string LocalEnd { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Reservation = await db.Reservations.Include(x => x.Studio)
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (Reservation is null)
            return NotFound();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        LocalStart = TimeZoneInfo.ConvertTimeFromUtc(Reservation.StartAt, zone).ToString("yyyy年M月d日 HH:mm");
        LocalEnd = TimeZoneInfo.ConvertTimeFromUtc(Reservation.EndAt, zone).ToString("HH:mm");
        return Page();
    }
}
