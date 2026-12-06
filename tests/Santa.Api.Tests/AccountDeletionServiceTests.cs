using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Santa.Api.Contracts;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class AccountDeletionServiceTests
{
    [Fact]
    public async Task Delete_PreservesNearExchangeGroupAndTransfersOrganizer()
    {
        var user = NewUser("organizer@example.com");
        var successor = NewUser("successor@example.com");
        var participant = NewUser("participant@example.com");
        var group = NewGroup(user.Id, DateTime.UtcNow.Date.AddDays(3));
        group.DrawnAt = DateTime.UtcNow;
        var organizerMember = NewMember(group.Id, user.Id, "Organizer");
        var successorMember = NewMember(group.Id, successor.Id, "Successor");
        var participantMember = NewMember(group.Id, participant.Id, "Participant");
        group.Members.AddRange([organizerMember, successorMember, participantMember]);

        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.AddRange(user, successor, participant);
        dbContext.SantaGroups.Add(group);
        dbContext.DrawAssignments.Add(new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = organizerMember.Id,
            RecipientId = successorMember.Id
        });
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, user.Id);
        var impact = await service.GetImpact(CancellationToken.None);
        Assert.True(Assert.Single(impact.Groups).WillBePreserved);

        await service.Delete(
            new AccountDeletionRequest([new OrganizerTransferRequest(group.Id, successor.Id)]),
            CancellationToken.None);

        Assert.False(await dbContext.UserAccounts.AnyAsync(account => account.Id == user.Id));
        var savedGroup = await dbContext.SantaGroups
            .Include(item => item.Members)
            .SingleAsync(item => item.Id == group.Id);
        Assert.Equal(successor.Id, savedGroup.OrganizerId);
        Assert.Equal("Удалённый участник", savedGroup.Members.Single(member => member.Id == organizerMember.Id).DisplayName);
        Assert.NotEqual(user.Id, savedGroup.Members.Single(member => member.Id == organizerMember.Id).UserId);
        Assert.Single(await dbContext.DrawAssignments.ToListAsync());
        Assert.Equal(2, await dbContext.AppNotifications.CountAsync());
        Assert.Equal(2, await dbContext.EmailOutboxMessages.CountAsync());
    }

    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    public async Task Delete_RemovesOrganizerGroupWhenExchangeIsAtLeastAWeekAway(int daysUntilExchange)
    {
        var user = NewUser("organizer@example.com");
        var participant = NewUser("participant@example.com");
        var group = NewGroup(user.Id, DateTime.UtcNow.Date.AddDays(daysUntilExchange));
        group.Members.Add(NewMember(group.Id, user.Id, "Organizer"));
        group.Members.Add(NewMember(group.Id, participant.Id, "Participant"));

        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.AddRange(user, participant);
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        await CreateService(dbContext, user.Id)
            .Delete(new AccountDeletionRequest([]), CancellationToken.None);

        Assert.False(await dbContext.UserAccounts.AnyAsync(account => account.Id == user.Id));
        Assert.False(await dbContext.SantaGroups.AnyAsync(item => item.Id == group.Id));
        var notification = await dbContext.AppNotifications.SingleAsync();
        Assert.Equal(participant.Id, notification.UserId);
        Assert.Equal("Группа закрыта", notification.Title);
    }

    [Fact]
    public async Task Delete_RequiresAnActiveSuccessorBeforePreservingAnOrganizerGroup()
    {
        var user = NewUser("organizer@example.com");
        var participant = NewUser("participant@example.com");
        var group = NewGroup(user.Id, DateTime.UtcNow.Date.AddDays(2));
        group.Members.Add(NewMember(group.Id, user.Id, "Organizer"));
        group.Members.Add(NewMember(group.Id, participant.Id, "Participant"));

        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.AddRange(user, participant);
        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, user.Id);
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.Delete(new AccountDeletionRequest([]), CancellationToken.None));

        Assert.Contains("нового организатора", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(await dbContext.UserAccounts.AnyAsync(account => account.Id == user.Id));
        Assert.True(await dbContext.SantaGroups.AnyAsync(item => item.Id == group.Id));
    }

    [Fact]
    public async Task Delete_RemovesSoloOrganizerGroupEvenWithinAWeekOfExchange()
    {
        var soloOrganizer = NewUser("solo@example.com");
        var soloGroup = NewGroup(soloOrganizer.Id, DateTime.UtcNow.Date.AddDays(1));
        soloGroup.Members.Add(NewMember(soloGroup.Id, soloOrganizer.Id, "Solo"));

        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.Add(soloOrganizer);
        dbContext.SantaGroups.Add(soloGroup);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, soloOrganizer.Id);
        var impact = await service.GetImpact(CancellationToken.None);
        Assert.False(Assert.Single(impact.Groups).WillBePreserved);

        await service.Delete(new AccountDeletionRequest(null), CancellationToken.None);

        Assert.False(await dbContext.UserAccounts.AnyAsync(account => account.Id == soloOrganizer.Id));
        Assert.False(await dbContext.SantaGroups.AnyAsync(item => item.Id == soloGroup.Id));
    }

    [Fact]
    public async Task Delete_AnonymizesDrawnMemberAndRemovesChatHistory()
    {
        var organizer = NewUser("organizer@example.com");
        var member = NewUser("member@example.com");
        var group = NewGroup(organizer.Id, DateTime.UtcNow.Date.AddDays(14));
        group.DrawnAt = DateTime.UtcNow;
        var organizerMember = NewMember(group.Id, organizer.Id, "Organizer");
        var deletedMember = NewMember(group.Id, member.Id, "Member");
        group.Members.AddRange([organizerMember, deletedMember]);
        var assignment = new DrawAssignment
        {
            GroupId = group.Id,
            GiverId = deletedMember.Id,
            RecipientId = organizerMember.Id
        };

        await using var dbContext = CreateDbContext();
        dbContext.UserAccounts.AddRange(organizer, member);
        dbContext.SantaGroups.Add(group);
        dbContext.DrawAssignments.Add(assignment);
        dbContext.AnonymousChatMessages.Add(new AnonymousChatMessage
        {
            DrawAssignmentId = assignment.Id,
            SenderMemberId = deletedMember.Id,
            Text = "Private message"
        });
        await dbContext.SaveChangesAsync();

        await CreateService(dbContext, member.Id)
            .Delete(new AccountDeletionRequest([]), CancellationToken.None);

        Assert.False(await dbContext.UserAccounts.AnyAsync(account => account.Id == member.Id));
        Assert.Equal(0, await dbContext.AnonymousChatMessages.CountAsync());
        var savedMember = await dbContext.GroupMembers.SingleAsync(groupMember => groupMember.Id == deletedMember.Id);
        Assert.Equal("Удалённый участник", savedMember.DisplayName);
        Assert.NotEqual(member.Id, savedMember.UserId);
        Assert.Single(await dbContext.DrawAssignments.ToListAsync());
    }

    private static AccountDeletionService CreateService(SantaDbContext dbContext, Guid userId)
    {
        var currentUserService = new StubCurrentUserService(userId);
        return new AccountDeletionService(
            dbContext,
            currentUserService,
            new AppNotificationService(dbContext, currentUserService));
    }

    private static SantaDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SantaDbContext(options);
    }

    private static UserAccount NewUser(string email) => new()
    {
        Email = email,
        DisplayName = email.Split('@')[0],
        PasswordHash = "not-used"
    };

    private static SantaGroup NewGroup(Guid organizerId, DateTime giftExchangeDate) => new()
    {
        Name = "Семейная группа",
        OrganizerId = organizerId,
        GiftExchangeDate = giftExchangeDate
    };

    private static GroupMember NewMember(Guid groupId, Guid userId, string name) => new()
    {
        GroupId = groupId,
        UserId = userId,
        DisplayName = name
    };

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
    }
}
