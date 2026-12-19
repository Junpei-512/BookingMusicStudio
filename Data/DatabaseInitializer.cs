using BookingMusicStudio.Domain;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        if (await db.Studios.AnyAsync(ct))
            return;

        db.Studios.AddRange(
            (new[] { 3, 3, 3, 5, 5, 5, 10, 10, 10, 10 })
                .Select((capacity, index) => new Studio
                {
                    Number = index + 1,
                    Name = $"ST-{index + 1}",
                    Capacity = capacity,
                    HasGrandPiano = index is 2 or 6,
                    IsActive = true
                }));
        db.Equipments.AddRange(
            new Equipment { Code = "MUSIC_STAND", Name = "譜面台", StockQuantity = 30, MaxPerReservation = 10 },
            new Equipment { Code = "DIGITAL_PIANO", Name = "電子ピアノ", StockQuantity = 5, MaxPerReservation = 2 },
            new Equipment { Code = "KEYBOARD", Name = "キーボード", StockQuantity = 5, MaxPerReservation = 2 },
            new Equipment { Code = "MICROPHONE", Name = "マイク", StockQuantity = 20, MaxPerReservation = 6 });
        await db.SaveChangesAsync(ct);
    }
}
