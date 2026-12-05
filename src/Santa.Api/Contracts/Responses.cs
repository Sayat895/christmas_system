namespace Santa.Api.Contracts;

public sealed record GroupAccessResponse(
    Guid Id,
    string Name,
    string InviteCode,
    decimal Budget,
    DateTime DrawDate,
    DateTime GiftExchangeDate);

public sealed record GroupSummaryResponse(
    Guid Id,
    string Name,
    decimal Budget,
    DateTime DrawDate,
    DateTime GiftExchangeDate,
    string InviteCode,
    bool IsOrganizer,
    string Status);

public sealed record GroupMemberResponse(Guid Id, string DisplayName, string? AvatarUrl, bool IsOrganizer);

public sealed record DrawExclusionResponse(Guid Id, string Giver, string Recipient);

public sealed record GroupDetailsResponse(
    Guid Id,
    string Name,
    decimal Budget,
    DateTime DrawDate,
    DateTime GiftExchangeDate,
    string InviteCode,
    bool PairsRevealed,
    bool IsOrganizer,
    IReadOnlyList<GroupMemberResponse> Members,
    IReadOnlyList<DrawExclusionResponse> Exclusions);

public sealed record WishlistItemResponse(string Name, string? Url, string? Comment, string? Sizes);

public sealed record WishlistResponse(string DoNotGift, IReadOnlyList<WishlistItemResponse> Items);

public sealed record RecipientResponse(
    string DisplayName,
    string? AvatarUrl,
    string DoNotGift,
    IReadOnlyList<WishlistItemResponse> Wishlist);

public sealed record GiftProgressResponse(int Total, int Purchased, int Received);

public sealed record RevealedPairResponse(string Giver, string Recipient);

public sealed record ChatPartnerResponse(Guid MemberId, string Role);

public sealed record ChatMessageResponse(Guid Id, bool IsMine, string Text, DateTime SentAtUtc);
public sealed record AppNotificationResponse(
    Guid Id,
    string GroupName,
    string Type,
    string Title,
    string Message,
    DateTime CreatedAtUtc,
    bool IsRead);

public sealed record EmailTestResponse(bool IsConfigured, bool Accepted, bool RateLimited, string Message);

public sealed record AccountDeletionImpactResponse(IReadOnlyList<AccountDeletionGroupResponse> Groups);

public sealed record AccountDeletionGroupResponse(
    Guid Id,
    string Name,
    DateTime GiftExchangeDate,
    bool WillBePreserved,
    bool IsOrganizer,
    IReadOnlyList<OrganizerCandidateResponse> EligibleSuccessors);

public sealed record OrganizerCandidateResponse(Guid UserId, string DisplayName);
