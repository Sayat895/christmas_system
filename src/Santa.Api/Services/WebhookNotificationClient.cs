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
    ILogger<WebhookNotificationClient> logger,
    IServiceScopeFactory? scopeFactory = null) : INotificationClient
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
        Guid? recipientUserId,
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

        var telegramChatIds = await LoadRecipientTelegramChatIds(groupId, recipientUserId, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new WebhookNotificationPayload(
                eventName,
                groupId,
                recipientUserId,
                telegramChatIds))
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

    private async Task<IReadOnlyList<long>> LoadRecipientTelegramChatIds(
        Guid groupId,
        Guid? recipientUserId,
        CancellationToken cancellationToken)
    {
        if (scopeFactory is null)
        {
            return [];
        }

        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetService<SantaDbContext>();
        if (dbContext is null)
        {
            return [];
        }

        var membersQuery = dbContext.GroupMembers
            .AsNoTracking()
            .Where(member => member.GroupId == groupId);
        if (recipientUserId is not null)
        {
            membersQuery = membersQuery.Where(member => member.UserId == recipientUserId.Value);
        }

        return await membersQuery
            .Join(
                dbContext.UserAccounts.AsNoTracking(),
                member => member.UserId,
                account => account.Id,
                (_, account) => account.TelegramChatId)
            .Where(chatId => chatId != null)
            .Select(chatId => chatId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private sealed record WebhookNotificationPayload(
        string Event,
        Guid GroupId,
        Guid? RecipientId,
        IReadOnlyList<long> TelegramChatIds);
}
