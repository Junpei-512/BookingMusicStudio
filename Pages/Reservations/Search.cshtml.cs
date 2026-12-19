using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Pages.Reservations;

public sealed class SearchModel(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    IConfiguration configuration) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public DateOnly Date { get; set; }
    [BindProperty(SupportsGet = true)]
    public int? Headcount { get; set; }
    [BindProperty(SupportsGet = true)]
    public bool Piano { get; set; }
    public DateOnly Today { get; private set; }
    public DateOnly LastDay { get; private set; }
    public List<string> Slots { get; private set; } = [];
    public List<RoomAvailability> Rooms { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, zone));
        LastDay = Today.AddDays(int.TryParse(configuration["Reservation:BookingWindowDays"], out var days) ? days : 60);
        if (Date < Today || Date > LastDay)
            Date = Today;

        Slots = Enumerable.Range(0, 26).Select(i => new TimeOnly(10, 0).AddMinutes(i * 30).ToString("HH:mm")).ToList();
        var localStart = Date.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Unspecified);
        var localEnd = Date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);
        var bookings = await db.Reservations
            .Where(x => Reservation.OccupyingStatuses.Contains(x.Status) && x.StartAt < endUtc && startUtc < x.EndAt)
            .Select(x => new { x.StudioId, x.StartAt, x.EndAt })
            .ToListAsync(ct);
        var studios = await db.Studios.Where(x => x.IsActive).OrderBy(x => x.Number).ToListAsync(ct);

        Rooms = studios
            .Where(x => (!Headcount.HasValue || x.Capacity >= Headcount.Value) && (!Piano || x.HasGrandPiano))
            .Select(studio => new RoomAvailability(studio, Slots.Select(slot =>
            {
                var localSlot = Date.ToDateTime(TimeOnly.Parse(slot), DateTimeKind.Unspecified);
                var utcSlot = TimeZoneInfo.ConvertTimeToUtc(localSlot, zone);
                return new SlotAvailability(slot, !bookings.Any(x =>
                    x.StudioId == studio.Id && x.StartAt < utcSlot.AddMinutes(30) && utcSlot < x.EndAt));
            }).ToList()))
            .ToList();
    }

    public sealed record SlotAvailability(string Time, bool IsAvailable);
    public sealed record RoomAvailability(Studio Studio, List<SlotAvailability> Availability);
}
