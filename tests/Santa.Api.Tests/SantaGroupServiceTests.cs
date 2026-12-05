using Microsoft.EntityFrameworkCore;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;
using Santa.Api.Contracts;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class SantaGroupServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Join_RejectsMissingInviteCode(string? inviteCode)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseMySql("Server=localhost;Database=santa", new MySqlServerVersion(new Version(8, 0, 36)))
            .Options;
        using var santaDbContext = new SantaDbContext(options);
        var currentUserService = new StubCurrentUserService();
        var groupService = new SantaGroupService(
            santaDbContext,
            currentUserService,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(santaDbContext, currentUserService));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            groupService.Join(new JoinGroupRequest(inviteCode!, "Santa"), CancellationToken.None));
    }

    [Fact]
    public async Task SetRevealed_RejectsGroupsThatHaveNotBeenDrawn()
    {
        var organizerId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var santaDbContext = new SantaDbContext(options);
        var group = new SantaGroup
        {
            OrganizerId = organizerId,
            GiftExchangeDate = DateTime.UtcNow.Date.AddDays(-1)
        };
        santaDbContext.SantaGroups.Add(group);
        await santaDbContext.SaveChangesAsync();

        var currentUserService = new StubCurrentUserService(organizerId);
        var groupService = new SantaGroupService(
            santaDbContext,
            currentUserService,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(santaDbContext, currentUserService));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            groupService.SetRevealed(group.Id, true, CancellationToken.None));

        Assert.Equal("Сначала проведите жеребьёвку.", exception.Message);
        Assert.False((await santaDbContext.SantaGroups.SingleAsync()).PairsRevealed);
    }

    [Fact]
    public async Task Chat_AllowsBothMembersOfAnAssignedPairToExchangeAnonymousMessages()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var santaDbContext = new SantaDbContext(options);
        var group = new SantaGroup
        {
            OrganizerId = Guid.NewGuid(),
            DrawnAt = DateTime.UtcNow
        };
        var giver = new GroupMember { GroupId = group.Id, UserId = Guid.NewGuid(), DisplayName = "Даритель" };
        var recipient = new GroupMember { GroupId = group.Id, UserId = Guid.NewGuid(), DisplayName = "Получатель" };
        group.Members.Add(giver);
        group.Members.Add(recipient);
        santaDbContext.SantaGroups.Add(group);
        santaDbContext.DrawAssignments.Add(new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = giver.Id,
            RecipientId = recipient.Id
        });
        await santaDbContext.SaveChangesAsync();

        var giverCurrentUserService = new StubCurrentUserService(giver.UserId);
        var giverService = new SantaGroupService(
            santaDbContext,
            giverCurrentUserService,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(santaDbContext, giverCurrentUserService));
        await giverService.SendChatMessage(
            group.Id,
            recipient.Id,
            new SendChatMessageRequest("Привет!"),
            CancellationToken.None);

        var recipientCurrentUserService = new StubCurrentUserService(recipient.UserId);
        var recipientService = new SantaGroupService(
            santaDbContext,
            recipientCurrentUserService,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(santaDbContext, recipientCurrentUserService));
        var messages = await recipientService.GetChatMessages(
            group.Id,
            giver.Id,
            CancellationToken.None);

        var message = Assert.Single(messages);
        Assert.False(message.IsMine);
        Assert.Equal("Привет!", message.Text);
    }

    [Fact]
    public async Task Chat_RejectsParticipantOutsideAssignedPair()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var santaDbContext = new SantaDbContext(options);
        var group = new SantaGroup
        {
            OrganizerId = Guid.NewGuid(),
            DrawnAt = DateTime.UtcNow
        };
        var giver = new GroupMember { GroupId = group.Id, UserId = Guid.NewGuid(), DisplayName = "Даритель" };
        var recipient = new GroupMember { GroupId = group.Id, UserId = Guid.NewGuid(), DisplayName = "Получатель" };
        var outsider = new GroupMember { GroupId = group.Id, UserId = Guid.NewGuid(), DisplayName = "Другой" };
        group.Members.Add(giver);
        group.Members.Add(recipient);
        group.Members.Add(outsider);
        santaDbContext.SantaGroups.Add(group);
        santaDbContext.DrawAssignments.Add(new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = giver.Id,
            RecipientId = recipient.Id
        });
        await santaDbContext.SaveChangesAsync();

        var currentUserService = new StubCurrentUserService(giver.UserId);
        var groupService = new SantaGroupService(
            santaDbContext,
            currentUserService,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(santaDbContext, currentUserService));

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            groupService.SendChatMessage(
                group.Id,
                outsider.Id,
                new SendChatMessageRequest("Секрет"),
                CancellationToken.None));
    }

    private sealed class StubCurrentUserService(Guid? userId = null) : ICurrentUserService
    {
        public Guid UserId { get; } = userId ?? Guid.NewGuid();
    }

    private sealed class StubNotificationClient : INotificationClient
    {
        public Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
