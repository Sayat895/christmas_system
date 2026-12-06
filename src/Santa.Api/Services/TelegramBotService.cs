using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Santa.Api.Services;

public sealed class TelegramBotRuntime(IConfiguration configuration)
{
    private string? detectedBotUsername;
    private string? detectedWebOrigin;

    public string? BotToken { get; } = TrimOrNull(
        configuration["TELEGRAM_BOT_TOKEN"] ?? configuration["Telegram:BotToken"]);

    public string? ConfiguredBotUsername { get; } = NormalizeUsername(
        configuration["TELEGRAM_BOT_USERNAME"] ?? configuration["Telegram:Username"]);

    public string? ConfiguredWebBaseUrl { get; } = TrimTrailingSlash(
        configuration["SANTA_WEB_BASE_URL"] ?? configuration["Telegram:WebBaseUrl"]);

    public bool UseExternalBot { get; } =
        bool.TryParse(configuration["Telegram:UseExternalBot"], out var external) && external;

    public bool IsDirectBotActive => !string.IsNullOrWhiteSpace(BotToken) && !UseExternalBot;

    public string? ResolvedBotUsername => detectedBotUsername ?? ConfiguredBotUsername;

    public void SetDetectedBotUsername(string? username)
    {
        var normalized = NormalizeUsername(username);
        if (normalized is not null)
        {
            detectedBotUsername = normalized;
        }
    }

    public void RecordPublicOrigin(string origin)
    {
        if (!string.IsNullOrWhiteSpace(origin))
        {
            detectedWebOrigin = origin.TrimEnd('/');
        }
    }

    public string BuildWebLoginLink(string? webLoginCode)
    {
        var baseUrl = ConfiguredWebBaseUrl ?? detectedWebOrigin;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return "";
        }

        return string.IsNullOrWhiteSpace(webLoginCode)
            ? baseUrl
            : $"{baseUrl}/?tg_login={Uri.EscapeDataString(webLoginCode)}";
    }

    public static string? NormalizeUsername(string? rawUsername)
    {
        var trimmed = rawUsername?.Trim().TrimStart('@');
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? TrimTrailingSlash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().TrimEnd('/');
}

public sealed class TelegramBotHostedService(
    TelegramBotRuntime runtime,
    IHttpClientFactory httpClientFactory,
    IServiceScopeFactory scopeFactory,
    ILogger<TelegramBotHostedService> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<long, byte> chatsAwaitingDisplayName = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!runtime.IsDirectBotActive)
        {
            return;
        }

        using var pollingClient = httpClientFactory.CreateClient();
        pollingClient.Timeout = TimeSpan.FromSeconds(45);

        await TryLoadBotIdentity(pollingClient, stoppingToken);
        await TryRegisterBotCommands(pollingClient, stoppingToken);

        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await FetchUpdates(pollingClient, offset, stoppingToken);
                foreach (var update in updates)
                {
                    offset = Math.Max(offset, update.UpdateId + 1);
                    await HandleUpdate(pollingClient, update, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Telegram polling iteration failed; retrying shortly");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task TryLoadBotIdentity(HttpClient httpClient, CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClient.GetFromJsonAsync<TelegramApiEnvelope<TelegramBotProfile>>(
                $"https://api.telegram.org/bot{runtime.BotToken}/getMe",
                cancellationToken);
            if (response?.Ok == true && response.Result?.Username is { } username)
            {
                runtime.SetDetectedBotUsername(username);
                logger.LogInformation("Connected to Telegram bot @{BotUsername}", username);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not fetch Telegram bot username via getMe");
        }
    }

    private async Task TryRegisterBotCommands(HttpClient httpClient, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                $"https://api.telegram.org/bot{runtime.BotToken}/setMyCommands",
                new
                {
                    commands = new[]
                    {
                        new { command = "start", description = "Начать работу" },
                        new { command = "login", description = "Войти на сайт" },
                        new { command = "register", description = "Создать аккаунт" },
                        new { command = "cancel", description = "Отменить действие" },
                        new { command = "help", description = "Показать команды" }
                    }
                },
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Telegram setMyCommands returned HTTP {StatusCode}", (int)response.StatusCode);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Could not register Telegram commands");
        }
    }

    private async Task<IReadOnlyList<TelegramUpdate>> FetchUpdates(
        HttpClient httpClient,
        long offset,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"https://api.telegram.org/bot{runtime.BotToken}/getUpdates",
            new { offset, timeout = 25, allowed_updates = new[] { "message" } },
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Telegram getUpdates returned HTTP {StatusCode}", (int)response.StatusCode);
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            return [];
        }

        var envelope = await response.Content.ReadFromJsonAsync<TelegramApiEnvelope<TelegramUpdate[]>>(cancellationToken);
        return envelope?.Result ?? [];
    }

    private async Task HandleUpdate(
        HttpClient httpClient,
        TelegramUpdate update,
        CancellationToken cancellationToken)
    {
        var message = update.Message;
        var text = message?.Text?.Trim();
        if (message is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        var chatId = message.Chat.Id;
        var (command, argument) = ParseCommand(text);

        if (text == "Войти на сайт")
        {
            await HandleLogin(httpClient, chatId, cancellationToken);
            return;
        }

        if (text == "Создать аккаунт")
        {
            await StartRegistration(httpClient, chatId, cancellationToken);
            return;
        }

        if (command == "/start")
        {
            if (!string.IsNullOrEmpty(argument))
            {
                await HandleAccountLink(httpClient, chatId, argument, cancellationToken);
                return;
            }

            chatsAwaitingDisplayName.TryRemove(chatId, out _);
            await SendMessage(
                httpClient,
                chatId,
                "Добро пожаловать в Тайного Санту! Выберите, что хотите сделать:",
                cancellationToken,
                StartKeyboard());
            return;
        }

        if (command == "/register")
        {
            await StartRegistration(httpClient, chatId, cancellationToken);
            return;
        }

        if (command == "/login")
        {
            await HandleLogin(httpClient, chatId, cancellationToken);
            return;
        }

        if (command == "/cancel")
        {
            chatsAwaitingDisplayName.TryRemove(chatId, out _);
            await SendMessage(httpClient, chatId, "Действие отменено.", cancellationToken, StartKeyboard());
            return;
        }

        if (command == "/help")
        {
            await SendMessage(
                httpClient,
                chatId,
                "Доступные команды:\n/start — регистрация или привязка по коду из профиля\n/login — получить ссылку для входа на сайт\n/cancel — отменить ввод имени",
                cancellationToken,
                StartKeyboard());
            return;
        }

        if (!string.IsNullOrEmpty(command))
        {
            await SendMessage(httpClient, chatId, "Неизвестная команда. Отправьте /help для списка команд.", cancellationToken);
            return;
        }

        if (chatsAwaitingDisplayName.TryRemove(chatId, out _))
        {
            await HandleDisplayNameSubmission(httpClient, chatId, text, cancellationToken);
        }
    }

    private async Task StartRegistration(HttpClient httpClient, long chatId, CancellationToken cancellationToken)
    {
        chatsAwaitingDisplayName[chatId] = 1;
        await SendMessage(
            httpClient,
            chatId,
            "Введите имя для аккаунта (от 2 до 80 символов). Для отмены отправьте /cancel.",
            cancellationToken,
            RemoveKeyboard());
    }

    private async Task HandleAccountLink(
        HttpClient httpClient,
        long chatId,
        string code,
        CancellationToken cancellationToken)
    {
        chatsAwaitingDisplayName.TryRemove(chatId, out _);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
            await authService.LinkTelegram(new TelegramLinkRequest(chatId, code), cancellationToken);
            await SendMessage(
                httpClient,
                chatId,
                "Telegram успешно привязан к вашему аккаунту Тайного Санты! Теперь уведомления будут приходить сюда.",
                cancellationToken,
                StartKeyboard());
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            await SendMessage(httpClient, chatId, $"Не удалось привязать аккаунт: {exception.Message}", cancellationToken);
        }
    }

    private async Task HandleLogin(HttpClient httpClient, long chatId, CancellationToken cancellationToken)
    {
        chatsAwaitingDisplayName.TryRemove(chatId, out _);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
            var authResponse = await authService.LoginTelegram(new TelegramLoginRequest(chatId), cancellationToken);
            var loginLink = runtime.BuildWebLoginLink(authResponse.WebLoginCode);
            if (string.IsNullOrEmpty(loginLink))
            {
                await SendMessage(
                    httpClient,
                    chatId,
                    "Аккаунт найден, но ссылка на сайт не настроена или содержит localhost. "
                    + "Задайте SANTA_WEB_BASE_URL адресом, доступным с вашего устройства.",
                    cancellationToken,
                    StartKeyboard());
                return;
            }

            await SendMessage(
                httpClient,
                chatId,
                "Аккаунт найден. Нажмите кнопку ниже, чтобы войти на сайт. Ссылка действует 5 минут.",
                cancellationToken,
                WebLoginKeyboard(loginLink));
        }
        catch (UnauthorizedAccessException exception)
        {
            await SendMessage(
                httpClient,
                chatId,
                $"Вход не выполнен: {exception.Message}\nОтправьте /register, чтобы создать новый аккаунт.",
                cancellationToken);
        }
    }

    private async Task HandleDisplayNameSubmission(
        HttpClient httpClient,
        long chatId,
        string displayName,
        CancellationToken cancellationToken)
    {
        if (displayName.Length is < 2 or > 80)
        {
            chatsAwaitingDisplayName[chatId] = 1;
            await SendMessage(httpClient, chatId, "Укажите имя длиной от 2 до 80 символов (или /cancel для отмены).", cancellationToken);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
            var authResponse = await authService.RegisterTelegram(
                new TelegramRegisterRequest(chatId, displayName),
                cancellationToken);
            var loginLink = runtime.BuildWebLoginLink(authResponse.WebLoginCode);
            if (string.IsNullOrEmpty(loginLink))
            {
                await SendMessage(
                    httpClient,
                    chatId,
                    $"Аккаунт «{displayName}» создан, но ссылка на сайт не настроена или содержит localhost. "
                    + "Задайте SANTA_WEB_BASE_URL адресом, доступным с вашего устройства.",
                    cancellationToken,
                    StartKeyboard());
                return;
            }

            await SendMessage(
                httpClient,
                chatId,
                $"Аккаунт «{displayName}» создан. Нажмите кнопку ниже, чтобы войти на сайт. Ссылка действует 5 минут.",
                cancellationToken,
                WebLoginKeyboard(loginLink));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            await SendMessage(httpClient, chatId, exception.Message, cancellationToken, StartKeyboard());
        }
    }

    private async Task SendMessage(
        HttpClient httpClient,
        long chatId,
        string text,
        CancellationToken cancellationToken,
        object? replyMarkup = null)
    {
        try
        {
            var payload = new Dictionary<string, object?>
            {
                ["chat_id"] = chatId,
                ["text"] = text
            };
            if (replyMarkup is not null)
            {
                payload["reply_markup"] = replyMarkup;
            }

            await httpClient.PostAsJsonAsync(
                $"https://api.telegram.org/bot{runtime.BotToken}/sendMessage",
                payload,
                cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not send Telegram reply to chat {ChatId}", chatId);
        }
    }

    private static object StartKeyboard() => new
    {
        keyboard = new[]
        {
            new[] { new { text = "Войти на сайт" }, new { text = "Создать аккаунт" } }
        },
        resize_keyboard = true,
        input_field_placeholder = "Выберите действие"
    };

    private static object RemoveKeyboard() => new { remove_keyboard = true };

    private static object WebLoginKeyboard(string url) => new
    {
        inline_keyboard = new[] { new[] { new { text = "Открыть сайт", url } } }
    };

    private static (string Command, string Argument) ParseCommand(string text)
    {
        if (!text.StartsWith('/'))
        {
            return ("", "");
        }

        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].Split('@', 2)[0].ToLowerInvariant();
        var argument = parts.Length > 1 ? parts[1].Trim() : "";
        return (command, argument);
    }

    private sealed record TelegramApiEnvelope<T>(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("result")] T? Result);

    private sealed record TelegramBotProfile(
        [property: JsonPropertyName("username")] string? Username);

    private sealed record TelegramUpdate(
        [property: JsonPropertyName("update_id")] long UpdateId,
        [property: JsonPropertyName("message")] TelegramMessage? Message);

    private sealed record TelegramMessage(
        [property: JsonPropertyName("chat")] TelegramChat Chat,
        [property: JsonPropertyName("text")] string? Text);

    private sealed record TelegramChat(
        [property: JsonPropertyName("id")] long Id);
}
