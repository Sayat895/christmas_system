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
