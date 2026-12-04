using System.Security.Claims;

namespace Santa.Api.Services;

public interface ICurrentUserService
{
    Guid UserId { get; }
}

public sealed class CurrentUserService(IHttpContextAccessor contextAccessor) : ICurrentUserService
{
    public Guid UserId => Guid.TryParse(contextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
        ? userId
        : throw new UnauthorizedAccessException("Требуется авторизация пользователя.");
}
