using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class WebhookNotificationClientTests
{
    [Fact]
    public async Task NotifyDrawCompleted_IncludesLinkedTelegramChatIdsInPayload()
    {
        var dbName = Guid.NewGuid().ToString();
        var scopeFactory = CreateScopeFactory(dbName);
        var groupId = Guid.NewGuid();
        using (var scope = scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
            var linkedUser = new UserAccount { Email = "tg@example.com", DisplayName = "TG", TelegramChatId = 777888999 };
            var unlinkedUser = new UserAccount { Email = "web@example.com", DisplayName = "Web" };
            dbContext.UserAccounts.AddRange(linkedUser, unlinkedUser);
            dbContext.GroupMembers.AddRange(
                new GroupMember { GroupId = groupId, UserId = linkedUser.Id, DisplayName = "TG" },
                new GroupMember { GroupId = groupId, UserId = unlinkedUser.Id, DisplayName = "Web" });
            await dbContext.SaveChangesAsync();
        }

        string? capturedBody = null;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(async (request, ct) =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }));

        var client = CreateNotificationClient(httpClient, "https://bot.example/notify", scopeFactory);
        await client.NotifyDrawCompleted(groupId);

        Assert.NotNull(capturedBody);
        using var document = JsonDocument.Parse(capturedBody!);
        var chatIds = document.RootElement.GetProperty("telegramChatIds").EnumerateArray().Select(item => item.GetInt64()).ToArray();
        Assert.Equal([777888999L], chatIds);
    }

    [Fact]
    public async Task NotifyDrawCompleted_DoesNotThrowWhenWebhookReturnsAnError()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable))));
        var notificationClient = CreateNotificationClient(httpClient, "https://bot.example/notify");

        await notificationClient.NotifyDrawCompleted(Guid.NewGuid());
    }

    [Fact]
    public async Task NotifyDrawCompleted_DoesNotThrowWhenNetworkRequestTimesOut()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => throw new TaskCanceledException("Request timed out")));
        var notificationClient = CreateNotificationClient(httpClient, "https://bot.example/notify");

        await notificationClient.NotifyDrawCompleted(Guid.NewGuid());
    }

    [Fact]
    public async Task NotifyExchangeReminder_ReturnsFalseWhenWebhookReturnsAnError()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable))));
        var notificationClient = CreateNotificationClient(httpClient, "https://bot.example/notify");

        var wasDelivered = await notificationClient.NotifyExchangeReminder(Guid.NewGuid());

        Assert.False(wasDelivered);
    }

    [Fact]
    public async Task NotifyExchangeReminder_ReturnsTrueWhenWebhookAcceptsTheRequest()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK))));
        var notificationClient = CreateNotificationClient(httpClient, "https://bot.example/notify");

        var wasDelivered = await notificationClient.NotifyExchangeReminder(Guid.NewGuid());

        Assert.True(wasDelivered);
    }

    [Fact]
    public async Task NotifyExchangeReminder_ReturnsFalseWhenNoEndpointIsConfigured()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => throw new InvalidOperationException("No request should be sent.")));
        var notificationClient = CreateNotificationClient(httpClient, null);

        var wasDelivered = await notificationClient.NotifyExchangeReminder(Guid.NewGuid());

        Assert.False(wasDelivered);
    }

    [Fact]
    public async Task NotifyDrawCompleted_SkipsAnInvalidEndpoint()
    {
        var handler = new StubHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)));
        using var httpClient = new HttpClient(handler);
        var notificationClient = CreateNotificationClient(httpClient, "not a URL");

        await notificationClient.NotifyDrawCompleted(Guid.NewGuid());

        Assert.Equal(0, handler.RequestCount);
    }

    private static WebhookNotificationClient CreateNotificationClient(
        HttpClient httpClient,
        string? endpoint,
        IServiceScopeFactory? scopeFactory = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:Url"] = endpoint,
                ["Notifications:Secret"] = "test-secret"
            })
            .Build();

        return new WebhookNotificationClient(
            httpClient,
            configuration,
            NullLogger<WebhookNotificationClient>.Instance,
            scopeFactory ?? CreateScopeFactory(Guid.NewGuid().ToString()));
    }

    private static IServiceScopeFactory CreateScopeFactory(string databaseName)
    {
        var provider = new ServiceCollection()
            .AddDbContext<SantaDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .BuildServiceProvider();
        return provider.GetRequiredService<IServiceScopeFactory>();
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return sendAsync(request, cancellationToken);
        }
    }
}
