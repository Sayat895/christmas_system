using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Santa.Api.Data;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class PythonNotificationClientTests
{
    [Fact]
    public async Task NotifyDrawCompleted_DoesNotThrowWhenBotReturnsAnError()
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
    public async Task NotifyExchangeReminder_ReturnsFalseWhenBotReturnsAnError()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable))));
        var notificationClient = CreateNotificationClient(httpClient, "https://bot.example/notify");

        var wasDelivered = await notificationClient.NotifyExchangeReminder(Guid.NewGuid());

        Assert.False(wasDelivered);
    }

    [Fact]
    public async Task NotifyExchangeReminder_ReturnsTrueWhenBotAcceptsTheRequest()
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

    private static PythonNotificationClient CreateNotificationClient(HttpClient httpClient, string? endpoint)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:Url"] = endpoint,
                ["Notifications:Secret"] = "test-secret"
            })
            .Build();

        return new PythonNotificationClient(
            httpClient,
            configuration,
            NullLogger<PythonNotificationClient>.Instance,
            new TestScopeFactory());
    }

    private sealed class TestScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider _provider = new ServiceCollection()
            .AddDbContext<SantaDbContext>(options =>
                options.UseInMemoryDatabase(Guid.NewGuid().ToString()))
            .BuildServiceProvider();

        public IServiceScope CreateScope() => _provider.CreateScope();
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
