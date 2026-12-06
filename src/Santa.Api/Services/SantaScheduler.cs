namespace Santa.Api.Services;

public sealed class SantaScheduler(
    IServiceScopeFactory scopeFactory,
    INotificationClient notificationClient,
    ILogger<SantaScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunScheduledTasks(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Santa scheduler pass failed");
            }

            await Task.Delay(PollInterval, stoppingToken);
        }
    }

    private async Task RunScheduledTasks(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
        var groupService = scope.ServiceProvider.GetRequiredService<SantaGroupService>();
        var notificationService = scope.ServiceProvider.GetRequiredService<AppNotificationService>();
        var emailOutboxService = scope.ServiceProvider.GetRequiredService<EmailOutboxService>();

        var nowUtc = DateTime.UtcNow;
        await DrawDueGroups(dbContext, groupService, nowUtc, cancellationToken);
        await SendUpcomingExchangeReminders(dbContext, notificationService, nowUtc, cancellationToken);
        await emailOutboxService.SendPending(cancellationToken);
    }

    private async Task DrawDueGroups(
        SantaDbContext dbContext,
        SantaGroupService groupService,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var dueGroups = await dbContext.SantaGroups
            .AsSplitQuery()
            .Include(group => group.Members)
            .Include(group => group.Exclusions)
            .Where(group => group.DrawnAt == null && group.DrawDate <= nowUtc)
            .ToListAsync(cancellationToken);

        foreach (var group in dueGroups)
        {
            if (group.Members.Count < 3)
            {
                continue;
            }

            try
            {
                await groupService.TryDrawScheduledGroup(group, cancellationToken);
            }
            catch (DrawException exception)
            {
                dbContext.ChangeTracker.Clear();
                logger.LogWarning(exception, "Automatic draw skipped for group {GroupId}", group.Id);
            }
            catch (DbUpdateException exception)
            {
                logger.LogError(exception, "Automatic draw failed to persist for group {GroupId}", group.Id);
            }
        }
    }

    private async Task SendUpcomingExchangeReminders(
        SantaDbContext dbContext,
        AppNotificationService notificationService,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var todayUtc = nowUtc.Date;
        var groupsDueForReminder = await dbContext.SantaGroups
            .Include(group => group.Members)
            .Where(group => !group.ReminderSent
                && group.DrawnAt != null
                && group.GiftExchangeDate.Date >= todayUtc
                && group.GiftExchangeDate.Date <= todayUtc.AddDays(1))
            .ToListAsync(cancellationToken);

        foreach (var group in groupsDueForReminder)
        {
            await notificationService.AddForGroupMembers(
                group,
                "exchange-reminder",
                "Скоро обмен подарками",
                $"Обмен в группе «{group.Name}» состоится {group.GiftExchangeDate:dd.MM.yyyy}. Пора подготовить подарок!",
                $"exchange-reminder:{group.Id}",
                cancellationToken);

            group.ReminderSent = true;
            await dbContext.SaveChangesAsync(cancellationToken);
            await notificationClient.NotifyExchangeReminder(group.Id, cancellationToken);
        }
    }
}
