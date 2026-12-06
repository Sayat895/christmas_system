using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Santa.Api.Contracts;
using Santa.Api.Services;

namespace Santa.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/telegram")]
public sealed class TelegramController(
    AuthService authService,
    IConfiguration configuration) : ControllerBase
{
    [HttpPost("link")]
    public Task<AuthResponse> Link(
        TelegramLinkRequest request,
        CancellationToken cancellationToken)
    {
        EnsureBotSecret();
        return authService.LinkTelegram(request, cancellationToken);
    }

    [HttpPost("register")]
    public Task<AuthResponse> Register(
        TelegramRegisterRequest request,
        CancellationToken cancellationToken)
    {
        EnsureBotSecret();
        return authService.RegisterTelegram(request, cancellationToken);
    }

    [HttpPost("login")]
    public Task<AuthResponse> Login(
        TelegramLoginRequest request,
        CancellationToken cancellationToken)
    {
        EnsureBotSecret();
        return authService.LoginTelegram(request, cancellationToken);
    }

    private void EnsureBotSecret()
    {
        var configuredSecret = configuration["Notifications:Secret"];
        if (string.IsNullOrWhiteSpace(configuredSecret)
            || !Request.Headers.TryGetValue("X-Internal-Secret", out var suppliedSecret)
            || suppliedSecret.Count != 1
            || !string.Equals(suppliedSecret[0], configuredSecret, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Внутренний секрет Telegram-бота неверен.");
        }
    }
}
