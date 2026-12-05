using Microsoft.EntityFrameworkCore;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class AnonymousChatServiceTests
{
    [Fact]
    public async Task Conversations_HidesSecretSantaIdentityFromRecipient()
    {
        var fixture = await CreateFixture();
        await using var dbContext = fixture.DbContext;
        var service = CreateService(dbContext, fixture.RecipientUserId);

        var conversations = await service.Conversations(fixture.GroupId, CancellationToken.None);

        var conversation = Assert.Single(conversations);
        Assert.Equal("Мой Тайный Санта", conversation.Title);
        Assert.Null(conversation.AvatarUrl);
        Assert.False(conversation.IsGiver);
        Assert.DoesNotContain("Даритель", conversation.Title);
    }

    [Fact]
    public async Task Send_PersistsMessageAndNotifiesOnlyTheOtherParticipant()
    {
        var fixture = await CreateFixture();
        await using var dbContext = fixture.DbContext;
        var currentUser = new StubCurrentUserService(fixture.GiverUserId);
        var notificationClient = new StubNotificationClient();
        var service = new AnonymousChatService(
            dbContext,
            currentUser,
            new AppNotificationService(dbContext, currentUser),
            notificationClient);

        var response = await service.Send(
            fixture.GroupId,
            fixture.AssignmentId,
            new Contracts.SendAnonymousMessageRequest("  Что вам подарить?  "),
            CancellationToken.None);

        Assert.True(response.IsMine);
        Assert.Equal("Что вам подарить?", response.Text);
        Assert.Equal(fixture.RecipientUserId, notificationClient.NotifiedUserId);
        var storedMessage = await dbContext.AnonymousChatMessages.SingleAsync();
        Assert.Equal(fixture.GiverMemberId, storedMessage.SenderMemberId);
        var notification = await dbContext.AppNotifications.SingleAsync();
        Assert.Equal(fixture.RecipientUserId, notification.UserId);
        Assert.DoesNotContain("Что вам подарить?", notification.Message);
        Assert.Single(await dbContext.EmailOutboxMessages.ToListAsync());
    }

    [Fact]
    public async Task Messages_RejectsAnUnrelatedGroupMember()
    {
        var fixture = await CreateFixture(includeOutsider: true);
        await using var dbContext = fixture.DbContext;
        var service = CreateService(dbContext, fixture.OutsiderUserId!.Value);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => service.Messages(
            fixture.GroupId,
            fixture.AssignmentId,
            CancellationToken.None));
    }

    [Fact]
    public async Task Messages_ReturnsTheMostRecentTwoHundredInChronologicalOrder()
    {
        var fixture = await CreateFixture();
        await using var dbContext = fixture.DbContext;
        var firstCreatedAt = DateTime.UtcNow.AddSeconds(-205);
        dbContext.AnonymousChatMessages.AddRange(Enumerable.Range(0, 205).Select(index => new AnonymousChatMessage
        {
            DrawAssignmentId = fixture.AssignmentId,
            SenderMemberId = fixture.GiverMemberId,
            Text = index.ToString(),
            CreatedAtUtc = firstCreatedAt.AddSeconds(index)
        }));
        await dbContext.SaveChangesAsync();
        var service = CreateService(dbContext, fixture.GiverUserId);

        var messages = await service.Messages(fixture.GroupId, fixture.AssignmentId, CancellationToken.None);

        Assert.Equal(200, messages.Count);
        Assert.Equal("5", messages[0].Text);
        Assert.Equal("204", messages[^1].Text);
        Assert.True(messages.Zip(messages.Skip(1), (first, second) => first.CreatedAtUtc <= second.CreatedAtUtc).All(isOrdered => isOrdered));
    }

    private static AnonymousChatService CreateService(SantaDbContext dbContext, Guid userId)
    {
        var currentUser = new StubCurrentUserService(userId);
        return new AnonymousChatService(
            dbContext,
            currentUser,
            new AppNotificationService(dbContext, currentUser),
            new StubNotificationClient());
    }

    private static async Task<ChatFixture> CreateFixture(bool includeOutsider = false)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var dbContext = new SantaDbContext(options);
        var giver = new UserAccount { Email = "giver@example.com", DisplayName = "Даритель" };
        var recipient = new UserAccount { Email = "recipient@example.com", DisplayName = "Получатель" };
        var group = new SantaGroup { Name = "Тестовая группа", DrawnAt = DateTime.UtcNow };
        var giverMember = new GroupMember { GroupId = group.Id, UserId = giver.Id, DisplayName = giver.DisplayName };
        var recipientMember = new GroupMember { GroupId = group.Id, UserId = recipient.Id, DisplayName = recipient.DisplayName };
        group.Members.AddRange([giverMember, recipientMember]);
        var accounts = new List<UserAccount> { giver, recipient };
        Guid? outsiderUserId = null;
        if (includeOutsider)
        {
            var outsider = new UserAccount { Email = "outsider@example.com", DisplayName = "Посторонний" };
            accounts.Add(outsider);
            outsiderUserId = outsider.Id;
            group.Members.Add(new GroupMember
            {
                GroupId = group.Id,
                UserId = outsider.Id,
                DisplayName = outsider.DisplayName
            });
        }

        dbContext.UserAccounts.AddRange(accounts);
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();
        var assignment = new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = giverMember.Id,
            RecipientId = recipientMember.Id
        };
        dbContext.DrawAssignments.Add(assignment);
        await dbContext.SaveChangesAsync();

        return new ChatFixture(
            dbContext,
            group.Id,
            assignment.Id,
            giver.Id,
            recipient.Id,
            outsiderUserId,
            giverMember.Id);
    }

    private sealed record ChatFixture(
        SantaDbContext DbContext,
        Guid GroupId,
        Guid AssignmentId,
        Guid GiverUserId,
        Guid RecipientUserId,
        Guid? OutsiderUserId,
        Guid GiverMemberId);

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
    }

    private sealed class StubNotificationClient : INotificationClient
    {
        public Guid? NotifiedUserId { get; private set; }

        public Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default)
        {
            NotifiedUserId = recipientId;
            return Task.CompletedTask;
        }

        public Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}