using System.Security.Claims;
using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using BookingMusicStudio.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages.Reservations;

[Authorize]
public sealed class EditModel(
    ApplicationDbContext db,
    ReservationService reservationService,
    TimeProvider timeProvider,
    IConfiguration configuration) : PageModel
{
    [BindProperty]
    public ReservationInput Input { get; set; } = new();
    public Reservation? Reservation { get; private set; }
    public List<Studio> Studios { get; private set; } = [];
    public List<Equipment> Equipments { get; private set; } = [];
    public List<string> StartTimes { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public DateOnly LastDay { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        await LoadOptionsAsync(ct);
        Reservation = await FindMineAsync(id, ct);
        if (Reservation is null || !CanModify(Reservation))
            return NotFound();

        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        var localStart = TimeZoneInfo.ConvertTimeFromUtc(Reservation.StartAt, zone);
        Input = new ReservationInput
        {
            Date = DateOnly.FromDateTime(localStart),
            StudioId = Reservation.StudioId,
            StartTime = localStart.ToString("HH:mm"),
            DurationMinutes = Reservation.DurationMinutes,
            Headcount = Reservation.Headcount,
            UseGrandPiano = Reservation.UseGrandPiano,
            EquipmentQuantities = Reservation.Equipments.ToDictionary(x => x.EquipmentId, x => x.Quantity)
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, CancellationToken ct)
    {
        await LoadOptionsAsync(ct);
        Reservation = await FindMineAsync(id, ct);
        if (Reservation is null || !CanModify(Reservation))
            return NotFound();
        if (!ModelState.IsValid)
            return Page();

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return Challenge();
        try
        {
            await reservationService.UpdateAsync(userId, id,
                new CreateReservationCommand(Input.StudioId, Input.Date, Input.StartTime,
                    Input.DurationMinutes, Input.Headcount, Input.UseGrandPiano,
                    Input.EquipmentQuantities, Reservation.PaymentMethod, Reservation.Note), ct);
            return RedirectToPage("/MyReservations");
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, "予約の状態が更新されています。マイ予約を再読み込みしてください。");
        }
        return Page();
    }

    private async Task<Reservation?> FindMineAsync(int id, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return await db.Reservations
            .Include(x => x.Studio)
            .Include(x => x.Equipments)
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
    }

    private bool CanModify(Reservation reservation)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return reservation.Status is ReservationStatus.PendingPayment or ReservationStatus.Confirmed &&
            now <= reservation.StartAt.AddMinutes(-5);
    }

    private async Task LoadOptionsAsync(CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, zone));
        LastDay = Today.AddDays(int.TryParse(configuration["Reservation:BookingWindowDays"], out var days) ? days : 60);
        Studios = await db.Studios.Where(x => x.IsActive).OrderBy(x => x.Number).ToListAsync(ct);
        Equipments = await db.Equipments.Where(x => x.IsActive).OrderBy(x => x.Id).ToListAsync(ct);
        StartTimes = Enumerable.Range(0, 26).Select(i => new TimeOnly(10, 0).AddMinutes(30 * i).ToString("HH:mm")).ToList();
    }

    public sealed class ReservationInput
    {
        public DateOnly Date { get; set; }
        public int StudioId { get; set; }
        public string StartTime { get; set; } = "10:00";
        public int DurationMinutes { get; set; } = 60;
        public int Headcount { get; set; } = 1;
        public bool UseGrandPiano { get; set; }
        public Dictionary<int, int> EquipmentQuantities { get; set; } = [];
    }
}
