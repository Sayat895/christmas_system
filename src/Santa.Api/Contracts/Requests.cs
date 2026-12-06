namespace Santa.Api.Contracts;

public sealed record CreateGroupRequest(
    string Name,
    decimal Budget,
    DateTime DrawDate,
    DateTime GiftExchangeDate,
    string? DisplayName = null);

public sealed record UpdateGroupRequest(
    string Name,
    decimal Budget,
    DateTime DrawDate,
    DateTime GiftExchangeDate);

public sealed record JoinGroupRequest(string InviteCode, string? DisplayName = null);

public sealed record WishlistItemRequest(string Name, string? Url, string? Comment, string? Sizes);

public sealed record WishlistRequest(string DoNotGift, IReadOnlyList<WishlistItemRequest> Items);

public sealed record ExclusionRequest(Guid GiverId, Guid RecipientId);
