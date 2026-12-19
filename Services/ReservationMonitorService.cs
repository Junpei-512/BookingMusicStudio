using BookingMusicStudio.Data;
using BookingMusicStudio.Domain;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Services;

public sealed class ReservationMonitorService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<ReservationMonitorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = int.TryParse(configuration["Reservation:MonitorIntervalSeconds"], out var seconds)
            ? Math.Max(5, seconds) : 60;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds), timeProvider);

        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var graceMinutes = int.TryParse(configuration["Reservation:AutoCancelAfterMinutes"], out var grace)
                    ? grace : 10;
                var noShows = await db.Reservations
                    .Where(x => x.Status == ReservationStatus.Confirmed &&
                                x.StartAt < now.AddMinutes(-graceMinutes))
                    .ToListAsync(stoppingToken);
                foreach (var reservation in noShows)
                {
                    reservation.Status = ReservationStatus.AutoCanceled;
                    reservation.CancelReason = CancelReason.NoCheckIn;
                    reservation.CanceledAt = now;
                    reservation.Version++;
                    db.Notifications.Add(new Notification
                    {
                        UserId = reservation.UserId,
                        ReservationId = reservation.Id,
                        Title = "予約を自動キャンセルしました",
                        Body = $"{reservation.Studio.Name}の予約は、開始時刻から10分を過ぎてもチェックインがなかったため自動キャンセルされました。",
                        CreatedAt = now
                    });
                }

                var ending = await db.Reservations
                    .Where(x => x.Status == ReservationStatus.CheckedIn &&
                                x.EndingNotifiedAt == null &&
                                x.EndAt <= now.AddMinutes(5) && x.EndAt > now)
                    .ToListAsync(stoppingToken);
                foreach (var reservation in ending)
                {
                    reservation.EndingNotifiedAt = now;
                    db.Notifications.Add(new Notification
                    {
                        UserId = reservation.UserId,
                        ReservationId = reservation.Id,
                        Title = "まもなく利用終了です",
                        Body = $"{reservation.Studio.Name}の利用終了まであと5分です。",
                        CreatedAt = now
                    });
                }

                var completed = await db.Reservations
                    .Where(x => x.Status == ReservationStatus.CheckedIn && x.EndAt <= now)
                    .ToListAsync(stoppingToken);
                foreach (var reservation in completed)
                {
                    reservation.Status = ReservationStatus.Completed;
                    reservation.Version++;
                }

                var expiredHolds = await db.Reservations
                    .Where(x => x.Status == ReservationStatus.PendingPayment &&
                                x.HoldExpiresAt <= now)
                    .ToListAsync(stoppingToken);
                foreach (var reservation in expiredHolds)
                {
                    reservation.Status = ReservationStatus.Canceled;
                    reservation.CancelReason = CancelReason.PaymentTimeout;
                    reservation.CanceledAt = now;
                    reservation.Version++;
                    db.Notifications.Add(new Notification
                    {
                        UserId = reservation.UserId,
                        ReservationId = reservation.Id,
                        Title = "お支払い期限が切れました",
                        Body = "お支払いが確認できなかったため、仮押さえを解除しました。",
                        CreatedAt = now
                    });
                }

                await db.SaveChangesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "予約の定期処理に失敗しました。次回の実行時に再試行します。");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
