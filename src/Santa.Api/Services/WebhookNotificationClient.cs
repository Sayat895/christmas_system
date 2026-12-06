using System.Net.Http.Json;

namespace Santa.Api.Services;

public interface INotificationClient
{
    Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default);

    Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default);

    Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default);
}

public sealed class WebhookNotificationClient(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<WebhookNotificationClient> logger) : INotificationClient
{
    public Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default) =>
        SendWebhookEvent("draw.completed", groupId, null, cancellationToken);

    public Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default) =>
        SendWebhookEvent("chat.message", groupId, recipientId, cancellationToken);

    public Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) =>
        SendWebhookEvent("exchange.reminder", groupId, null, cancellationToken);

    private async Task<bool> SendWebhookEvent(
        string eventName,
        Guid groupId,
        Guid? recipientId,
        CancellationToken cancellationToken)
    {
        var endpointUrl = configuration["Notifications:Url"];
        if (string.IsNullOrWhiteSpace(endpointUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            logger.LogError("Notification URL is not a valid HTTP endpoint");
            return false;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new WebhookNotificationPayload(eventName, groupId, recipientId))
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
            logger.LogWarning(exception, "Webhook notification {EventName} failed for group {GroupId}", eventName, groupId);
            return false;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Webhook notification {EventName} timed out for group {GroupId}", eventName, groupId);
            return false;
        }
    }

    private sealed record WebhookNotificationPayload(string Event, Guid GroupId, Guid? RecipientId);
}
