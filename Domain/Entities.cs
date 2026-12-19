using Microsoft.AspNetCore.Identity;

namespace BookingMusicStudio.Domain;

public sealed class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public bool EmailNotificationEnabled { get; set; } = true;
    public bool IsSuspended { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Studio
{
    public int Id { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public int Capacity { get; set; }
    public bool HasGrandPiano { get; set; }
    public int HourlyRate { get; set; }
    public int GrandPianoFee { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Equipment
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int StockQuantity { get; set; }
    public int MaxPerReservation { get; set; }
    public int RentalFee { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum ReservationStatus
{
    PendingPayment,
    Confirmed,
    CheckedIn,
    Completed,
    Canceled,
    AutoCanceled
}

public enum PaymentMethod
{
    Prepaid = 1,
    Postpaid = 2
}

public enum CancelReason
{
    ByUser = 1,
    NoCheckIn = 2,
    ByAdmin = 3,
    PaymentTimeout = 4
}

public sealed class Reservation
{
    public int Id { get; set; }
    public string ReservationNo { get; set; } = "";
    public string UserId { get; set; } = "";
    public int StudioId { get; set; }
    public Studio Studio { get; set; } = null!;
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public int DurationMinutes { get; set; }
    public int Headcount { get; set; }
    public bool UseGrandPiano { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public ReservationStatus Status { get; set; }
    public int TotalAmount { get; set; }
    public string CheckInToken { get; set; } = "";
    public DateTime? CheckedInAt { get; set; }
    public DateTime? CanceledAt { get; set; }
    public CancelReason? CancelReason { get; set; }
    public DateTime? HoldExpiresAt { get; set; }
    public DateTime? EndingNotifiedAt { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public int Version { get; set; }
    public List<ReservationEquipment> Equipments { get; set; } = [];

    public static ReservationStatus[] OccupyingStatuses =>
        [ReservationStatus.PendingPayment, ReservationStatus.Confirmed, ReservationStatus.CheckedIn];
}

public sealed class ReservationEquipment
{
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public int EquipmentId { get; set; }
    public Equipment Equipment { get; set; } = null!;
    public int Quantity { get; set; }
    public int UnitFee { get; set; }
}

public sealed class Notification
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public int? ReservationId { get; set; }
    public Reservation? Reservation { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
