using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Santa.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/telegram")]
public sealed class TelegramController(
    AuthService authService,
    IConfiguration configuration) : ControllerBase
{
    [HttpPost("link")]
    public Task<AuthResponse> Link(TelegramLinkRequest request, CancellationToken cancellationToken)
    {
        EnsureValidBotSecret();
        return authService.LinkTelegram(request, cancellationToken);
    }

    [HttpPost("register")]
    public Task<AuthResponse> Register(TelegramRegisterRequest request, CancellationToken cancellationToken)
    {
        EnsureValidBotSecret();
        return authService.RegisterTelegram(request, cancellationToken);
    }

    [HttpPost("login")]
    public Task<AuthResponse> Login(TelegramLoginRequest request, CancellationToken cancellationToken)
    {
        EnsureValidBotSecret();
        return authService.LoginTelegram(request, cancellationToken);
    }

    private void EnsureValidBotSecret()
    {
        var configuredSecret = configuration["Notifications:Secret"];
        if (string.IsNullOrWhiteSpace(configuredSecret)
            || !Request.Headers.TryGetValue("X-Internal-Secret", out var suppliedHeader)
            || suppliedHeader.Count != 1
            || suppliedHeader[0] is not { } suppliedSecret)
        {
            throw new UnauthorizedAccessException("Внутренний секрет Telegram-бота неверен.");
        }

        var expectedBytes = Encoding.UTF8.GetBytes(configuredSecret);
        var actualBytes = Encoding.UTF8.GetBytes(suppliedSecret);
        if (!CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            throw new UnauthorizedAccessException("Внутренний секрет Telegram-бота неверен.");
        }
    }
}
