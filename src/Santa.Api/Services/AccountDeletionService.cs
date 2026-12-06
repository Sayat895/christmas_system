namespace Santa.Api.Services;

public sealed class AccountDeletionService(
    SantaDbContext dbContext,
    ICurrentUserService currentUserService,
    AppNotificationService notificationService)
{
    public async Task<AccountDeletionImpactResponse> GetImpact(CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var groups = await LoadUserGroups(userId, cancellationToken);
        var activeUserIds = await LoadActiveUserIds(cancellationToken);
        var todayUtc = DateTime.UtcNow.Date;

        var groupImpacts = groups.Select(group =>
        {
            var isOrganizer = group.OrganizerId == userId;
            var successors = isOrganizer
                ? GetEligibleSuccessors(group, userId, activeUserIds)
                : [];
            var willBePreserved = isOrganizer && successors.Length > 0 && IsExchangeWithinAWeek(group, todayUtc);

            return new AccountDeletionGroupResponse(
                group.Id,
                group.Name,
                group.GiftExchangeDate,
                willBePreserved,
                isOrganizer,
                willBePreserved ? successors : []);
        }).ToArray();

        return new AccountDeletionImpactResponse(groupImpacts);
    }

    public async Task Delete(AccountDeletionRequest request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        var groups = await LoadUserGroups(userId, cancellationToken);
        var activeUserIds = await LoadActiveUserIds(cancellationToken);
        var todayUtc = DateTime.UtcNow.Date;

        var groupsToPreserve = groups
            .Where(group => ShouldPreserveOrganizerGroup(group, userId, activeUserIds, todayUtc))
            .ToArray();
        var validatedTransfers = ValidateOrganizerTransfers(groupsToPreserve, request.OrganizerTransfers ?? [], userId, activeUserIds);
        var preservedGroupIds = groupsToPreserve.Select(group => group.Id).ToHashSet();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        foreach (var group in groups)
        {
            if (group.OrganizerId == userId && !preservedGroupIds.Contains(group.Id))
            {
                await CloseOrganizerGroup(group, userId, cancellationToken);
                continue;
            }

            await DetachUserFromRemainingGroup(group, userId, validatedTransfers, cancellationToken);
        }

        await RemoveAccountArtifacts(account, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Dictionary<Guid, GroupMember> ValidateOrganizerTransfers(
        IReadOnlyList<SantaGroup> groupsToPreserve,
        IReadOnlyList<OrganizerTransferRequest> selections,
        Guid deletingUserId,
        IReadOnlySet<Guid> activeUserIds)
    {
        if (selections.Select(transfer => transfer.GroupId).Distinct().Count() != selections.Count)
        {
            throw new ArgumentException("Для каждой группы укажите только одного нового организатора.");
        }

        var requestedGroupIds = selections.Select(transfer => transfer.GroupId).ToHashSet();
        if (!requestedGroupIds.SetEquals(groupsToPreserve.Select(group => group.Id)))
        {
            throw new ArgumentException("Перед удалением выберите нового организатора для каждой сохраняемой группы.");
        }

        var transfersByGroupId = new Dictionary<Guid, GroupMember>(groupsToPreserve.Count);
        foreach (var group in groupsToPreserve)
        {
            var selection = selections.Single(transfer => transfer.GroupId == group.Id);
            var successor = group.Members.SingleOrDefault(member =>
                member.UserId == selection.NewOrganizerUserId
                && member.UserId != deletingUserId
                && activeUserIds.Contains(member.UserId))
                ?? throw new ArgumentException($"Выберите действующего участника группы «{group.Name}».");

            transfersByGroupId.Add(group.Id, successor);
        }

        return transfersByGroupId;
    }

    private async Task CloseOrganizerGroup(SantaGroup group, Guid deletedUserId, CancellationToken cancellationToken)
    {
        await NotifyRemainingMembers(
            group,
            deletedUserId,
            "group-closed",
            "Группа закрыта",
            "Организатор удалил аккаунт. Группа закрыта.",
            cancellationToken);

        var assignments = await dbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == group.Id)
            .ToListAsync(cancellationToken);

        dbContext.DrawAssignments.RemoveRange(assignments);
        dbContext.SantaGroups.Remove(group);
    }

    private async Task DetachUserFromRemainingGroup(
        SantaGroup group,
        Guid deletedUserId,
        IReadOnlyDictionary<Guid, GroupMember> organizerTransfers,
        CancellationToken cancellationToken)
    {
        if (group.OrganizerId == deletedUserId)
        {
            var successor = organizerTransfers[group.Id];
            group.OrganizerId = successor.UserId;
            await NotifyRemainingMembers(
                group,
                deletedUserId,
                "organizer-changed",
                "Сменился организатор",
                $"Прежний организатор удалил аккаунт. Теперь группу организует {successor.DisplayName}.",
                cancellationToken);
        }
        else
        {
            await NotifyRemainingMembers(
                group,
                deletedUserId,
                "member-left",
                "Изменился состав группы",
                "Один из участников удалил аккаунт. Группа осталась доступна остальным участникам.",
                cancellationToken);
        }

        var member = group.Members.SingleOrDefault(item => item.UserId == deletedUserId);
        if (member is null)
        {
            return;
        }

        if (group.DrawnAt is not null)
        {
            // После жеребьёвки участник обезличивается, чтобы не ломать цепочку пар и общий прогресс подарков.
            await AnonymizeDrawnMember(group.Id, member, cancellationToken);
        }
        else
        {
            var memberExclusions = group.Exclusions
                .Where(exclusion => exclusion.GiverId == member.Id || exclusion.RecipientId == member.Id)
                .ToArray();
            dbContext.DrawExclusions.RemoveRange(memberExclusions);
            dbContext.GroupMembers.Remove(member);
        }
    }

    private async Task AnonymizeDrawnMember(Guid groupId, GroupMember member, CancellationToken cancellationToken)
    {
        var assignmentIds = await dbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId
                && (assignment.GiverId == member.Id || assignment.RecipientId == member.Id))
            .Select(assignment => assignment.Id)
            .ToListAsync(cancellationToken);

        var chatMessages = await dbContext.AnonymousChatMessages
            .Where(message => assignmentIds.Contains(message.DrawAssignmentId))
            .ToListAsync(cancellationToken);

        dbContext.AnonymousChatMessages.RemoveRange(chatMessages);
        member.UserId = Guid.NewGuid();
        member.DisplayName = "Удалённый участник";
        member.AvatarUrl = null;
        member.DoNotGift = "";
        member.Wishlist.Clear();
    }

    private async Task RemoveAccountArtifacts(UserAccount account, CancellationToken cancellationToken)
    {
        var notifications = await dbContext.AppNotifications
            .Where(notification => notification.UserId == account.Id)
            .ToListAsync(cancellationToken);
        var queuedEmails = await dbContext.EmailOutboxMessages
            .Where(email => email.RecipientUserId == account.Id)
            .ToListAsync(cancellationToken);
        var telegramCodes = await dbContext.TelegramLinkCodes
            .Where(code => code.UserId == account.Id)
            .ToListAsync(cancellationToken);

        dbContext.AppNotifications.RemoveRange(notifications);
        dbContext.EmailOutboxMessages.RemoveRange(queuedEmails);
        dbContext.TelegramLinkCodes.RemoveRange(telegramCodes);
        dbContext.UserAccounts.Remove(account);
    }

    private Task NotifyRemainingMembers(
        SantaGroup group,
        Guid deletedUserId,
        string type,
        string title,
        string message,
        CancellationToken cancellationToken) =>
        notificationService.AddForUsers(
            group.Members.Where(member => member.UserId != deletedUserId).Select(member => member.UserId),
            group.Name,
            type,
            title,
            message,
            $"account-deletion:{deletedUserId}:{group.Id}:{type}",
            cancellationToken);

    private Task<List<SantaGroup>> LoadUserGroups(Guid userId, CancellationToken cancellationToken) =>
        dbContext.SantaGroups
            .AsSplitQuery()
            .Include(group => group.Members)
                .ThenInclude(member => member.Wishlist)
            .Include(group => group.Exclusions)
            .Where(group => group.OrganizerId == userId || group.Members.Any(member => member.UserId == userId))
            .ToListAsync(cancellationToken);

    private async Task<HashSet<Guid>> LoadActiveUserIds(CancellationToken cancellationToken)
    {
        var ids = await dbContext.UserAccounts
            .AsNoTracking()
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    private static OrganizerCandidateResponse[] GetEligibleSuccessors(
        SantaGroup group,
        Guid organizerUserId,
        IReadOnlySet<Guid> activeUserIds) =>
        group.Members
            .Where(member => member.UserId != organizerUserId && activeUserIds.Contains(member.UserId))
            .Select(member => new OrganizerCandidateResponse(member.UserId, member.DisplayName))
            .OrderBy(candidate => candidate.DisplayName)
            .ToArray();

    private static bool ShouldPreserveOrganizerGroup(
        SantaGroup group,
        Guid organizerUserId,
        IReadOnlySet<Guid> activeUserIds,
        DateTime todayUtc) =>
        group.OrganizerId == organizerUserId
        && IsExchangeWithinAWeek(group, todayUtc)
        && group.Members.Any(member => member.UserId != organizerUserId && activeUserIds.Contains(member.UserId));

    private static bool IsExchangeWithinAWeek(SantaGroup group, DateTime todayUtc) =>
        group.GiftExchangeDate.Date >= todayUtc && group.GiftExchangeDate.Date < todayUtc.AddDays(7);
}
