namespace Santa.Api.Services;

public sealed class SantaScheduler(
    IServiceScopeFactory scopeFactory,
    SecretSantaDrawService drawService,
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
                await ProcessDueGroups(stoppingToken);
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

    private async Task ProcessDueGroups(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var santaDbContext = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
        var appNotificationService = scope.ServiceProvider.GetRequiredService<AppNotificationService>();
        var emailOutboxService = scope.ServiceProvider.GetRequiredService<EmailOutboxService>();
        var currentTime = DateTime.UtcNow;
        var dueGroups = await santaDbContext.SantaGroups
            .AsSplitQuery()
            .Include(group => group.Members)
            .Include(group => group.Exclusions)
            .Where(group => group.DrawnAt == null && group.DrawDate <= currentTime)
            .ToListAsync(cancellationToken);

        foreach (var group in dueGroups)
        {
            await DrawGroupIfStillPending(group, santaDbContext, appNotificationService, cancellationToken);
        }

        await SendExchangeReminders(santaDbContext, appNotificationService, currentTime, cancellationToken);
        await emailOutboxService.SendPending(cancellationToken);
    }

    private async Task DrawGroupIfStillPending(
        SantaGroup group,
        SantaDbContext santaDbContext,
        AppNotificationService appNotificationService,
        CancellationToken cancellationToken)
    {
        await using var transaction = await santaDbContext.Database.BeginTransactionAsync(cancellationToken);
        await santaDbContext.Entry(group).ReloadAsync(cancellationToken);
        if (group.DrawnAt is not null)
        {
            return;
        }

        try
        {
            var assignments = drawService.Draw(
                group.Members.Select(member => member.Id).ToArray(),
                group.Exclusions.Select(exclusion => (exclusion.GiverId, exclusion.RecipientId)));

            foreach (var (giverId, recipientId) in assignments)
            {
                santaDbContext.DrawAssignments.Add(new DrawAssignment
                {
                    GroupId = group.Id,
                    GiverId = giverId,
                    RecipientId = recipientId
                });
            }

            group.DrawnAt = DateTime.UtcNow;
            await appNotificationService.AddForGroupMembers(
                group,
                "draw-completed",
                "Жеребьёвка проведена",
                $"Жеребьёвка в группе «{group.Name}» завершена. Откройте группу, чтобы узнать своего получателя.",
                $"draw-completed:{group.Id}",
                cancellationToken);
            await santaDbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await notificationClient.NotifyDrawCompleted(group.Id, cancellationToken);
        }
        catch (DrawException exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            santaDbContext.ChangeTracker.Clear();
            logger.LogWarning(exception, "Automatic draw is impossible for group {GroupId}", group.Id);
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            santaDbContext.ChangeTracker.Clear();
            var drawCompletedByAnotherWorker = await santaDbContext.SantaGroups
                .AsNoTracking()
                .AnyAsync(santaGroup => santaGroup.Id == group.Id && santaGroup.DrawnAt != null, cancellationToken);

            if (drawCompletedByAnotherWorker)
            {
                logger.LogInformation("Group {GroupId} was drawn by another worker", group.Id);
            }
            else
            {
                logger.LogError(exception, "Automatic draw could not be saved for group {GroupId}", group.Id);
            }
        }
    }

    private async Task SendExchangeReminders(
        SantaDbContext santaDbContext,
        AppNotificationService appNotificationService,
        DateTime currentTime,
        CancellationToken cancellationToken)
    {
        var today = currentTime.Date;
        var reminderGroups = await santaDbContext.SantaGroups
            .Include(group => group.Members)
            .Where(group => !group.ReminderSent
                && group.GiftExchangeDate.Date >= today
                && group.GiftExchangeDate.Date <= today.AddDays(1)
                && group.DrawnAt != null)
            .ToListAsync(cancellationToken);

        foreach (var group in reminderGroups)
        {
            await appNotificationService.AddForGroupMembers(
                group,
                "exchange-reminder",
                "Скоро обмен подарками",
                $"Обмен в группе «{group.Name}» состоится {group.GiftExchangeDate:dd.MM.yyyy}. Пора подготовить подарок!",
                $"exchange-reminder:{group.Id}",
                cancellationToken);
            await santaDbContext.SaveChangesAsync(cancellationToken);

            if (await notificationClient.NotifyExchangeReminder(group.Id, cancellationToken))
            {
                group.ReminderSent = true;
                await santaDbContext.SaveChangesAsync(cancellationToken);
            }
        }
    }
}
