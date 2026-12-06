using System.ComponentModel.DataAnnotations;

namespace Santa.Api.Contracts;

public sealed record RegisterRequest(
    [param: Required, EmailAddress, StringLength(254)] string Email,
    [param: Required, StringLength(80, MinimumLength = 2)] string DisplayName,
    [param: Required, StringLength(128, MinimumLength = 10)] string Password);

public sealed record LoginRequest(
    [param: Required, EmailAddress, StringLength(254)] string Email,
    [param: Required, StringLength(128, MinimumLength = 10)] string Password);

public sealed record UpdateProfileRequest(
    [param: Required, StringLength(80, MinimumLength = 2)] string DisplayName,
    [param: StringLength(2048)] string? AvatarUrl);

public sealed record UserProfileResponse(
    Guid Id,
    string Email,
    string DisplayName,
    string? AvatarUrl,
    bool TelegramLinked);

public sealed record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, UserProfileResponse User);

public sealed record AccountDeletionRequest(IReadOnlyList<OrganizerTransferRequest>? OrganizerTransfers);

public sealed record OrganizerTransferRequest(Guid GroupId, Guid NewOrganizerUserId);

public sealed record TelegramLinkCodeResponse(
    string Code,
    DateTime ExpiresAtUtc,
    string? BotUsername,
    string DeepLink);
public sealed record TelegramLinkRequest(
    [param: Required] long TelegramChatId,
    [param: Required, StringLength(20, MinimumLength = 4)] string Code);
public sealed record TelegramRegisterRequest(
    [param: Required] long TelegramChatId,
    [param: Required, StringLength(80, MinimumLength = 2)] string DisplayName);
public sealed record TelegramLoginRequest([param: Required] long TelegramChatId);
