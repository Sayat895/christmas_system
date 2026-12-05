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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SantaGroup>().HasIndex(group => group.InviteCode).IsUnique();
        modelBuilder.Entity<UserAccount>().HasIndex(user => user.Email).IsUnique();
        modelBuilder.Entity<UserAccount>().Property(user => user.Email).HasMaxLength(254);
        modelBuilder.Entity<UserAccount>().Property(user => user.DisplayName).HasMaxLength(80);
        modelBuilder.Entity<UserAccount>().Property(user => user.PasswordHash).HasMaxLength(512);
        modelBuilder.Entity<GroupMember>().HasIndex(member => new { member.GroupId, member.UserId }).IsUnique();
        modelBuilder.Entity<DrawAssignment>().HasIndex(pair => new { pair.GroupId, pair.GiverId }).IsUnique();
        modelBuilder.Entity<DrawAssignment>().HasIndex(pair => new { pair.GroupId, pair.RecipientId }).IsUnique();
        modelBuilder.Entity<ChatMessage>().HasIndex(message => new { message.GroupId, message.MemberId1, message.MemberId2 });
        modelBuilder.Entity<ChatMessage>().Property(message => message.Text).HasMaxLength(2000);
        modelBuilder.Entity<DrawExclusion>().HasIndex(pair => new { pair.GroupId, pair.GiverId, pair.RecipientId }).IsUnique();
        modelBuilder.Entity<SantaGroup>().Property(group => group.Budget).HasPrecision(10, 2);
        modelBuilder.Entity<SantaGroup>().HasMany(group => group.Members).WithOne().HasForeignKey(member => member.GroupId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SantaGroup>().HasMany(group => group.Exclusions).WithOne().HasForeignKey(exclusion => exclusion.GroupId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<GroupMember>().HasMany(member => member.Wishlist).WithOne().HasForeignKey(item => item.GroupMemberId).OnDelete(DeleteBehavior.Cascade);
    }
}
