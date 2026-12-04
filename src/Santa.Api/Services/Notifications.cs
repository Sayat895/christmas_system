using System.Net.Http.Json;

namespace Santa.Api.Services;

public interface INotificationClient
{
    Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default);
    Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default);
    Task NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default);
}

public sealed class PythonNotificationClient(HttpClient httpClient, IConfiguration configuration, ILogger<PythonNotificationClient> logger) : INotificationClient
{
    private async Task Send(string eventName, Guid groupId, Guid? recipientId, CancellationToken cancellationToken)
    {
        var endpoint = configuration["Notifications:Url"];
        if (string.IsNullOrWhiteSpace(endpoint)) return;
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new { @event = eventName, groupId, recipientId })
        };
        var secret = configuration["Notifications:Secret"];
        if (!string.IsNullOrEmpty(secret)) request.Headers.Add("X-Internal-Secret", secret);
        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Notification {EventName} failed for group {GroupId}", eventName, groupId);
        }
    }

    public Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default) => Send("draw.completed", groupId, null, cancellationToken);
    public Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default) => Send("chat.message", groupId, recipientId, cancellationToken);
    public Task NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) => Send("exchange.reminder", groupId, null, cancellationToken);
}
