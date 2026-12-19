using System.Security.Claims;
using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages;

public class IndexModel(ApplicationDbContext db, TimeProvider timeProvider, IConfiguration configuration) : PageModel
{
    public Reservation? NextReservation { get; private set; }
    public string? LocalStart { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        NextReservation = await db.Reservations.Include(x => x.Studio)
            .Where(x => x.UserId == userId &&
                        x.StartAt >= now &&
                        (x.Status == ReservationStatus.Confirmed || x.Status == ReservationStatus.CheckedIn))
            .OrderBy(x => x.StartAt)
            .FirstOrDefaultAsync(ct);
        if (NextReservation is not null)
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
            LocalStart = TimeZoneInfo.ConvertTimeFromUtc(NextReservation.StartAt, zone).ToString("yyyy年M月d日 (ddd) HH:mm");
        }
    }
}
