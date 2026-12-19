using System.Security.Claims;
using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages;

[Authorize]
public sealed class MyReservationsModel(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    IConfiguration configuration) : PageModel
{
    public List<ReservationDisplay> Reservations { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostCancelAsync(int id, CancellationToken ct)
    {
        var reservation = await FindMineAsync(id, ct);
        if (reservation is null)
            return NotFound();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (reservation.Status is not (ReservationStatus.PendingPayment or ReservationStatus.Confirmed) ||
            now > reservation.StartAt.AddMinutes(-5))
        {
            ModelState.AddModelError(string.Empty, "予約の取消は利用開始5分前まで可能です。");
            await LoadAsync(ct);
            return Page();
        }
        reservation.Status = ReservationStatus.Canceled;
        reservation.CancelReason = CancelReason.ByUser;
        reservation.CanceledAt = now;
        reservation.Version++;
        db.Notifications.Add(new Notification
        {
            UserId = reservation.UserId,
            ReservationId = reservation.Id,
            Title = "予約を取り消しました",
            Body = $"{reservation.Studio.Name}のご予約を取り消しました。",
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCheckInAsync(int id, CancellationToken ct)
    {
        var reservation = await FindMineAsync(id, ct);
        if (reservation is null)
            return NotFound();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var openMinutes = int.TryParse(configuration["Reservation:CheckInOpensBeforeMinutes"], out var open) ? open : 15;
        var closeMinutes = int.TryParse(configuration["Reservation:AutoCancelAfterMinutes"], out var close) ? close : 10;
        if (reservation.Status != ReservationStatus.Confirmed ||
            now < reservation.StartAt.AddMinutes(-openMinutes) ||
            now > reservation.StartAt.AddMinutes(closeMinutes))
        {
            ModelState.AddModelError(string.Empty, "チェックインできる時間ではありません。開始15分前から開始10分後までに操作してください。");
            await LoadAsync(ct);
            return Page();
        }
        reservation.Status = ReservationStatus.CheckedIn;
        reservation.CheckedInAt = now;
        reservation.Version++;
        await db.SaveChangesAsync(ct);
        return RedirectToPage();
    }

    private async Task<Reservation?> FindMineAsync(int id, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return await db.Reservations.Include(x => x.Studio)
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var entities = await db.Reservations.Include(x => x.Studio)
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.StartAt)
            .Take(100)
            .ToListAsync(ct);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        Reservations = entities.Select(reservation =>
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(reservation.StartAt, zone);
            var mayCheckIn = reservation.Status == ReservationStatus.Confirmed &&
                now >= reservation.StartAt.AddMinutes(-15) && now <= reservation.StartAt.AddMinutes(10);
            var canModify = reservation.Status is ReservationStatus.PendingPayment or ReservationStatus.Confirmed &&
                now <= reservation.StartAt.AddMinutes(-5);
            var (text, css) = reservation.Status switch
            {
                ReservationStatus.Confirmed => ("予約確定", "status-confirmed"),
                ReservationStatus.CheckedIn => ("利用中", "status-active"),
                ReservationStatus.Completed => ("利用完了", "status-complete"),
                ReservationStatus.AutoCanceled => ("自動キャンセル", "status-canceled"),
                _ when reservation.Status == ReservationStatus.Canceled => ("取消済み", "status-canceled"),
                _ => ("決済待ち", "status-pending")
            };
            return new ReservationDisplay(reservation, local.ToString("yyyy年M月d日 (ddd) HH:mm"),
                text, css, mayCheckIn, canModify);
        }).ToList();
    }

    public sealed record ReservationDisplay(
        Reservation Reservation, string LocalDate, string StatusText, string StatusClass,
        bool CanCheckIn, bool CanModify);
}
