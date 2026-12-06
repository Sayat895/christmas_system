namespace Santa.Api.Domain;

public sealed class SantaGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public decimal Budget { get; set; }
    public DateTime DrawDate { get; set; }
    public DateTime GiftExchangeDate { get; set; }
    public bool PairsRevealed { get; set; }
    public string InviteCode { get; set; } = "";
    public Guid OrganizerId { get; set; }
    public DateTime? DrawnAt { get; set; }
    public bool ReminderSent { get; set; }
    public List<GroupMember> Members { get; set; } = [];
    public List<DrawExclusion> Exclusions { get; set; } = [];
}

public sealed class GroupMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public string DoNotGift { get; set; } = "";
    public bool GiftPurchased { get; set; }
    public bool GiftReceived { get; set; }
    public List<WishlistItem> Wishlist { get; set; } = [];
}

public sealed class WishlistItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupMemberId { get; set; }
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public string? Comment { get; set; }
    public string? Sizes { get; set; }
}

public sealed class DrawExclusion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid GiverId { get; set; }
    public Guid RecipientId { get; set; }
}

public sealed class DrawAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid GiverId { get; set; }
    public Guid RecipientId { get; set; }
}

public sealed class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid MemberId1 { get; set; }
    public Guid MemberId2 { get; set; }
    public Guid SenderMemberId { get; set; }
    public string Text { get; set; } = "";
    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class UserAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public string PasswordHash { get; set; } = "";
    public long? TelegramChatId { get; set; }
    public bool IsTelegramOnly { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class TelegramLinkCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public Guid UserId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}

public sealed class AppNotification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string GroupName { get; set; } = "";
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string DeduplicationKey { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAtUtc { get; set; }
}

public sealed class EmailOutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NotificationId { get; set; }
    public Guid RecipientUserId { get; set; }
    public string RecipientEmail { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentAtUtc { get; set; }
    public int AttemptCount { get; set; }
    public string? LastError { get; set; }
}

public sealed class AnonymousChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DrawAssignmentId { get; set; }
    public Guid SenderMemberId { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
