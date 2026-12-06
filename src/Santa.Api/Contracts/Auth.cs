using System.ComponentModel.DataAnnotations;

namespace Santa.Api.Contracts;

public sealed record RegisterRequest(
    [param: Required(ErrorMessage = "Укажите email."), EmailAddress(ErrorMessage = "Введите корректный email."), StringLength(254, ErrorMessage = "Email не должен превышать 254 символа.")] string Email,
    [param: Required(ErrorMessage = "Укажите имя."), StringLength(80, MinimumLength = 2, ErrorMessage = "Имя должно содержать от 2 до 80 символов.")] string DisplayName,
    [param: Required(ErrorMessage = "Укажите пароль."), StringLength(128, MinimumLength = 10, ErrorMessage = "Пароль должен содержать от 10 до 128 символов.")] string Password);

public sealed record LoginRequest(
    [param: Required(ErrorMessage = "Укажите email."), EmailAddress(ErrorMessage = "Введите корректный email."), StringLength(254, ErrorMessage = "Email не должен превышать 254 символа.")] string Email,
    [param: Required(ErrorMessage = "Укажите пароль."), StringLength(128, MinimumLength = 10, ErrorMessage = "Пароль должен содержать от 10 до 128 символов.")] string Password);

public sealed record UpdateProfileRequest(
    [param: Required(ErrorMessage = "Укажите имя."), StringLength(80, MinimumLength = 2, ErrorMessage = "Имя должно содержать от 2 до 80 символов.")] string DisplayName,
    [param: StringLength(2048, ErrorMessage = "Ссылка на аватар не должна превышать 2048 символов.")] string? AvatarUrl);

public sealed record UserProfileResponse(Guid Id, string Email, string DisplayName, string? AvatarUrl);

public sealed record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, UserProfileResponse User);

public sealed record AccountDeletionRequest(IReadOnlyList<OrganizerTransferRequest>? OrganizerTransfers);

public sealed record OrganizerTransferRequest(Guid GroupId, Guid NewOrganizerUserId);
