using System.Security.Cryptography;

namespace Santa.Api.Services;

public sealed class SantaGroupService(
    SantaDbContext dbContext,
    ICurrentUserService currentUserService,
    SecretSantaDrawService drawService,
    INotificationClient notificationClient,
    AppNotificationService appNotificationService)
{
    public async Task<GroupAccessResponse> Create(CreateGroupRequest request, CancellationToken cancellationToken)
    {
        var todayUtc = DateTime.UtcNow.Date;
        ValidateGroupScheduleAndBudget(request.Name, request.Budget, request.DrawDate, request.GiftExchangeDate, todayUtc);

        var organizerId = currentUserService.UserId;
        var (displayName, avatarUrl) = await ResolveParticipantIdentity(organizerId, request.DisplayName, cancellationToken);

        var group = new SantaGroup
        {
            Name = request.Name.Trim(),
            Budget = request.Budget,
            DrawDate = request.DrawDate,
            GiftExchangeDate = request.GiftExchangeDate,
            OrganizerId = organizerId,
            InviteCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(8))
        };
        group.Members.Add(new GroupMember
        {
            UserId = organizerId,
            DisplayName = displayName,
            AvatarUrl = avatarUrl
        });

        dbContext.SantaGroups.Add(group);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToGroupAccessResponse(group);
    }

    public async Task<IReadOnlyList<GroupSummaryResponse>> List(CancellationToken cancellationToken)
    {
        var currentUserId = currentUserService.UserId;
        var todayUtc = DateTime.UtcNow.Date;

        return await dbContext.SantaGroups
            .Where(group => group.Members.Any(member => member.UserId == currentUserId))
            .Select(group => new GroupSummaryResponse(
                group.Id,
                group.Name,
                group.Budget,
                group.DrawDate,
                group.GiftExchangeDate,
                group.InviteCode,
                group.OrganizerId == currentUserId,
                group.DrawnAt == null
                    ? "waiting"
                    : group.GiftExchangeDate.Date < todayUtc
                        ? "completed"
                        : "drawn"))
            .ToListAsync(cancellationToken);
    }

    public async Task<GroupAccessResponse> Join(JoinGroupRequest request, CancellationToken cancellationToken)
    {
        var inviteCode = ParseInviteCode(request.InviteCode);
        if (string.IsNullOrEmpty(inviteCode))
        {
            throw new KeyNotFoundException("Пригласительная ссылка недействительна.");
        }

        var currentUserId = currentUserService.UserId;
        var (displayName, avatarUrl) = await ResolveParticipantIdentity(currentUserId, request.DisplayName, cancellationToken);

        var group = await dbContext.SantaGroups
            .Include(santaGroup => santaGroup.Members)
            .SingleOrDefaultAsync(santaGroup => santaGroup.InviteCode == inviteCode, cancellationToken)
            ?? throw new KeyNotFoundException("Пригласительная ссылка недействительна.");

        var isAlreadyMember = group.Members.Any(member => member.UserId == currentUserId);
        if (group.DrawnAt is not null && !isAlreadyMember)
        {
            throw new InvalidOperationException("В группу нельзя вступить после жеребьёвки.");
        }

        if (!isAlreadyMember)
        {
            dbContext.GroupMembers.Add(new GroupMember
            {
                GroupId = group.Id,
                UserId = currentUserId,
                DisplayName = displayName,
                AvatarUrl = avatarUrl
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return ToGroupAccessResponse(group);
    }

    public async Task<GroupDetailsResponse> Details(Guid groupId, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserService.UserId;
        var group = await dbContext.SantaGroups
            .AsSplitQuery()
            .Include(santaGroup => santaGroup.Members)
            .Include(santaGroup => santaGroup.Exclusions)
            .SingleOrDefaultAsync(
                santaGroup => santaGroup.Id == groupId
                    && santaGroup.Members.Any(member => member.UserId == currentUserId),
                cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        var currentMember = group.Members.Single(member => member.UserId == currentUserId);
        var isOrganizer = group.OrganizerId == currentUserId;
        var memberNamesById = group.Members.ToDictionary(member => member.Id, member => member.DisplayName);

        var members = group.Members
            .Select(member => new GroupMemberResponse(
                member.Id,
                member.DisplayName,
                member.AvatarUrl,
                member.UserId == group.OrganizerId))
            .ToArray();

        var exclusions = isOrganizer
            ? group.Exclusions
                .Where(exclusion => memberNamesById.ContainsKey(exclusion.GiverId) && memberNamesById.ContainsKey(exclusion.RecipientId))
                .Select(exclusion => new DrawExclusionResponse(
                    exclusion.Id,
                    memberNamesById[exclusion.GiverId],
                    memberNamesById[exclusion.RecipientId]))
                .ToArray()
            : [];

        return new GroupDetailsResponse(
            group.Id,
            group.Name,
            group.Budget,
            group.DrawDate,
            group.GiftExchangeDate,
            group.InviteCode,
            group.PairsRevealed,
            isOrganizer,
            currentMember.GiftPurchased,
            currentMember.GiftReceived,
            members,
            exclusions);
    }

    public async Task Update(Guid groupId, UpdateGroupRequest request, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupNotDrawn(group);

        var minimumDrawDate = group.DrawDate.Date < DateTime.UtcNow.Date
            ? group.DrawDate.Date
            : DateTime.UtcNow.Date;
        ValidateGroupScheduleAndBudget(request.Name, request.Budget, request.DrawDate, request.GiftExchangeDate, minimumDrawDate);

        group.Name = request.Name.Trim();
        group.Budget = request.Budget;
        group.DrawDate = request.DrawDate;
        group.GiftExchangeDate = request.GiftExchangeDate;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Delete(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupNotDrawn(group);

        dbContext.SantaGroups.Remove(group);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Leave(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        var group = await dbContext.SantaGroups
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        if (group.OrganizerId == member.UserId)
        {
            throw new InvalidOperationException("Организатор может закрыть группу, но не выйти из неё.");
        }

        EnsureGroupNotDrawn(group);

        var memberExclusions = await dbContext.DrawExclusions
            .Where(exclusion => exclusion.GroupId == groupId
                && (exclusion.GiverId == member.Id || exclusion.RecipientId == member.Id))
            .ToListAsync(cancellationToken);

        dbContext.DrawExclusions.RemoveRange(memberExclusions);
        dbContext.GroupMembers.Remove(member);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Draw(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await LoadGroupWithDrawGraph(groupId, cancellationToken);
        EnsureOrganizer(group);

        var wasDrawn = await ExecuteDrawTransaction(group, throwIfAlreadyDrawn: true, cancellationToken);
        if (wasDrawn)
        {
            await notificationClient.NotifyDrawCompleted(group.Id, cancellationToken);
        }
    }

    public async Task<bool> TryDrawScheduledGroup(SantaGroup group, CancellationToken cancellationToken)
    {
        var wasDrawn = await ExecuteDrawTransaction(group, throwIfAlreadyDrawn: false, cancellationToken);
        if (wasDrawn)
        {
            await notificationClient.NotifyDrawCompleted(group.Id, cancellationToken);
        }

        return wasDrawn;
    }

    public async Task<RecipientResponse> Recipient(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        var recipient = await dbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId && assignment.GiverId == member.Id)
            .Join(
                dbContext.GroupMembers,
                assignment => assignment.RecipientId,
                groupMember => groupMember.Id,
                (_, groupMember) => groupMember)
            .Include(groupMember => groupMember.Wishlist)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Жеребьёвка ещё не проведена.");

        return new RecipientResponse(
            recipient.DisplayName,
            recipient.AvatarUrl,
            recipient.DoNotGift,
            recipient.Wishlist.Select(ToWishlistItemResponse).ToArray());
    }

    public async Task<WishlistResponse> GetWishlist(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken, includeWishlist: true);
        return new WishlistResponse(member.DoNotGift, member.Wishlist.Select(ToWishlistItemResponse).ToArray());
    }

    public async Task SaveWishlist(Guid groupId, WishlistRequest request, CancellationToken cancellationToken)
    {
        ValidateWishlist(request);
        var member = await GetCurrentMember(groupId, cancellationToken, includeWishlist: true);

        dbContext.WishlistItems.RemoveRange(member.Wishlist);
        member.DoNotGift = request.DoNotGift.Trim();

        var items = request.Items.Select(item => new WishlistItem
        {
            GroupMemberId = member.Id,
            Name = item.Name.Trim(),
            Url = NormalizeOptionalText(item.Url),
            Comment = NormalizeOptionalText(item.Comment),
            Sizes = NormalizeOptionalText(item.Sizes)
        });

        dbContext.WishlistItems.AddRange(items);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetGiftPurchased(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureGroupDrawn(groupId, cancellationToken);
        member.GiftPurchased = true;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetGiftReceived(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureGroupDrawn(groupId, cancellationToken);
        member.GiftReceived = true;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<GiftProgressResponse> Progress(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken, includeMembers: true);

        return new GiftProgressResponse(
            group.Members.Count,
            group.Members.Count(member => member.GiftPurchased),
            group.Members.Count(member => member.GiftReceived));
    }

    public async Task<IReadOnlyList<RevealedPairResponse>> Reveal(Guid groupId, CancellationToken cancellationToken)
    {
        await GetCurrentMember(groupId, cancellationToken);
        var group = await dbContext.SantaGroups
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        if (group.DrawnAt is null)
        {
            throw new InvalidOperationException("Жеребьёвка ещё не проведена.");
        }

        if (!group.PairsRevealed)
        {
            var message = DateTime.UtcNow.Date < group.GiftExchangeDate.Date
                ? "Пары откроются в день вручения."
                : "Организатор ещё не открыл список пар.";
            throw new InvalidOperationException(message);
        }

        return await dbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId)
            .Join(
                dbContext.GroupMembers,
                assignment => assignment.GiverId,
                member => member.Id,
                (assignment, giver) => new { assignment.RecipientId, Giver = giver.DisplayName })
            .Join(
                dbContext.GroupMembers,
                pair => pair.RecipientId,
                member => member.Id,
                (pair, recipient) => new RevealedPairResponse(pair.Giver, recipient.DisplayName))
            .ToListAsync(cancellationToken);
    }

    public async Task SetRevealed(Guid groupId, bool revealed, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        if (revealed && group.DrawnAt is null)
        {
            throw new InvalidOperationException("Сначала проведите жеребьёвку.");
        }

        if (revealed && DateTime.UtcNow.Date < group.GiftExchangeDate.Date)
        {
            throw new InvalidOperationException("Пары можно раскрыть только в день вручения.");
        }

        group.PairsRevealed = revealed;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task AddExclusion(Guid groupId, ExclusionRequest request, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken, includeMembers: true);
        EnsureGroupNotDrawn(group);
        EnsureValidExclusionPair(group, request);

        var alreadyExists = await dbContext.DrawExclusions.AnyAsync(
            exclusion => exclusion.GroupId == groupId
                && exclusion.GiverId == request.GiverId
                && exclusion.RecipientId == request.RecipientId,
            cancellationToken);
        if (alreadyExists)
        {
            throw new InvalidOperationException("Это исключение уже добавлено.");
        }

        dbContext.DrawExclusions.Add(new DrawExclusion
        {
            GroupId = groupId,
            GiverId = request.GiverId,
            RecipientId = request.RecipientId
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveExclusion(Guid groupId, Guid exclusionId, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupNotDrawn(group);

        var exclusion = await dbContext.DrawExclusions
            .SingleOrDefaultAsync(
                drawExclusion => drawExclusion.Id == exclusionId && drawExclusion.GroupId == groupId,
                cancellationToken)
            ?? throw new KeyNotFoundException("Исключение не найдено.");

        dbContext.DrawExclusions.Remove(exclusion);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // Общая транзакция защищает от гонки между ручным запуском организатора и фоновым планировщиком.
    private async Task<bool> ExecuteDrawTransaction(
        SantaGroup group,
        bool throwIfAlreadyDrawn,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Entry(group).ReloadAsync(cancellationToken);
        if (group.DrawnAt is not null)
        {
            if (throwIfAlreadyDrawn)
            {
                throw new InvalidOperationException("Жеребьёвка уже проведена.");
            }

            return false;
        }

        var assignments = drawService.Draw(
            group.Members.Select(member => member.Id).ToArray(),
            group.Exclusions.Select(exclusion => (exclusion.GiverId, exclusion.RecipientId)));

        try
        {
            foreach (var (giverId, recipientId) in assignments)
            {
                dbContext.DrawAssignments.Add(new DrawAssignment
                {
                    GroupId = group.Id,
                    GiverId = giverId,
                    RecipientId = recipientId
                });
            }

            group.DrawnAt = DateTime.UtcNow;
            await appNotificationService.AddForGroupMembers(
                group,
                "draw-completed",
                "Жеребьёвка проведена",
                $"Жеребьёвка в группе «{group.Name}» завершена. Откройте группу, чтобы узнать своего получателя.",
                $"draw-completed:{group.Id}",
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();

            var drawnByConcurrentWorker = await dbContext.SantaGroups
                .AsNoTracking()
                .AnyAsync(santaGroup => santaGroup.Id == group.Id && santaGroup.DrawnAt != null, cancellationToken);
            if (drawnByConcurrentWorker)
            {
                if (throwIfAlreadyDrawn)
                {
                    throw new InvalidOperationException("Жеребьёвка уже проведена.", exception);
                }

                return false;
            }

            throw;
        }
    }

    private async Task<(string DisplayName, string? AvatarUrl)> ResolveParticipantIdentity(
        Guid userId,
        string? requestedDisplayName,
        CancellationToken cancellationToken)
    {
        var account = await dbContext.UserAccounts
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.DisplayName, user.AvatarUrl })
            .SingleOrDefaultAsync(cancellationToken);

        var candidateName = string.IsNullOrWhiteSpace(requestedDisplayName)
            ? account?.DisplayName
            : requestedDisplayName;

        if (string.IsNullOrWhiteSpace(candidateName) || candidateName.Trim().Length is < 2 or > 80)
        {
            throw new ArgumentException("Укажите имя длиной от 2 до 80 символов.");
        }

        return (candidateName.Trim(), account?.AvatarUrl);
    }

    public static string ParseInviteCode(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return "";
        }

        var trimmed = rawInput.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            var query = uri.Query.TrimStart('?');
            foreach (var segment in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = segment.Split('=', 2);
                if (parts.Length == 2 && string.Equals(parts[0], "invite", StringComparison.OrdinalIgnoreCase))
                {
                    return Uri.UnescapeDataString(parts[1]).Trim().ToUpperInvariant();
                }
            }
        }

        return trimmed.ToUpperInvariant();
    }

    private async Task<SantaGroup> LoadGroupWithDrawGraph(Guid groupId, CancellationToken cancellationToken) =>
        await dbContext.SantaGroups
            .AsSplitQuery()
            .Include(santaGroup => santaGroup.Members)
            .Include(santaGroup => santaGroup.Exclusions)
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
        ?? throw new KeyNotFoundException("Группа не найдена.");

    private async Task<SantaGroup> GetGroupForOrganizer(
        Guid groupId,
        CancellationToken cancellationToken,
        bool includeMembers = false)
    {
        IQueryable<SantaGroup> query = dbContext.SantaGroups;
        if (includeMembers)
        {
            query = query.Include(santaGroup => santaGroup.Members);
        }

        var group = await query.SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        EnsureOrganizer(group);
        return group;
    }

    private async Task<GroupMember> GetCurrentMember(
        Guid groupId,
        CancellationToken cancellationToken,
        bool includeWishlist = false)
    {
        var userId = currentUserService.UserId;
        IQueryable<GroupMember> query = dbContext.GroupMembers;
        if (includeWishlist)
        {
            query = query.Include(groupMember => groupMember.Wishlist);
        }

        return await query.SingleOrDefaultAsync(
                groupMember => groupMember.GroupId == groupId && groupMember.UserId == userId,
                cancellationToken)
            ?? throw new ForbiddenAccessException("Вы не состоите в этой группе.");
    }

    private void EnsureOrganizer(SantaGroup group)
    {
        if (group.OrganizerId != currentUserService.UserId)
        {
            throw new ForbiddenAccessException("Действие доступно только организатору группы.");
        }
    }

    private static void EnsureGroupNotDrawn(SantaGroup group)
    {
        if (group.DrawnAt is not null)
        {
            throw new InvalidOperationException("После жеребьёвки менять группу нельзя.");
        }
    }

    private async Task EnsureGroupDrawn(Guid groupId, CancellationToken cancellationToken)
    {
        var isDrawn = await dbContext.SantaGroups
            .AnyAsync(group => group.Id == groupId && group.DrawnAt != null, cancellationToken);
        if (!isDrawn)
        {
            throw new InvalidOperationException("Статус подарка можно отметить после жеребьёвки.");
        }
    }

    private static void EnsureValidExclusionPair(SantaGroup group, ExclusionRequest request)
    {
        var memberIds = group.Members.Select(member => member.Id).ToHashSet();
        if (request.GiverId == request.RecipientId
            || !memberIds.Contains(request.GiverId)
            || !memberIds.Contains(request.RecipientId))
        {
            throw new ArgumentException("Укажите двух разных участников этой группы.");
        }
    }

    private static void ValidateGroupScheduleAndBudget(
        string name,
        decimal budget,
        DateTime drawDate,
        DateTime giftExchangeDate,
        DateTime minimumDrawDate)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            throw new ArgumentException("Укажите название группы длиной до 100 символов.");
        }

        if (budget is < 0 or > 99_999_999.99m)
        {
            throw new ArgumentException("Укажите корректный бюджет подарка.");
        }

        if (drawDate.Date < minimumDrawDate)
        {
            throw new ArgumentException("Дата жеребьёвки не может быть в прошлом.");
        }

        if (giftExchangeDate.Date < drawDate.Date)
        {
            throw new ArgumentException("Дата вручения не может быть раньше даты жеребьёвки.");
        }
    }

    private static void ValidateWishlist(WishlistRequest request)
    {
        if (request is null
            || request.DoNotGift is null
            || request.DoNotGift.Length > 1_000
            || request.Items is null
            || request.Items.Any(IsInvalidWishlistItem))
        {
            throw new ArgumentException("Проверьте список пожеланий и поле «Что точно не дарить».");
        }
    }

    private static bool IsInvalidWishlistItem(WishlistItemRequest? item)
    {
        if (item is null
            || string.IsNullOrWhiteSpace(item.Name)
            || item.Name.Trim().Length > 140
            || item.Comment?.Length > 300
            || item.Sizes?.Length > 100)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(item.Url) && !IsValidHttpUrl(item.Url);
    }

    private static bool IsValidHttpUrl(string url) =>
        url.Length <= 2_048
        && Uri.TryCreate(url, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static GroupAccessResponse ToGroupAccessResponse(SantaGroup group) =>
        new(group.Id, group.Name, group.InviteCode, group.Budget, group.DrawDate, group.GiftExchangeDate);

    private static WishlistItemResponse ToWishlistItemResponse(WishlistItem item) =>
        new(item.Name, item.Url, item.Comment, item.Sizes);
}
