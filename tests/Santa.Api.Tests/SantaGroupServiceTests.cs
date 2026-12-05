using Microsoft.EntityFrameworkCore;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;
using Santa.Api.Contracts;
using Santa.Api.Data;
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
        var groupService = new SantaGroupService(
            santaDbContext,
            new StubCurrentUserService(),
            new SecretSantaDrawService(),
            new StubNotificationClient());

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            groupService.Join(new JoinGroupRequest(inviteCode!, "Santa"), CancellationToken.None));
    }

    private sealed class StubCurrentUserService : ICurrentUserService
    {
        public Guid UserId { get; } = Guid.NewGuid();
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
