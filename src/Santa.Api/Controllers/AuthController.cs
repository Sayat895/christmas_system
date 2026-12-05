using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Santa.Api.Contracts;
using Santa.Api.Services;

namespace Santa.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    AuthService authService,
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

    [Authorize]
    [HttpGet("me")]
    public Task<UserProfileResponse> Me(CancellationToken cancellationToken) =>
        authService.GetProfile(currentUserService.UserId, cancellationToken);
}
