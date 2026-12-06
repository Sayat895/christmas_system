using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class NotificationServiceTests
{
    [Fact]
    public async Task AddForGroupMembers_CreatesInAppNotificationsAndEmailOutboxEntries()
    {
        var recipient = new UserAccount { Email = "member@example.com", DisplayName = "Участник" };
        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.Add(recipient);
        await dbContext.SaveChangesAsync();
        var group = new SantaGroup { Name = "Друзья" };
        group.Members.Add(new GroupMember { UserId = recipient.Id, DisplayName = recipient.DisplayName });
        var notificationService = new AppNotificationService(dbContext, new StubCurrentUserService(recipient.Id));

        await notificationService.AddForGroupMembers(
            group,
            "draw-completed",
            "Жеребьёвка проведена",
            "Откройте группу.",
            $"draw-completed:{group.Id}",
            CancellationToken.None);
        await dbContext.SaveChangesAsync();

        var notification = await dbContext.AppNotifications.SingleAsync();
        var email = await dbContext.EmailOutboxMessages.SingleAsync();
        Assert.Equal(recipient.Id, notification.UserId);
        Assert.Equal("Друзья", notification.GroupName);
        Assert.Equal(notification.Id, email.NotificationId);
        Assert.Equal(recipient.Email, email.RecipientEmail);
    }

    [Fact]
    public async Task AddForGroupMembers_SkipsEmailOutboxForTelegramOnlyAccounts()
    {
        var telegramUser = new UserAccount
        {
            Email = "telegram-123@telegram.local",
            DisplayName = "TG User",
            TelegramChatId = 123,
            IsTelegramOnly = true
        };
        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.Add(telegramUser);
        await dbContext.SaveChangesAsync();

        var group = new SantaGroup { Name = "Telegram Группа" };
        group.Members.Add(new GroupMember { UserId = telegramUser.Id, DisplayName = telegramUser.DisplayName });
        var notificationService = new AppNotificationService(dbContext, new StubCurrentUserService(telegramUser.Id));

        await notificationService.AddForGroupMembers(
            group,
            "draw-completed",
            "Жеребьёвка проведена",
            "Откройте группу.",
            $"draw-completed:{group.Id}",
            CancellationToken.None);
        await dbContext.SaveChangesAsync();

        Assert.Single(await dbContext.AppNotifications.ToListAsync());
        Assert.Empty(await dbContext.EmailOutboxMessages.ToListAsync());
    }

    [Fact]
    public async Task MarkRead_OnlyChangesTheCurrentUsersNotification()
    {
        var currentUser = new UserAccount { Email = "current@example.com", DisplayName = "Current" };
        var otherUser = new UserAccount { Email = "other@example.com", DisplayName = "Other" };
        var currentNotification = NewNotification(currentUser.Id, "first");
        var otherNotification = NewNotification(otherUser.Id, "second");
        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.AddRange(currentUser, otherUser);
        dbContext.AppNotifications.AddRange(currentNotification, otherNotification);
        await dbContext.SaveChangesAsync();
        var notificationService = new AppNotificationService(dbContext, new StubCurrentUserService(currentUser.Id));

        await notificationService.MarkRead(currentNotification.Id, CancellationToken.None);

        Assert.NotNull((await dbContext.AppNotifications.SingleAsync(item => item.Id == currentNotification.Id)).ReadAtUtc);
        Assert.Null((await dbContext.AppNotifications.SingleAsync(item => item.Id == otherNotification.Id)).ReadAtUtc);
        Assert.Equal(0, await notificationService.UnreadCount(CancellationToken.None));
    }

    [Fact]
    public async Task EmailOutbox_RecordsSuccessfulDelivery()
    {
        await using var dbContext = CreateDbContext();
        var queuedEmail = NewEmail();
        dbContext.EmailOutboxMessages.Add(queuedEmail);
        await dbContext.SaveChangesAsync();
        var sender = new StubEmailSender(true);

        await new EmailOutboxService(
            dbContext,
            sender,
            NullLogger<EmailOutboxService>.Instance).SendPending(CancellationToken.None);

        Assert.NotNull((await dbContext.EmailOutboxMessages.SingleAsync()).SentAtUtc);
        Assert.Equal("member@example.com", sender.LastRecipient);
    }

    [Fact]
    public async Task EmailOutbox_LeavesMessagesQueuedWhenSmtpIsNotConfigured()
    {
        await using var dbContext = CreateDbContext();
        var queuedEmail = NewEmail();
        dbContext.EmailOutboxMessages.Add(queuedEmail);
        await dbContext.SaveChangesAsync();

        await new EmailOutboxService(
            dbContext,
            new StubEmailSender(false),
            NullLogger<EmailOutboxService>.Instance).SendPending(CancellationToken.None);

        var pendingEmail = await dbContext.EmailOutboxMessages.SingleAsync();
        Assert.Null(pendingEmail.SentAtUtc);
        Assert.Equal(0, pendingEmail.AttemptCount);
    }

    [Fact]
    public async Task EmailOutbox_SchedulesRetryAfterDeliveryFailure()
    {
        await using var dbContext = CreateDbContext();
        var queuedEmail = NewEmail();
        dbContext.EmailOutboxMessages.Add(queuedEmail);
        await dbContext.SaveChangesAsync();

        await new EmailOutboxService(
            dbContext,
            new StubEmailSender(true, shouldFail: true),
            NullLogger<EmailOutboxService>.Instance).SendPending(CancellationToken.None);

        var pendingEmail = await dbContext.EmailOutboxMessages.SingleAsync();
        Assert.Null(pendingEmail.SentAtUtc);
        Assert.Equal(1, pendingEmail.AttemptCount);
        Assert.True(pendingEmail.NextAttemptAtUtc > DateTime.UtcNow);
    }

    private static SantaDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SantaDbContext(options);
    }

    private static AppNotification NewNotification(Guid userId, string key) => new()
    {
        UserId = userId,
        GroupName = "Друзья",
        Type = "test",
        Title = "Проверка",
        Message = "Текст",
        DeduplicationKey = key
    };

    private static EmailOutboxMessage NewEmail() => new()
    {
        RecipientEmail = "member@example.com",
        Subject = "Уведомление",
        Body = "Текст письма",
        NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(-1)
    };

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
    }

    private sealed class StubEmailSender(bool isConfigured, bool shouldFail = false) : IEmailSender
    {
        public bool IsConfigured { get; } = isConfigured;
        public string? LastRecipient { get; private set; }

        public Task Send(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            LastRecipient = recipient;
            if (shouldFail)
            {
                throw new EmailDeliveryException("SMTP delivery failed.", new IOException("Connection failed."));
            }

            return Task.CompletedTask;
        }
    }
}
