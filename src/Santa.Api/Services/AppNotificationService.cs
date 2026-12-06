namespace Santa.Api.Services;

public sealed class AppNotificationService(
    SantaDbContext dbContext,
    ICurrentUserService currentUserService)
{
    private const int NotificationFeedLimit = 100;

    public async Task<IReadOnlyList<AppNotificationResponse>> List(CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        return await dbContext.AppNotifications
            .AsNoTracking()
            .Where(notification => notification.UserId == userId)
            .OrderByDescending(notification => notification.CreatedAtUtc)
            .Take(NotificationFeedLimit)
            .Select(notification => new AppNotificationResponse(
                notification.Id,
                notification.GroupName,
                notification.Type,
                notification.Title,
                notification.Message,
                notification.CreatedAtUtc,
                notification.ReadAtUtc != null))
            .ToListAsync(cancellationToken);
    }

    public Task<int> UnreadCount(CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        return dbContext.AppNotifications.CountAsync(
            notification => notification.UserId == userId && notification.ReadAtUtc == null,
            cancellationToken);
    }

    public async Task MarkRead(Guid notificationId, CancellationToken cancellationToken)
    {
        var notification = await dbContext.AppNotifications.SingleOrDefaultAsync(
            item => item.Id == notificationId && item.UserId == currentUserService.UserId,
            cancellationToken)
            ?? throw new KeyNotFoundException("Уведомление не найдено.");

        notification.ReadAtUtc ??= DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task AddForGroupMembers(
        SantaGroup group,
        string type,
        string title,
        string message,
        string deduplicationKey,
        CancellationToken cancellationToken) =>
        AddForUsers(
            group.Members.Select(member => member.UserId),
            group.Name,
            type,
            title,
            message,
            deduplicationKey,
            cancellationToken);

    public async Task AddForUsers(
        IEnumerable<Guid> userIds,
        string groupName,
        string type,
        string title,
        string message,
        string deduplicationKey,
        CancellationToken cancellationToken)
    {
        var recipientIds = userIds.Distinct().ToArray();
        if (recipientIds.Length == 0)
        {
            return;
        }

        var accountsById = await dbContext.UserAccounts
            .AsNoTracking()
            .Where(account => recipientIds.Contains(account.Id))
            .Select(account => new { account.Id, account.Email, account.IsTelegramOnly })
            .ToDictionaryAsync(account => account.Id, cancellationToken);

        var candidateKeys = recipientIds.Select(userId => $"{deduplicationKey}:{userId}").ToArray();
        var existingKeys = (await dbContext.AppNotifications
                .AsNoTracking()
                .Where(notification => candidateKeys.Contains(notification.DeduplicationKey))
                .Select(notification => notification.DeduplicationKey)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var userId in recipientIds)
        {
            var userDeduplicationKey = $"{deduplicationKey}:{userId}";
            if (!accountsById.TryGetValue(userId, out var account) || existingKeys.Contains(userDeduplicationKey))
            {
                continue;
            }

            var notification = new AppNotification
            {
                UserId = userId,
                GroupName = groupName,
                Type = type,
                Title = title,
                Message = message,
                DeduplicationKey = userDeduplicationKey
            };
            dbContext.AppNotifications.Add(notification);

            // Для Telegram-only аккаунтов используется служебный домен @telegram.local, поэтому в SMTP-очередь их не ставим.
            if (!account.IsTelegramOnly)
            {
                dbContext.EmailOutboxMessages.Add(new EmailOutboxMessage
                {
                    NotificationId = notification.Id,
                    RecipientUserId = userId,
                    RecipientEmail = account.Email,
                    Subject = $"Тайный Санта — {title}",
                    Body = $"{message}\n\nГруппа: {groupName}"
                });
            }
        }
    }
}
