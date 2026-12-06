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
    ILogger<PythonNotificationClient> logger,
    IServiceScopeFactory scopeFactory) : INotificationClient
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

        var telegramChatIds = new List<long>();
        using (var scope = scopeFactory.CreateScope())
        {
            var santaDbContext = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
            var query = santaDbContext.GroupMembers
                .Where(member => member.GroupId == groupId);
            if (recipientId is not null)
            {
                query = query.Where(member => member.UserId == recipientId.Value);
            }

            telegramChatIds = await query
                .Join(
                    santaDbContext.UserAccounts,
                    member => member.UserId,
                    account => account.Id,
                    (_, account) => account.TelegramChatId)
                .Where(chatId => chatId != null)
                .Select(chatId => chatId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new NotificationPayload(
                eventName,
                groupId,
                recipientId,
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
            logger.LogWarning(exception, "Notification {EventName} failed for group {GroupId}", eventName, groupId);
            return false;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Notification {EventName} timed out for group {GroupId}", eventName, groupId);
            return false;
        }
    }

    private sealed record NotificationPayload(
        string Event,
        Guid GroupId,
        Guid? RecipientId,
        IReadOnlyList<long> TelegramChatIds);
}
