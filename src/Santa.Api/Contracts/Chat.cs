using System.ComponentModel.DataAnnotations;

namespace Santa.Api.Contracts;

public sealed record SendAnonymousMessageRequest(
    [param: Required, StringLength(2_000, MinimumLength = 1)] string Text);

public sealed record ChatConversationResponse(
    Guid AssignmentId,
    string Title,
    string? AvatarUrl,
    string? LastMessage,
    DateTime? LastMessageAtUtc,
    bool IsGiver);

public sealed record AnonymousChatMessageResponse(
    Guid Id,
    bool IsMine,
    string Text,
    DateTime CreatedAtUtc);