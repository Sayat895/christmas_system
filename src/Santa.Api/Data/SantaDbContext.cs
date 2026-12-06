using Santa.Api.Domain;

namespace Santa.Api.Data;

public sealed class SantaDbContext(DbContextOptions<SantaDbContext> options) : DbContext(options)
{
    public DbSet<SantaGroup> SantaGroups => Set<SantaGroup>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<DrawExclusion> DrawExclusions => Set<DrawExclusion>();
    public DbSet<DrawAssignment> DrawAssignments => Set<DrawAssignment>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<AppNotification> AppNotifications => Set<AppNotification>();
    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();
    public DbSet<AnonymousChatMessage> AnonymousChatMessages => Set<AnonymousChatMessage>();
    public DbSet<TelegramLinkCode> TelegramLinkCodes => Set<TelegramLinkCode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SantaGroup>().HasIndex(group => group.InviteCode).IsUnique();
        modelBuilder.Entity<UserAccount>().HasIndex(user => user.Email).IsUnique();
        modelBuilder.Entity<UserAccount>().Property(user => user.Email).HasMaxLength(254);
        modelBuilder.Entity<UserAccount>().Property(user => user.DisplayName).HasMaxLength(80);
        modelBuilder.Entity<UserAccount>().Property(user => user.AvatarUrl).HasMaxLength(2048);
        modelBuilder.Entity<UserAccount>().Property(user => user.PasswordHash).HasMaxLength(512);
        modelBuilder.Entity<GroupMember>().HasIndex(member => new { member.GroupId, member.UserId }).IsUnique();
        modelBuilder.Entity<DrawAssignment>().HasIndex(pair => new { pair.GroupId, pair.GiverId }).IsUnique();
        modelBuilder.Entity<DrawAssignment>().HasIndex(pair => new { pair.GroupId, pair.RecipientId }).IsUnique();
        modelBuilder.Entity<ChatMessage>().HasIndex(message => new { message.GroupId, message.MemberId1, message.MemberId2 });
        modelBuilder.Entity<ChatMessage>().Property(message => message.Text).HasMaxLength(2000);
        modelBuilder.Entity<DrawExclusion>().HasIndex(pair => new { pair.GroupId, pair.GiverId, pair.RecipientId }).IsUnique();
        modelBuilder.Entity<SantaGroup>().Property(group => group.Budget).HasPrecision(10, 2);
        modelBuilder.Entity<AppNotification>().Property(notification => notification.GroupName).HasMaxLength(100);
        modelBuilder.Entity<AppNotification>().Property(notification => notification.Type).HasMaxLength(40);
        modelBuilder.Entity<AppNotification>().Property(notification => notification.Title).HasMaxLength(160);
        modelBuilder.Entity<AppNotification>().Property(notification => notification.Message).HasMaxLength(1_000);
        modelBuilder.Entity<AppNotification>().Property(notification => notification.DeduplicationKey).HasMaxLength(200);
        modelBuilder.Entity<AppNotification>().HasIndex(notification => notification.DeduplicationKey).IsUnique();
        modelBuilder.Entity<AppNotification>().HasIndex(notification => new { notification.UserId, notification.CreatedAtUtc });
        modelBuilder.Entity<AppNotification>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<EmailOutboxMessage>().Property(message => message.RecipientEmail).HasMaxLength(254);
        modelBuilder.Entity<EmailOutboxMessage>().Property(message => message.Subject).HasMaxLength(200);
        modelBuilder.Entity<EmailOutboxMessage>().Property(message => message.LastError).HasMaxLength(1_000);
        modelBuilder.Entity<EmailOutboxMessage>().HasIndex(message => message.NotificationId).IsUnique();
        modelBuilder.Entity<EmailOutboxMessage>().HasIndex(message => new { message.SentAtUtc, message.NextAttemptAtUtc });
        modelBuilder.Entity<AnonymousChatMessage>().Property(message => message.Text).HasMaxLength(2_000);
        modelBuilder.Entity<AnonymousChatMessage>().HasIndex(message => new { message.DrawAssignmentId, message.CreatedAtUtc });
        modelBuilder.Entity<AnonymousChatMessage>()
            .HasOne<DrawAssignment>()
            .WithMany()
            .HasForeignKey(message => message.DrawAssignmentId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AnonymousChatMessage>()
            .HasOne<GroupMember>()
            .WithMany()
            .HasForeignKey(message => message.SenderMemberId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UserAccount>().HasIndex(user => user.TelegramChatId).IsUnique();
        modelBuilder.Entity<TelegramLinkCode>().HasIndex(code => code.Code).IsUnique();
        modelBuilder.Entity<TelegramLinkCode>().Property(code => code.Code).HasMaxLength(20);
        modelBuilder.Entity<TelegramLinkCode>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(code => code.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SantaGroup>().HasMany(group => group.Members).WithOne().HasForeignKey(member => member.GroupId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SantaGroup>().HasMany(group => group.Exclusions).WithOne().HasForeignKey(exclusion => exclusion.GroupId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<GroupMember>().HasMany(member => member.Wishlist).WithOne().HasForeignKey(item => item.GroupMemberId).OnDelete(DeleteBehavior.Cascade);
    }
}
