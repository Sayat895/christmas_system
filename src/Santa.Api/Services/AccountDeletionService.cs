using Santa.Api.Contracts;
using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class AccountDeletionService(
    SantaDbContext santaDbContext,
    ICurrentUserService currentUserService,
    AppNotificationService notificationService)
{
    public async Task<AccountDeletionImpactResponse> GetImpact(CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var groups = await GetUserGroups(userId, cancellationToken);
        var activeUserIds = await santaDbContext.UserAccounts
            .AsNoTracking()
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        var activeUserIdSet = activeUserIds.ToHashSet();
        var today = DateTime.UtcNow.Date;

        return new AccountDeletionImpactResponse(groups.Select(group =>
        {
            var isOrganizer = group.OrganizerId == userId;
            var willBePreserved = isOrganizer && IsExchangeWithinAWeek(group, today);
            var successors = willBePreserved
                ? group.Members
                    .Where(member => member.UserId != userId && activeUserIdSet.Contains(member.UserId))
                    .Select(member => new OrganizerCandidateResponse(member.UserId, member.DisplayName))
                    .OrderBy(candidate => candidate.DisplayName)
                    .ToArray()
                : [];

            return new AccountDeletionGroupResponse(
                group.Id,
                group.Name,
                group.GiftExchangeDate,
                willBePreserved,
                isOrganizer,
                successors);
        }).ToArray());
    }

    public async Task Delete(AccountDeletionRequest request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var user = await santaDbContext.UserAccounts.SingleOrDefaultAsync(
            account => account.Id == userId,
            cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");
        var groups = await GetUserGroups(userId, cancellationToken);
        var activeUserIds = await santaDbContext.UserAccounts
            .AsNoTracking()
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        var activeUserIdSet = activeUserIds.ToHashSet();
        var today = DateTime.UtcNow.Date;
        var groupsToPreserve = groups
            .Where(group => group.OrganizerId == userId && IsExchangeWithinAWeek(group, today))
            .ToArray();
        var transferSelections = request.OrganizerTransfers ?? [];

        if (transferSelections.Select(transfer => transfer.GroupId).Distinct().Count() != transferSelections.Count)
        {
            throw new ArgumentException("Для каждой группы укажите только одного нового организатора.");
        }

        var requestedGroupIds = transferSelections.Select(transfer => transfer.GroupId).ToHashSet();
        if (!requestedGroupIds.SetEquals(groupsToPreserve.Select(group => group.Id)))
        {
            throw new ArgumentException("Перед удалением выберите нового организатора для каждой сохраняемой группы.");
        }

        var transfers = new Dictionary<Guid, GroupMember>();
        foreach (var group in groupsToPreserve)
        {
            var selection = transferSelections.Single(transfer => transfer.GroupId == group.Id);
            var successor = group.Members.SingleOrDefault(member =>
                member.UserId == selection.NewOrganizerUserId
                && member.UserId != userId
                && activeUserIdSet.Contains(member.UserId));
            if (successor is null)
            {
                throw new ArgumentException($"Выберите действующего участника группы «{group.Name}».");
            }

            transfers.Add(group.Id, successor);
        }

        await using var transaction = await santaDbContext.Database.BeginTransactionAsync(cancellationToken);
        var groupsToDelete = groups
            .Where(group => group.OrganizerId == userId && !IsExchangeWithinAWeek(group, today))
            .ToHashSet();

        foreach (var group in groups)
        {
            if (groupsToDelete.Contains(group))
            {
                await NotifyGroup(
                    group,
                    userId,
                    "group-closed",
                    "Группа закрыта",
                    "Организатор удалил аккаунт. Группа закрыта.",
                    cancellationToken);
                var assignments = await santaDbContext.DrawAssignments
                    .Where(assignment => assignment.GroupId == group.Id)
                    .ToListAsync(cancellationToken);
                santaDbContext.DrawAssignments.RemoveRange(assignments);
                santaDbContext.SantaGroups.Remove(group);
                continue;
            }

            var member = group.Members.SingleOrDefault(groupMember => groupMember.UserId == userId);
            var isOrganizer = group.OrganizerId == userId;
            if (isOrganizer)
            {
                var successor = transfers[group.Id];
                group.OrganizerId = successor.UserId;
                await NotifyGroup(
                    group,
                    userId,
                    "organizer-changed",
                    "Сменился организатор",
                    $"Прежний организатор удалил аккаунт. Теперь группу организует {successor.DisplayName}.",
                    cancellationToken);
            }
            else
            {
                await NotifyGroup(
                    group,
                    userId,
                    "member-left",
                    "Изменился состав группы",
                    "Один из участников удалил аккаунт. Группа осталась доступна остальным участникам.",
                    cancellationToken);
            }

            if (member is null)
            {
                continue;
            }

            if (group.DrawnAt is not null)
            {
                var assignmentIds = await santaDbContext.DrawAssignments
                    .Where(assignment => assignment.GroupId == group.Id
                        && (assignment.GiverId == member.Id || assignment.RecipientId == member.Id))
                    .Select(assignment => assignment.Id)
                    .ToListAsync(cancellationToken);
                var chatMessages = await santaDbContext.AnonymousChatMessages
                    .Where(message => assignmentIds.Contains(message.DrawAssignmentId))
                    .ToListAsync(cancellationToken);
                santaDbContext.AnonymousChatMessages.RemoveRange(chatMessages);
                member.UserId = Guid.NewGuid();
                member.DisplayName = "Удалённый участник";
                member.AvatarUrl = null;
                member.DoNotGift = "";
                member.Wishlist.Clear();
            }
            else
            {
                var memberExclusions = group.Exclusions
                    .Where(exclusion => exclusion.GiverId == member.Id || exclusion.RecipientId == member.Id)
                    .ToArray();
                santaDbContext.DrawExclusions.RemoveRange(memberExclusions);
                santaDbContext.GroupMembers.Remove(member);
            }
        }

        var accountNotifications = await santaDbContext.AppNotifications
            .Where(notification => notification.UserId == userId)
            .ToListAsync(cancellationToken);
        var outgoingEmails = await santaDbContext.EmailOutboxMessages
            .Where(email => email.RecipientUserId == userId)
            .ToListAsync(cancellationToken);
        santaDbContext.AppNotifications.RemoveRange(accountNotifications);
        santaDbContext.EmailOutboxMessages.RemoveRange(outgoingEmails);
        santaDbContext.UserAccounts.Remove(user);
        await santaDbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task NotifyGroup(
        SantaGroup group,
        Guid deletedUserId,
        string type,
        string title,
        string message,
        CancellationToken cancellationToken)
    {
        await notificationService.AddForUsers(
            group.Members
                .Where(member => member.UserId != deletedUserId)
                .Select(member => member.UserId),
            group.Name,
            type,
            title,
            message,
            $"account-deletion:{deletedUserId}:{group.Id}:{type}",
            cancellationToken);
    }

    private Task<List<SantaGroup>> GetUserGroups(Guid userId, CancellationToken cancellationToken) =>
        santaDbContext.SantaGroups
            .AsSplitQuery()
            .Include(group => group.Members)
                .ThenInclude(member => member.Wishlist)
            .Include(group => group.Exclusions)
            .Where(group => group.OrganizerId == userId || group.Members.Any(member => member.UserId == userId))
            .ToListAsync(cancellationToken);

    private static bool IsExchangeWithinAWeek(SantaGroup group, DateTime today) =>
        group.GiftExchangeDate.Date >= today && group.GiftExchangeDate.Date < today.AddDays(7);
}
