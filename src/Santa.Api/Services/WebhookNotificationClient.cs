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
    IServiceScopeFactory? scopeFactory = null,
    TelegramBotRuntime? telegramRuntime = null) : INotificationClient
{
    public Task NotifyDrawCompleted(Guid groupId, CancellationToken cancellationToken = default) =>
        SendEvent("draw.completed", groupId, null, cancellationToken);

    public Task NotifyChatMessage(Guid groupId, Guid recipientId, CancellationToken cancellationToken = default) =>
        SendEvent("chat.message", groupId, recipientId, cancellationToken);

    public Task<bool> NotifyExchangeReminder(Guid groupId, CancellationToken cancellationToken = default) =>
        SendEvent("exchange.reminder", groupId, null, cancellationToken);

    private async Task<bool> SendEvent(
        string eventName,
        Guid groupId,
        Guid? recipientUserId,
        CancellationToken cancellationToken)
    {
        var telegramChatIds = await LoadRecipientTelegramChatIds(groupId, recipientUserId, cancellationToken);

        // Если в API задан TELEGRAM_BOT_TOKEN напрямую (например, на Railway без второго контейнера), отправляем уведомления в Telegram напрямую.
        if (telegramRuntime?.IsDirectBotActive == true)
        {
            return await SendDirectTelegramMessages(eventName, telegramChatIds, cancellationToken);
        }

        return await SendExternalWebhook(eventName, groupId, recipientUserId, telegramChatIds, cancellationToken);
    }

    private async Task<bool> SendDirectTelegramMessages(
        string eventName,
        IReadOnlyList<long> chatIds,
        CancellationToken cancellationToken)
    {
        if (chatIds.Count == 0 || string.IsNullOrWhiteSpace(telegramRuntime?.BotToken))
        {
            return false;
        }

        var text = eventName switch
        {
            "draw.completed" => "🎄 Жеребьёвка проведена! Откройте приложение, чтобы узнать своего получателя.",
            "chat.message" => "✉️ Вам пришло новое анонимное сообщение в Тайном Санте.",
            "exchange.reminder" => "🎁 Скоро день вручения подарков! Проверьте статус своего подарка.",
            _ => "🔔 Новое уведомление в Тайном Санте."
        };

        var anyDelivered = false;
        foreach (var chatId in chatIds)
        {
            try
            {
                using var response = await httpClient.PostAsJsonAsync(
                    $"https://api.telegram.org/bot{telegramRuntime.BotToken}/sendMessage",
                    new { chat_id = chatId, text },
                    cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    anyDelivered = true;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
            {
                logger.LogWarning(exception, "Direct Telegram delivery failed for chat {ChatId}", chatId);
            }
        }

        return anyDelivered;
    }

    private async Task<bool> SendExternalWebhook(
        string eventName,
        Guid groupId,
        Guid? recipientUserId,
        IReadOnlyList<long> telegramChatIds,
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
