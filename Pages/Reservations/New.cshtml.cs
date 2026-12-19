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
public sealed class NewModel(
    ApplicationDbContext db,
    ReservationService reservationService,
    TimeProvider timeProvider,
    IConfiguration configuration) : PageModel
{
    [BindProperty]
    public ReservationInput Input { get; set; } = new();
    public List<Studio> Studios { get; private set; } = [];
    public List<Equipment> Equipments { get; private set; } = [];
    public List<string> StartTimes { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public DateOnly LastDay { get; private set; }

    public async Task OnGetAsync(int? studioId, string? date, string? startTime, CancellationToken ct)
    {
        await LoadOptionsAsync(ct);
        if (studioId.HasValue)
            Input.StudioId = studioId.Value;
        if (DateOnly.TryParse(date, out var selectedDate))
            Input.Date = selectedDate;
        if (startTime is not null && StartTimes.Contains(startTime))
            Input.StartTime = startTime!;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await LoadOptionsAsync(ct);
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null)
                return Challenge();
            var reservation = await reservationService.CreateAsync(userId,
                new CreateReservationCommand(Input.StudioId, Input.Date, Input.StartTime,
                    Input.DurationMinutes, Input.Headcount, Input.UseGrandPiano,
                    Input.EquipmentQuantities, Input.PaymentMethod, Input.Note), ct);
            return RedirectToPage("/Reservations/Complete", new { id = reservation.Id });
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        return Page();
    }

    private async Task LoadOptionsAsync(CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, zone));
        LastDay = Today.AddDays(int.TryParse(configuration["Reservation:BookingWindowDays"], out var days) ? days : 60);
        Studios = await db.Studios.Where(x => x.IsActive).OrderBy(x => x.Number).ToListAsync(ct);
        Equipments = await db.Equipments.Where(x => x.IsActive).OrderBy(x => x.Id).ToListAsync(ct);
        StartTimes = Enumerable.Range(0, 26).Select(i => new TimeOnly(10, 0).AddMinutes(30 * i).ToString("HH:mm")).ToList();
        if (string.IsNullOrEmpty(Input.StartTime))
            Input.StartTime = StartTimes[0];
    }

    public sealed class ReservationInput
    {
        public int StudioId { get; set; }
        public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public string StartTime { get; set; } = "10:00";
        public int DurationMinutes { get; set; } = 60;
        public int Headcount { get; set; } = 1;
        public bool UseGrandPiano { get; set; }
        public Dictionary<int, int> EquipmentQuantities { get; set; } = [];
        public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Postpaid;
        public string? Note { get; set; }
    }
}
