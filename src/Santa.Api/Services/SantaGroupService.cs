using System.Security.Cryptography;
using Santa.Api.Contracts;
using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class SantaGroupService(SantaDbContext db, ICurrentUserService currentUser, SecretSantaDrawService drawService, INotificationClient notifications)
{
    public async Task<SantaGroup> Create(CreateGroupRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Budget < 0 || request.GiftExchangeDate.Date < request.DrawDate.Date)
            throw new ArgumentException("Проверьте название, бюджет и даты группы.");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        var group = new SantaGroup
        {
            Name = request.Name.Trim(), Budget = request.Budget, DrawDate = request.DrawDate,
            GiftExchangeDate = request.GiftExchangeDate, OrganizerId = currentUser.UserId, InviteCode = code
        };
        group.Members.Add(new GroupMember { UserId = currentUser.UserId, DisplayName = request.DisplayName.Trim() });
        db.SantaGroups.Add(group);
        await db.SaveChangesAsync(ct);
        return group;
    }

    public async Task<IReadOnlyList<object>> List(CancellationToken ct) => await db.SantaGroups
        .Where(group => group.Members.Any(member => member.UserId == currentUser.UserId))
        .Select(group => new { group.Id, group.Name, group.Budget, group.DrawDate, group.GiftExchangeDate, group.InviteCode, IsOrganizer = group.OrganizerId == currentUser.UserId, Status = group.DrawnAt == null ? "waiting" : group.GiftExchangeDate.Date < DateTime.UtcNow.Date ? "completed" : "drawn" })
        .Cast<object>().ToListAsync(ct);

    public async Task<SantaGroup> Join(JoinGroupRequest request, CancellationToken ct)
    {
        var group = await db.SantaGroups.Include(group => group.Members).SingleOrDefaultAsync(group => group.InviteCode == request.InviteCode, ct)
            ?? throw new KeyNotFoundException("Пригласительная ссылка недействительна.");
        if (group.DrawnAt != null) throw new InvalidOperationException("В группу нельзя вступить после жеребьёвки.");
        if (!group.Members.Any(member => member.UserId == currentUser.UserId))
            group.Members.Add(new GroupMember { UserId = currentUser.UserId, DisplayName = request.DisplayName.Trim() });
        await db.SaveChangesAsync(ct);
        return group;
    }

    public async Task<object> Details(Guid groupId, CancellationToken ct)
    {
        var group = await MemberGroup(groupId, ct);
        return new { group.Id, group.Name, group.Budget, group.DrawDate, group.GiftExchangeDate, group.InviteCode, group.PairsRevealed,
            IsOrganizer = group.OrganizerId == currentUser.UserId,
            Members = group.Members.Select(member => new { member.Id, member.DisplayName, member.AvatarUrl, IsOrganizer = member.UserId == group.OrganizerId }) };
    }

    public async Task Draw(Guid groupId, CancellationToken ct)
    {
        var group = await db.SantaGroups.Include(group => group.Members).Include(group => group.Exclusions).SingleOrDefaultAsync(group => group.Id == groupId, ct)
            ?? throw new KeyNotFoundException();
        if (group.OrganizerId != currentUser.UserId) throw new UnauthorizedAccessException("Только организатор может запустить жеребьёвку.");
        if (group.DrawnAt != null) throw new InvalidOperationException("Жеребьёвка уже проведена.");
        var assignments = drawService.Draw(group.Members.Select(member => member.Id).ToArray(), group.Exclusions.Select(pair => (pair.GiverId, pair.RecipientId)));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var (giverId, recipientId) in assignments)
            db.DrawAssignments.Add(new DrawAssignment { GroupId = group.Id, GiverId = giverId, RecipientId = recipientId });
        group.DrawnAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await notifications.NotifyDrawCompleted(group.Id, ct);
    }

    public async Task<object> Recipient(Guid groupId, CancellationToken ct)
    {
        var member = await db.GroupMembers.SingleOrDefaultAsync(member => member.GroupId == groupId && member.UserId == currentUser.UserId, ct)
            ?? throw new UnauthorizedAccessException("Вы не состоите в этой группе.");
        var pair = await db.DrawAssignments.Where(pair => pair.GroupId == groupId && pair.GiverId == member.Id)
            .Join(db.GroupMembers, pair => pair.RecipientId, recipient => recipient.Id, (pair, recipient) => recipient)
            .Include(recipient => recipient.Wishlist).SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("Жеребьёвка ещё не проведена.");
        return new { pair.DisplayName, pair.AvatarUrl, pair.DoNotGift, Wishlist = pair.Wishlist.Select(item => new { item.Name, item.Url, item.Comment, item.Sizes }) };
    }

    public async Task SaveWishlist(Guid groupId, WishlistRequest request, CancellationToken ct)
    {
        var member = await db.GroupMembers.Include(member => member.Wishlist).SingleOrDefaultAsync(member => member.GroupId == groupId && member.UserId == currentUser.UserId, ct)
            ?? throw new UnauthorizedAccessException("Вы не состоите в этой группе.");
        member.DoNotGift = request.DoNotGift;
        db.WishlistItems.RemoveRange(member.Wishlist);
        member.Wishlist = request.Items.Select(item => new WishlistItem { Name = item.Name, Url = item.Url, Comment = item.Comment, Sizes = item.Sizes }).ToList();
        await db.SaveChangesAsync(ct);
    }

    public async Task SetGiftStatus(Guid groupId, bool purchased, CancellationToken ct)
    {
        var member = await db.GroupMembers.SingleOrDefaultAsync(member => member.GroupId == groupId && member.UserId == currentUser.UserId, ct)
            ?? throw new UnauthorizedAccessException("Вы не состоите в этой группе.");
        if (purchased) member.GiftPurchased = true;
        else member.GiftReceived = true;
        await db.SaveChangesAsync(ct);
    }

    public async Task<object> Progress(Guid groupId, CancellationToken ct)
    {
        var group = await db.SantaGroups.Include(group => group.Members).SingleOrDefaultAsync(group => group.Id == groupId, ct) ?? throw new KeyNotFoundException();
        if (group.OrganizerId != currentUser.UserId) throw new UnauthorizedAccessException("Прогресс доступен организатору.");
        return new { total = group.Members.Count, purchased = group.Members.Count(member => member.GiftPurchased), received = group.Members.Count(member => member.GiftReceived) };
    }

    public async Task<IReadOnlyList<object>> Reveal(Guid groupId, CancellationToken ct)
    {
        var group = await db.SantaGroups.SingleOrDefaultAsync(group => group.Id == groupId, ct) ?? throw new KeyNotFoundException();
        if (!group.PairsRevealed && DateTime.UtcNow.Date < group.GiftExchangeDate.Date) throw new InvalidOperationException("Пары откроются в день вручения.");
        if (!await db.GroupMembers.AnyAsync(member => member.GroupId == groupId && member.UserId == currentUser.UserId, ct)) throw new UnauthorizedAccessException();
        return await db.DrawAssignments.Where(pair => pair.GroupId == groupId)
            .Join(db.GroupMembers, pair => pair.GiverId, giver => giver.Id, (pair, giver) => new { pair, giver })
            .Join(db.GroupMembers, pair => pair.pair.RecipientId, recipient => recipient.Id, (pair, recipient) => (object)new { Giver = pair.giver.DisplayName, Recipient = recipient.DisplayName })
            .ToListAsync(ct);
    }

    public async Task AddExclusion(Guid groupId, ExclusionRequest request, CancellationToken ct)
    {
        var group = await db.SantaGroups.Include(group => group.Members).SingleOrDefaultAsync(group => group.Id == groupId, ct) ?? throw new KeyNotFoundException();
        if (group.OrganizerId != currentUser.UserId) throw new UnauthorizedAccessException("Настраивать исключения может только организатор.");
        if (group.DrawnAt != null) throw new InvalidOperationException("После жеребьёвки исключения нельзя менять.");
        if (request.GiverId == request.RecipientId || group.Members.All(member => member.Id != request.GiverId) || group.Members.All(member => member.Id != request.RecipientId))
            throw new ArgumentException("Укажите двух разных участников этой группы.");
        db.DrawExclusions.Add(new DrawExclusion { GroupId = groupId, GiverId = request.GiverId, RecipientId = request.RecipientId });
        await db.SaveChangesAsync(ct);
    }

    public async Task SetRevealed(Guid groupId, bool revealed, CancellationToken ct)
    {
        var group = await db.SantaGroups.SingleOrDefaultAsync(group => group.Id == groupId, ct) ?? throw new KeyNotFoundException();
        if (group.OrganizerId != currentUser.UserId) throw new UnauthorizedAccessException("Только организатор может раскрыть пары.");
        group.PairsRevealed = revealed;
        await db.SaveChangesAsync(ct);
    }

    private async Task<SantaGroup> MemberGroup(Guid groupId, CancellationToken ct) =>
        await db.SantaGroups.Include(group => group.Members).SingleOrDefaultAsync(group => group.Id == groupId && group.Members.Any(member => member.UserId == currentUser.UserId), ct)
        ?? throw new KeyNotFoundException("Группа не найдена.");
}
