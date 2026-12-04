using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Santa.Api.Services;

public sealed class SantaScheduler(IServiceScopeFactory scopeFactory, SecretSantaDrawService drawService, INotificationClient notifications, ILogger<SantaScheduler> logger) : BackgroundService
{
    private static readonly SemaphoreSlim RunLock = new(1, 1);
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunLock.WaitAsync(stoppingToken);
            try { await ProcessDueGroups(stoppingToken); }
            catch (Exception exception) when (exception is not OperationCanceledException) { logger.LogError(exception, "Santa scheduler pass failed"); }
            finally { RunLock.Release(); }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    private async Task ProcessDueGroups(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
        var dueGroups = await db.SantaGroups.Include(group => group.Members).Include(group => group.Exclusions)
            .Where(group => group.DrawnAt == null && group.DrawDate <= DateTime.UtcNow).ToListAsync(ct);
        foreach (var group in dueGroups)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                await db.Entry(group).ReloadAsync(ct);
                if (group.DrawnAt != null) continue;
                var assignments = drawService.Draw(group.Members.Select(member => member.Id).ToArray(), group.Exclusions.Select(pair => (pair.GiverId, pair.RecipientId)));
                foreach (var (giverId, recipientId) in assignments)
                    db.DrawAssignments.Add(new Santa.Api.Domain.DrawAssignment { GroupId = group.Id, GiverId = giverId, RecipientId = recipientId });
                group.DrawnAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                await notifications.NotifyDrawCompleted(group.Id, ct);
            }
            catch (DbUpdateException exception)
            {
                await transaction.RollbackAsync(ct);
                logger.LogInformation(exception, "Group {GroupId} was drawn by another worker", group.Id);
                db.ChangeTracker.Clear();
            }
        }

        var reminders = await db.SantaGroups.Where(group => !group.ReminderSent && group.GiftExchangeDate.Date <= DateTime.UtcNow.Date.AddDays(1) && group.GiftExchangeDate.Date >= DateTime.UtcNow.Date && group.DrawnAt != null).ToListAsync(ct);
        foreach (var group in reminders)
        {
            group.ReminderSent = true;
            await db.SaveChangesAsync(ct);
            await notifications.NotifyExchangeReminder(group.Id, ct);
        }
    }
}
