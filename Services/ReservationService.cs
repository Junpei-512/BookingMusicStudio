using System.Security.Cryptography;
using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Services;

public sealed record CreateReservationCommand(
    int StudioId,
    DateOnly Date,
    string StartTime,
    int DurationMinutes,
    int Headcount,
    bool UseGrandPiano,
    Dictionary<int, int> EquipmentQuantities,
    PaymentMethod PaymentMethod,
    string? Note);

public sealed class ReservationService(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    IConfiguration configuration)
{
    public async Task<Reservation> CreateAsync(string userId, CreateReservationCommand command, CancellationToken ct)
    {
        if (command.DurationMinutes is not (30 or 60 or 90 or 120))
            throw new DomainException("INVALID_DURATION", "利用時間は30分〜2時間の30分単位で選択してください");

        if (!TimeOnly.TryParse(command.StartTime, out var startTime) ||
            startTime.Minute is not (0 or 30) || startTime.Second != 0)
            throw new DomainException("INVALID_START_TIME", "選択できない開始時刻です");

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
            configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");
        var localStart = command.Date.ToDateTime(startTime, DateTimeKind.Unspecified);
        var localEnd = localStart.AddMinutes(command.DurationMinutes);
        var openTime = TimeOnly.Parse(configuration["Reservation:OpenTime"] ?? "10:00");
        var closeSetting = TimeOnly.Parse(configuration["Reservation:CloseTime"] ?? "23:00");
        var closingBoundary = command.Date.ToDateTime(closeSetting, DateTimeKind.Unspecified);
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(now, timeZone).Date;
        var lastDay = localToday.AddDays(int.Parse(configuration["Reservation:BookingWindowDays"] ?? "60"));

        if (command.Date < DateOnly.FromDateTime(localToday) || command.Date > DateOnly.FromDateTime(lastDay))
            throw new DomainException("OUT_OF_BOOKING_WINDOW", "予約できるのは本日から60日先までです");
        if (TimeOnly.FromDateTime(localStart) < openTime || localEnd > closingBoundary)
            throw new DomainException("INVALID_START_TIME", "営業時間内で利用終了する時間を選択してください");

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, timeZone);
        if (startUtc <= now)
            throw new DomainException("OUT_OF_BOOKING_WINDOW", "過去の時間は予約できません");

        var studio = await db.Studios.SingleOrDefaultAsync(x => x.Id == command.StudioId && x.IsActive, ct)
            ?? throw new DomainException("NOT_FOUND", "スタジオが見つかりません");
        if (command.Headcount < 1 || command.Headcount > studio.Capacity)
            throw new DomainException("CAPACITY_EXCEEDED", $"{studio.Name}は{studio.Capacity}人までご利用いただけます");
        if (command.UseGrandPiano && !studio.HasGrandPiano)
            throw new DomainException("PIANO_NOT_AVAILABLE", "グランドピアノは3番・7番スタジオのみご利用いただけます（3番はヤマハ、7番はカワイのピアノを置いています）");
        if (command.Note?.Length > 200)
            throw new DomainException("VALIDATION_ERROR", "備考は200文字以内で入力してください");
        if (command.PaymentMethod is not (PaymentMethod.Prepaid or PaymentMethod.Postpaid))
            throw new DomainException("VALIDATION_ERROR", "支払方法を選択してください");
        if (command.PaymentMethod == PaymentMethod.Prepaid)
            throw new DomainException("PAYMENT_NOT_CONFIGURED", "事前決済は現在準備中です。後払いを選択してください");

        var connection = (SqliteConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);
        await using var sqliteTransaction = connection.BeginTransaction(deferred: false);
        await using var transaction = await db.Database.UseTransactionAsync(sqliteTransaction, ct)
            ?? throw new InvalidOperationException("SQLite transaction could not be attached to the database context.");

        var overlap = await db.Reservations.AnyAsync(r =>
            r.StudioId == studio.Id &&
            Reservation.OccupyingStatuses.Contains(r.Status) &&
            r.StartAt < endUtc && startUtc < r.EndAt, ct);
        if (overlap)
            throw new DomainException("SLOT_UNAVAILABLE", "指定の時間帯はすでに予約されています");

        if (command.EquipmentQuantities.Any(x => x.Value < 0))
            throw new DomainException("VALIDATION_ERROR", "備品の数量が正しくありません");
        var requested = command.EquipmentQuantities.Where(x => x.Value > 0).ToArray();

        var equipmentIds = requested.Select(x => x.Key).ToArray();
        var equipmentList = await db.Equipments.Where(x => x.IsActive && equipmentIds.Contains(x.Id)).ToListAsync(ct);
        if (equipmentList.Count != equipmentIds.Distinct().Count())
            throw new DomainException("VALIDATION_ERROR", "選択された備品が見つかりません");

        foreach (var item in requested)
        {
            var equipment = equipmentList.Single(x => x.Id == item.Key);
            if (item.Value > equipment.MaxPerReservation)
                throw new DomainException("EQUIPMENT_LIMIT_EXCEEDED",
                    $"{equipment.Name}は1予約{equipment.MaxPerReservation}点までです");

            var inUse = await db.ReservationEquipments
                .Where(x => x.EquipmentId == equipment.Id &&
                            Reservation.OccupyingStatuses.Contains(x.Reservation.Status) &&
                            x.Reservation.StartAt < endUtc && startUtc < x.Reservation.EndAt)
                .SumAsync(x => (int?)x.Quantity, ct) ?? 0;
            if (equipment.StockQuantity - inUse < item.Value)
                throw new DomainException("EQUIPMENT_SHORTAGE",
                    $"{equipment.Name}の空きが不足しています（残り{Math.Max(0, equipment.StockQuantity - inUse)}点）");
        }

        var reservation = new Reservation
        {
            ReservationNo = $"R{TimeZoneInfo.ConvertTimeFromUtc(now, timeZone):yyMMdd}{RandomNumberGenerator.GetInt32(0, 100_000):D5}",
            UserId = userId,
            StudioId = studio.Id,
            Studio = studio,
            StartAt = startUtc,
            EndAt = endUtc,
            DurationMinutes = command.DurationMinutes,
            Headcount = command.Headcount,
            UseGrandPiano = command.UseGrandPiano,
            PaymentMethod = command.PaymentMethod,
            Status = ReservationStatus.Confirmed,
            CheckInToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim(),
            CreatedAt = now,
            Version = 1,
            Equipments = requested.Select(item =>
            {
                var equipment = equipmentList.Single(x => x.Id == item.Key);
                return new ReservationEquipment
                {
                    Equipment = equipment,
                    EquipmentId = equipment.Id,
                    Quantity = item.Value,
                    UnitFee = equipment.RentalFee
                };
            }).ToList()
        };
        reservation.TotalAmount = studio.HourlyRate * command.DurationMinutes / 60
            + (command.UseGrandPiano ? studio.GrandPianoFee : 0)
            + reservation.Equipments.Sum(x => x.UnitFee * x.Quantity);

        db.Reservations.Add(reservation);
        db.Notifications.Add(new Notification
        {
            UserId = userId,
            Reservation = reservation,
            Title = "ご予約を受け付けました",
            Body = $"{studio.Name}、{localStart:MM月dd日 HH:mm}から{command.DurationMinutes}分の予約が確定しました。",
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return reservation;
    }

    public async Task<Reservation> UpdateAsync(
        string userId,
        int reservationId,
        CreateReservationCommand command,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
            configuration["Reservation:TimeZone"] ?? "Asia/Tokyo");

        var connection = (SqliteConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);
        await using var sqliteTransaction = connection.BeginTransaction(deferred: false);
        await using var transaction = await db.Database.UseTransactionAsync(sqliteTransaction, ct)
            ?? throw new InvalidOperationException("SQLite transaction could not be attached to the database context.");

        var reservation = await db.Reservations
            .Include(x => x.Equipments)
            .SingleOrDefaultAsync(x => x.Id == reservationId && x.UserId == userId, ct)
            ?? throw new DomainException("NOT_FOUND", "予約が見つかりません");
        if (reservation.Status is not (ReservationStatus.PendingPayment or ReservationStatus.Confirmed) ||
            now > reservation.StartAt.AddMinutes(-5))
            throw new DomainException("INVALID_STATUS", "予約の変更は利用開始5分前まで可能です。");

        if (command.DurationMinutes is not (30 or 60 or 90 or 120))
            throw new DomainException("INVALID_DURATION", "利用時間は30分〜2時間の30分単位で選択してください");
        if (!TimeOnly.TryParse(command.StartTime, out var startTime) ||
            startTime.Minute is not (0 or 30) || startTime.Second != 0)
            throw new DomainException("INVALID_START_TIME", "選択できない開始時刻です");

        var localStart = command.Date.ToDateTime(startTime, DateTimeKind.Unspecified);
        var localEnd = localStart.AddMinutes(command.DurationMinutes);
        var openTime = TimeOnly.Parse(configuration["Reservation:OpenTime"] ?? "10:00");
        var closeTime = TimeOnly.Parse(configuration["Reservation:CloseTime"] ?? "23:00");
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(now, timeZone).Date;
        var lastDay = localToday.AddDays(int.Parse(configuration["Reservation:BookingWindowDays"] ?? "60"));
        if (command.Date < DateOnly.FromDateTime(localToday) || command.Date > DateOnly.FromDateTime(lastDay))
            throw new DomainException("OUT_OF_BOOKING_WINDOW", "予約できるのは本日から60日先までです");
        if (TimeOnly.FromDateTime(localStart) < openTime || localEnd > command.Date.ToDateTime(closeTime))
            throw new DomainException("INVALID_START_TIME", "営業時間内で利用終了する時間を選択してください");

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, timeZone);
        if (startUtc <= now)
            throw new DomainException("OUT_OF_BOOKING_WINDOW", "過去の時間は予約できません");

        var studio = await db.Studios.SingleOrDefaultAsync(x => x.Id == command.StudioId && x.IsActive, ct)
            ?? throw new DomainException("NOT_FOUND", "スタジオが見つかりません");
        if (command.Headcount < 1 || command.Headcount > studio.Capacity)
            throw new DomainException("CAPACITY_EXCEEDED", $"{studio.Name}は{studio.Capacity}人までご利用いただけます");
        if (command.UseGrandPiano && !studio.HasGrandPiano)
            throw new DomainException("PIANO_NOT_AVAILABLE", "グランドピアノは3番・7番スタジオのみご利用いただけます");

        var overlap = await db.Reservations.AnyAsync(r =>
            r.Id != reservation.Id &&
            r.StudioId == studio.Id &&
            Reservation.OccupyingStatuses.Contains(r.Status) &&
            r.StartAt < endUtc && startUtc < r.EndAt, ct);
        if (overlap)
            throw new DomainException("SLOT_UNAVAILABLE", "指定の時間帯はすでに予約されています");

        if (command.EquipmentQuantities.Any(x => x.Value < 0))
            throw new DomainException("VALIDATION_ERROR", "備品の数量が正しくありません");
        var requested = command.EquipmentQuantities.Where(x => x.Value > 0).ToArray();
        var equipmentIds = requested.Select(x => x.Key).ToArray();
        var equipmentList = await db.Equipments
            .Where(x => x.IsActive && equipmentIds.Contains(x.Id))
            .ToListAsync(ct);
        if (equipmentList.Count != equipmentIds.Distinct().Count())
            throw new DomainException("VALIDATION_ERROR", "選択された備品が見つかりません");

        foreach (var item in requested)
        {
            var equipment = equipmentList.Single(x => x.Id == item.Key);
            if (item.Value > equipment.MaxPerReservation)
                throw new DomainException("EQUIPMENT_LIMIT_EXCEEDED",
                    $"{equipment.Name}は1予約{equipment.MaxPerReservation}点までです");

            var inUse = await db.ReservationEquipments
                .Where(x => x.EquipmentId == equipment.Id &&
                            x.ReservationId != reservation.Id &&
                            Reservation.OccupyingStatuses.Contains(x.Reservation.Status) &&
                            x.Reservation.StartAt < endUtc && startUtc < x.Reservation.EndAt)
                .SumAsync(x => (int?)x.Quantity, ct) ?? 0;
            if (equipment.StockQuantity - inUse < item.Value)
                throw new DomainException("EQUIPMENT_SHORTAGE",
                    $"{equipment.Name}の空きが不足しています（残り{Math.Max(0, equipment.StockQuantity - inUse)}点）");
        }

        foreach (var oldItem in reservation.Equipments.ToList())
        {
            var newItem = requested.SingleOrDefault(x => x.Key == oldItem.EquipmentId);
            if (newItem.Value == 0)
                db.ReservationEquipments.Remove(oldItem);
            else
            {
                oldItem.Quantity = newItem.Value;
                oldItem.UnitFee = equipmentList.Single(x => x.Id == oldItem.EquipmentId).RentalFee;
            }
        }

        foreach (var item in requested.Where(x =>
                     reservation.Equipments.All(oldItem => oldItem.EquipmentId != x.Key)))
        {
            var equipment = equipmentList.Single(x => x.Id == item.Key);
            reservation.Equipments.Add(new ReservationEquipment
            {
                ReservationId = reservation.Id,
                EquipmentId = equipment.Id,
                Equipment = equipment,
                Quantity = item.Value,
                UnitFee = equipment.RentalFee
            });
        }

        reservation.StudioId = studio.Id;
        reservation.Studio = studio;
        reservation.StartAt = startUtc;
        reservation.EndAt = endUtc;
        reservation.DurationMinutes = command.DurationMinutes;
        reservation.Headcount = command.Headcount;
        reservation.UseGrandPiano = command.UseGrandPiano;
        reservation.TotalAmount = studio.HourlyRate * command.DurationMinutes / 60
            + (command.UseGrandPiano ? studio.GrandPianoFee : 0)
            + requested.Sum(item => equipmentList.Single(x => x.Id == item.Key).RentalFee * item.Value);
        reservation.Version++;

        db.Notifications.Add(new Notification
        {
            UserId = userId,
            ReservationId = reservation.Id,
            Title = "ご予約を変更しました",
            Body = $"{studio.Name}、{localStart:MM月dd日 HH:mm}から{command.DurationMinutes}分の予約に変更しました。",
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return reservation;
    }
}
