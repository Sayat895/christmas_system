using System.Net.Http.Json;

namespace Santa.Api.Services;

public interface INotificationClient
{
    Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default);

    Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default);

    Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default);
}

public sealed class PythonNotificationClient(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<PythonNotificationClient> logger) : INotificationClient
{
    public async Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default)
    {
        await Send("draw.completed", groupId, null, cancellationToken);
    }

    public async Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default)
    {
        await Send("chat.message", groupId, recipientId, cancellationToken);
    }

    public Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) =>
        Send("exchange.reminder", groupId, null, cancellationToken);

    private async Task<bool> Send(
        string eventName,
        Guid groupId,
        Guid? recipientId,
        CancellationToken cancellationToken)
    {
        var endpointSetting = configuration["Notifications:Url"];
        if (string.IsNullOrWhiteSpace(endpointSetting))
        {
            return false;
        }

        if (!Uri.TryCreate(endpointSetting, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            logger.LogError("Notification URL is not a valid HTTP endpoint");
            return false;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new NotificationPayload(eventName, groupId, recipientId))
        };

        var sharedSecret = configuration["Notifications:Secret"];
        if (!string.IsNullOrEmpty(sharedSecret))
        {
            request.Headers.TryAddWithoutValidation("X-Internal-Secret", sharedSecret);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Notification {EventName} failed for group {GroupId}", eventName, groupId);
            return false;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Notification {EventName} timed out for group {GroupId}", eventName, groupId);
            return false;
        }
    }

    private sealed record NotificationPayload(string Event, Guid GroupId, Guid? RecipientId);
}
