using Santa.Api.Contracts;
using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class AppNotificationService(
    SantaDbContext santaDbContext,
    ICurrentUserService currentUserService)
{
    public async Task<IReadOnlyList<AppNotificationResponse>> List(CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        return await santaDbContext.AppNotifications
            .Where(notification => notification.UserId == userId)
            .OrderByDescending(notification => notification.CreatedAtUtc)
            .Take(100)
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
        return santaDbContext.AppNotifications.CountAsync(
            notification => notification.UserId == userId && notification.ReadAtUtc == null,
            cancellationToken);
    }

    public async Task MarkRead(Guid notificationId, CancellationToken cancellationToken)
    {
        var notification = await santaDbContext.AppNotifications.SingleOrDefaultAsync(
            item => item.Id == notificationId && item.UserId == currentUserService.UserId,
            cancellationToken)
            ?? throw new KeyNotFoundException("Уведомление не найдено.");

        notification.ReadAtUtc ??= DateTime.UtcNow;
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task AddForGroupMembers(
        SantaGroup group,
        string type,
        string title,
        string message,
        string deduplicationKey,
        CancellationToken cancellationToken)
    {
        await AddForUsers(
            group.Members.Select(member => member.UserId),
            group.Name,
            type,
            title,
            message,
            deduplicationKey,
            cancellationToken);
    }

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

        var accounts = await santaDbContext.UserAccounts
            .AsNoTracking()
            .Where(account => recipientIds.Contains(account.Id))
            .Select(account => new { account.Id, account.Email })
            .ToDictionaryAsync(account => account.Id, cancellationToken);

        var keys = recipientIds.Select(userId => $"{deduplicationKey}:{userId}").ToArray();
        var existingKeyList = await santaDbContext.AppNotifications
            .Where(notification => keys.Contains(notification.DeduplicationKey))
            .Select(notification => notification.DeduplicationKey)
            .ToListAsync(cancellationToken);
        var existingKeys = existingKeyList.ToHashSet(StringComparer.Ordinal);

        foreach (var userId in recipientIds)
        {
            var userKey = $"{deduplicationKey}:{userId}";
            if (!accounts.TryGetValue(userId, out var account) || existingKeys.Contains(userKey))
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
                DeduplicationKey = userKey
            };
            santaDbContext.AppNotifications.Add(notification);
            santaDbContext.EmailOutboxMessages.Add(new EmailOutboxMessage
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
