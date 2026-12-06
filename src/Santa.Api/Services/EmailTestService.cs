using Microsoft.Extensions.Caching.Memory;

namespace Santa.Api.Services;

public sealed class EmailTestService(
    SantaDbContext dbContext,
    ICurrentUserService currentUserService,
    IEmailSender emailSender,
    IMemoryCache memoryCache,
    ILogger<EmailTestService> logger)
{
    private static readonly TimeSpan CooldownPeriod = TimeSpan.FromMinutes(1);

    public async Task<EmailTestResponse> Send(CancellationToken cancellationToken)
    {
        if (!emailSender.IsConfigured)
        {
            return new EmailTestResponse(false, false, false, "SMTP не настроен на сервере.");
        }

        var user = await dbContext.UserAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(account => account.Id == currentUserService.UserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        if (user.IsTelegramOnly)
        {
            return new EmailTestResponse(
                true,
                false,
                false,
                "Аккаунт создан через Telegram без email-адреса. Уведомления приходят в Telegram-бота.");
        }

        var cooldownKey = $"email-test:{user.Id}";
        if (memoryCache.TryGetValue(cooldownKey, out _))
        {
            return new EmailTestResponse(true, false, true, "Повторная проверка будет доступна через минуту.");
        }

        memoryCache.Set(cooldownKey, true, CooldownPeriod);
        try
        {
            await emailSender.Send(
                user.Email,
                "Проверка почтовых уведомлений",
                "Это тестовое письмо от приложения «Тайный Санта». Если вы его получили, SMTP-доставка работает.",
                cancellationToken);
            return new EmailTestResponse(true, true, false, "Почтовый сервер принял тестовое письмо.");
        }
        catch (EmailDeliveryException exception)
        {
            logger.LogWarning(exception, "SMTP test email could not be delivered for user {UserId}", user.Id);
            return new EmailTestResponse(true, false, false, "SMTP не принял письмо. Проверьте настройки почты сервера.");
        }
    }
}