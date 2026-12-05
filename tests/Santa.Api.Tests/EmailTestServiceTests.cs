using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class EmailTestServiceTests
{
    [Fact]
    public async Task Send_DeliversTestMessageToCurrentUsersEmail()
    {
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        await using var dbContext = CreateDbContext(user);
        var sender = new StubEmailSender(true);
        var service = CreateService(dbContext, user.Id, sender);

        var response = await service.Send(CancellationToken.None);

        Assert.True(response.IsConfigured);
        Assert.True(response.Accepted);
        Assert.Equal(user.Email, sender.Recipient);
    }

    [Fact]
    public async Task Send_ReportsWhenSmtpIsNotConfigured()
    {
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        await using var dbContext = CreateDbContext(user);
        var sender = new StubEmailSender(false);
        var service = CreateService(dbContext, user.Id, sender);

        var response = await service.Send(CancellationToken.None);

        Assert.False(response.IsConfigured);
        Assert.False(response.Accepted);
        Assert.Null(sender.Recipient);
    }

    [Fact]
    public async Task Send_ReportsSmtpRejectionInsteadOfClaimingDelivery()
    {
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        await using var dbContext = CreateDbContext(user);
        var service = CreateService(dbContext, user.Id, new StubEmailSender(true, shouldFail: true));

        var response = await service.Send(CancellationToken.None);

        Assert.True(response.IsConfigured);
        Assert.False(response.Accepted);
        Assert.False(response.RateLimited);
    }

    [Fact]
    public async Task Send_RateLimitsRepeatedRequestsPerAccount()
    {
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        await using var dbContext = CreateDbContext(user);
        var sender = new StubEmailSender(true);
        var service = CreateService(dbContext, user.Id, sender);

        await service.Send(CancellationToken.None);
        var secondResponse = await service.Send(CancellationToken.None);

        Assert.True(secondResponse.RateLimited);
        Assert.Equal(1, sender.SendCount);
    }

    private static SantaDbContext CreateDbContext(UserAccount user)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var dbContext = new SantaDbContext(options);
        dbContext.UserAccounts.Add(user);
        dbContext.SaveChanges();
        return dbContext;
    }

    private static EmailTestService CreateService(
        SantaDbContext dbContext,
        Guid userId,
        IEmailSender sender) =>
        new(
            dbContext,
            new StubCurrentUserService(userId),
            sender,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<EmailTestService>.Instance);

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
    }

    private sealed class StubEmailSender(bool isConfigured, bool shouldFail = false) : IEmailSender
    {
        public bool IsConfigured { get; } = isConfigured;
        public string? Recipient { get; private set; }
        public int SendCount { get; private set; }

        public Task Send(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            SendCount++;
            Recipient = recipient;
            if (shouldFail)
            {
                throw new EmailDeliveryException("SMTP rejected delivery.", new IOException("Connection failed."));
            }

            return Task.CompletedTask;
        }
    }
}