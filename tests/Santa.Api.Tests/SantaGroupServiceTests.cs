using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
        await using var dbContext = CreateDbContext();
        var groupService = CreateService(dbContext, Guid.NewGuid());

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            groupService.Join(new JoinGroupRequest(inviteCode!, "Santa"), CancellationToken.None));
    }

    [Fact]
    public async Task CreateAndJoin_InheritProfileAvatarAndAcceptFullInviteLinks()
    {
        await using var dbContext = CreateDbContext();
        var organizer = new UserAccount
        {
            Email = "organizer@example.com",
            DisplayName = "Саят",
            AvatarUrl = "https://example.com/sayat.png"
        };
        var participant = new UserAccount
        {
            Email = "yasmina@example.com",
            DisplayName = "Ясмина",
            AvatarUrl = "https://example.com/yasmina.png"
        };
        dbContext.UserAccounts.AddRange(organizer, participant);
        await dbContext.SaveChangesAsync();

        var organizerService = CreateService(dbContext, organizer.Id);
        var today = DateTime.UtcNow.Date;
        var created = await organizerService.Create(
            new CreateGroupRequest("Venom", 30_000m, today, today.AddDays(5)),
            CancellationToken.None);

        var participantService = CreateService(dbContext, participant.Id);
        await participantService.Join(
            new JoinGroupRequest($"https://santa.example/?invite={created.InviteCode.ToLowerInvariant()}"),
            CancellationToken.None);

        var details = await organizerService.Details(created.Id, CancellationToken.None);
        Assert.Equal(2, details.Members.Count);
        Assert.Contains(details.Members, member => member.DisplayName == "Саят" && member.AvatarUrl == organizer.AvatarUrl);
        Assert.Contains(details.Members, member => member.DisplayName == "Ясмина" && member.AvatarUrl == participant.AvatarUrl);
    }

    [Fact]
    public async Task Join_BlocksNewParticipantsAfterDrawWhileAllowingExistingMembers()
    {
        await using var dbContext = CreateDbContext();
        var existingUserId = Guid.NewGuid();
        var outsiderUserId = Guid.NewGuid();
        var group = new SantaGroup
        {
            Name = "Закрытая группа",
            InviteCode = "DRAWN123",
            OrganizerId = existingUserId,
            DrawnAt = DateTime.UtcNow
        };
        group.Members.Add(new GroupMember { GroupId = group.Id, UserId = existingUserId, DisplayName = "Организатор" });
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        var existingMemberResult = await CreateService(dbContext, existingUserId)
            .Join(new JoinGroupRequest("DRAWN123", "Организатор"), CancellationToken.None);
        Assert.Equal(group.Id, existingMemberResult.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(dbContext, outsiderUserId)
                .Join(new JoinGroupRequest("DRAWN123", "Опоздавший"), CancellationToken.None));
    }

    [Fact]
    public async Task SetRevealed_RejectsGroupsThatHaveNotBeenDrawn()
    {
        var organizerId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        var group = new SantaGroup
        {
            OrganizerId = organizerId,
            GiftExchangeDate = DateTime.UtcNow.Date.AddDays(-1)
        };
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        var groupService = CreateService(dbContext, organizerId);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            groupService.SetRevealed(group.Id, true, CancellationToken.None));

        Assert.Equal("Сначала проведите жеребьёвку.", exception.Message);
        Assert.False((await dbContext.SantaGroups.SingleAsync()).PairsRevealed);
    }

    [Fact]
    public async Task Reveal_RequiresExplicitOrganizerToggleEvenOnExchangeDate()
    {
        await using var dbContext = CreateDbContext();
        var organizerId = Guid.NewGuid();
        var secondUserId = Guid.NewGuid();
        var group = new SantaGroup
        {
            Name = "Обмен сегодня",
            OrganizerId = organizerId,
            GiftExchangeDate = DateTime.UtcNow.Date,
            DrawnAt = DateTime.UtcNow,
            PairsRevealed = false
        };
        var firstMember = new GroupMember { GroupId = group.Id, UserId = organizerId, DisplayName = "Алия" };
        var secondMember = new GroupMember { GroupId = group.Id, UserId = secondUserId, DisplayName = "Тимур" };
        group.Members.AddRange([firstMember, secondMember]);
        dbContext.SantaGroups.Add(group);
        dbContext.DrawAssignments.Add(new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = firstMember.Id,
            RecipientId = secondMember.Id
        });
        await dbContext.SaveChangesAsync();

        var participantService = CreateService(dbContext, secondUserId);
        var organizerService = CreateService(dbContext, organizerId);

        var hiddenException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            participantService.Reveal(group.Id, CancellationToken.None));
        Assert.Equal("Организатор ещё не открыл список пар.", hiddenException.Message);

        await organizerService.SetRevealed(group.Id, true, CancellationToken.None);
        var revealedPairs = await participantService.Reveal(group.Id, CancellationToken.None);
        var pair = Assert.Single(revealedPairs);
        Assert.Equal("Алия", pair.Giver);
        Assert.Equal("Тимур", pair.Recipient);
    }

    [Fact]
    public async Task DrawAndProgress_PreservePairAnonymityAndTrackStatuses()
    {
        await using var dbContext = CreateDbContext();
        var users = Enumerable.Range(1, 3)
            .Select(index => new UserAccount { Email = $"user{index}@example.com", DisplayName = $"Участник {index}" })
            .ToArray();
        dbContext.UserAccounts.AddRange(users);
        await dbContext.SaveChangesAsync();

        var organizerService = CreateService(dbContext, users[0].Id);
        var today = DateTime.UtcNow.Date;
        var created = await organizerService.Create(
            new CreateGroupRequest("Друзья", 15_000m, today, today.AddDays(3)),
            CancellationToken.None);

        await CreateService(dbContext, users[1].Id)
            .Join(new JoinGroupRequest(created.InviteCode), CancellationToken.None);
        await CreateService(dbContext, users[2].Id)
            .Join(new JoinGroupRequest(created.InviteCode), CancellationToken.None);

        await organizerService.Draw(created.Id, CancellationToken.None);

        var member2Service = CreateService(dbContext, users[1].Id);
        var myRecipient = await member2Service.Recipient(created.Id, CancellationToken.None);
        Assert.NotEqual(users[1].DisplayName, myRecipient.DisplayName);

        // Обычный участник не имеет доступа к общему прогрессу организатора.
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            member2Service.Progress(created.Id, CancellationToken.None));

        await member2Service.SetGiftPurchased(created.Id, CancellationToken.None);
        await organizerService.SetGiftReceived(created.Id, CancellationToken.None);

        var member2Details = await member2Service.Details(created.Id, CancellationToken.None);
        Assert.True(member2Details.GiftPurchased);
        Assert.False(member2Details.GiftReceived);

        var progress = await organizerService.Progress(created.Id, CancellationToken.None);
        Assert.Equal(new GiftProgressResponse(3, 1, 1), progress);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://files.example.com/item")]
    [InlineData("not-a-valid-url")]
    public async Task SaveWishlist_RejectsUnsafeItemUrls(string invalidUrl)
    {
        await using var dbContext = CreateDbContext();
        var userId = Guid.NewGuid();
        var group = new SantaGroup { Name = "Вишлист", OrganizerId = userId };
        group.Members.Add(new GroupMember { GroupId = group.Id, UserId = userId, DisplayName = "Участник" });
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, userId);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveWishlist(
                group.Id,
                new WishlistRequest("Свечи", [new WishlistItemRequest("Книга", invalidUrl, null, null)]),
                CancellationToken.None));
    }

    [Fact]
    public async Task Leave_RemovesParticipantAndTheirExclusionsBeforeDraw()
    {
        await using var dbContext = CreateDbContext();
        var organizerId = Guid.NewGuid();
        var memberUserId = Guid.NewGuid();
        var group = new SantaGroup { Name = "Коллеги", OrganizerId = organizerId };
        var organizerMember = new GroupMember { GroupId = group.Id, UserId = organizerId, DisplayName = "Босс" };
        var leavingMember = new GroupMember { GroupId = group.Id, UserId = memberUserId, DisplayName = "Коллега" };
        group.Members.AddRange([organizerMember, leavingMember]);
        group.Exclusions.Add(new DrawExclusion
        {
            GroupId = group.Id,
            GiverId = organizerMember.Id,
            RecipientId = leavingMember.Id
        });
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(dbContext, organizerId).Leave(group.Id, CancellationToken.None));

        await CreateService(dbContext, memberUserId).Leave(group.Id, CancellationToken.None);

        Assert.Single(await dbContext.GroupMembers.ToListAsync());
        Assert.Empty(await dbContext.DrawExclusions.ToListAsync());
    }

    private static SantaDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SantaDbContext(options);
    }

    private static SantaGroupService CreateService(SantaDbContext dbContext, Guid userId)
    {
        var currentUser = new StubCurrentUserService(userId);
        return new SantaGroupService(
            dbContext,
            currentUser,
            new SecretSantaDrawService(),
            new StubNotificationClient(),
            new AppNotificationService(dbContext, currentUser));
    }

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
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
