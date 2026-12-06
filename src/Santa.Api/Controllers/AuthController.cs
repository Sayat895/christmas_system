using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Santa.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    AuthService authService,
    AccountDeletionService accountDeletionService,
    ICurrentUserService currentUserService) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    public Task<AuthResponse> Register(RegisterRequest request, CancellationToken cancellationToken) =>
        authService.Register(request, cancellationToken);

    [AllowAnonymous]
    [HttpPost("login")]
    public Task<AuthResponse> Login(LoginRequest request, CancellationToken cancellationToken) =>
        authService.Login(request, cancellationToken);

    [AllowAnonymous]
    [HttpGet("telegram/bot-info")]
    public TelegramBotInfoResponse GetTelegramBotInfo() =>
        authService.GetTelegramBotInfo();

    [AllowAnonymous]
    [HttpPost("telegram/web-login")]
    public Task<AuthResponse> ExchangeTelegramWebLogin(
        TelegramWebLoginRequest request,
        CancellationToken cancellationToken) =>
        authService.ExchangeTelegramWebLogin(request, cancellationToken);

    [Authorize]
    [HttpGet("me")]
    public Task<UserProfileResponse> Me(CancellationToken cancellationToken) =>
        authService.GetProfile(currentUserService.UserId, cancellationToken);

    [Authorize]
    [HttpPut("me")]
    public Task<UserProfileResponse> UpdateMe(UpdateProfileRequest request, CancellationToken cancellationToken) =>
        authService.UpdateProfile(currentUserService.UserId, request, cancellationToken);

    [Authorize]
    [HttpPost("telegram/link-code")]
    public Task<TelegramLinkCodeResponse> CreateTelegramLinkCode(CancellationToken cancellationToken) =>
        authService.CreateTelegramLinkCode(currentUserService.UserId, cancellationToken);

    [Authorize]
    [HttpDelete("telegram")]
    public async Task<IActionResult> UnlinkTelegram(CancellationToken cancellationToken)
    {
        await authService.UnlinkTelegram(currentUserService.UserId, cancellationToken);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me/deletion-impact")]
    public Task<AccountDeletionImpactResponse> DeletionImpact(CancellationToken cancellationToken) =>
        accountDeletionService.GetImpact(cancellationToken);

    [Authorize]
    [HttpDelete("me")]
    public async Task<IActionResult> DeleteMe(
        [FromBody] AccountDeletionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        await accountDeletionService.Delete(request ?? new AccountDeletionRequest(null), cancellationToken);
        return NoContent();
    }
}
