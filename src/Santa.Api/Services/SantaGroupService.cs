using System.Security.Cryptography;
using Santa.Api.Contracts;
using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class SantaGroupService(
    SantaDbContext santaDbContext,
    ICurrentUserService currentUserService,
    SecretSantaDrawService drawService,
    INotificationClient notificationClient,
    AppNotificationService appNotificationService)
{
    public async Task<GroupAccessResponse> Create(CreateGroupRequest request, CancellationToken cancellationToken)
    {
        ValidateGroupDetails(request.Name, request.Budget, request.DrawDate, request.GiftExchangeDate);
        ValidateDisplayName(request.DisplayName);

        var organizerId = currentUserService.UserId;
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
            DisplayName = request.DisplayName.Trim()
        });

        santaDbContext.SantaGroups.Add(group);
        await santaDbContext.SaveChangesAsync(cancellationToken);
        return ToGroupAccessResponse(group);
    }

    public async Task<IReadOnlyList<GroupSummaryResponse>> List(CancellationToken cancellationToken)
    {
        var currentUserId = currentUserService.UserId;
        var today = DateTime.UtcNow.Date;

        return await santaDbContext.SantaGroups
            .Where(group => group.Members.Any(member => member.UserId == currentUserId))
            .Select(group => new GroupSummaryResponse(
                group.Id,
                group.Name,
                group.Budget,
                group.DrawDate,
                group.GiftExchangeDate,
                group.InviteCode,
                group.OrganizerId == currentUserId,
                group.DrawnAt == null ? "waiting" : group.GiftExchangeDate.Date < today ? "completed" : "drawn"))
            .ToListAsync(cancellationToken);
    }

    public async Task<GroupAccessResponse> Join(JoinGroupRequest request, CancellationToken cancellationToken)
    {
        ValidateDisplayName(request.DisplayName);
        var currentUserId = currentUserService.UserId;
        var inviteCode = request.InviteCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(inviteCode))
        {
            throw new KeyNotFoundException("Пригласительная ссылка недействительна.");
        }

        var group = await santaDbContext.SantaGroups
            .Include(santaGroup => santaGroup.Members)
            .SingleOrDefaultAsync(santaGroup => santaGroup.InviteCode == inviteCode, cancellationToken)
            ?? throw new KeyNotFoundException("Пригласительная ссылка недействительна.");

        if (group.DrawnAt is not null && group.Members.All(member => member.UserId != currentUserId))
        {
            throw new InvalidOperationException("В группу нельзя вступить после жеребьёвки.");
        }

        if (group.Members.All(member => member.UserId != currentUserId))
        {
            santaDbContext.GroupMembers.Add(new GroupMember
            {
                GroupId = group.Id,
                UserId = currentUserId,
                DisplayName = request.DisplayName.Trim()
            });
            await santaDbContext.SaveChangesAsync(cancellationToken);
        }

        return ToGroupAccessResponse(group);
    }

    public async Task<GroupDetailsResponse> Details(Guid groupId, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserService.UserId;
        var group = await santaDbContext.SantaGroups
            .AsSplitQuery()
            .Include(santaGroup => santaGroup.Members)
            .Include(santaGroup => santaGroup.Exclusions)
            .SingleOrDefaultAsync(
                santaGroup => santaGroup.Id == groupId
                    && santaGroup.Members.Any(member => member.UserId == currentUserId),
                cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        var isOrganizer = group.OrganizerId == currentUserId;
        var members = group.Members
            .Select(member => new GroupMemberResponse(
                member.Id,
                member.DisplayName,
                member.AvatarUrl,
                member.UserId == group.OrganizerId))
            .ToArray();
        var exclusions = isOrganizer
            ? group.Exclusions.Select(exclusion => new DrawExclusionResponse(
                exclusion.Id,
                group.Members.Single(member => member.Id == exclusion.GiverId).DisplayName,
                group.Members.Single(member => member.Id == exclusion.RecipientId).DisplayName)).ToArray()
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
            members,
            exclusions);
    }

    public async Task Update(Guid groupId, UpdateGroupRequest request, CancellationToken cancellationToken)
    {
        ValidateGroupDetails(request.Name, request.Budget, request.DrawDate, request.GiftExchangeDate);
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupCanBeChanged(group);

        group.Name = request.Name.Trim();
        group.Budget = request.Budget;
        group.DrawDate = request.DrawDate;
        group.GiftExchangeDate = request.GiftExchangeDate;
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Delete(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupCanBeChanged(group);

        santaDbContext.SantaGroups.Remove(group);
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Leave(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        var group = await santaDbContext.SantaGroups
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");

        if (group.OrganizerId == member.UserId)
        {
            throw new InvalidOperationException("Организатор может закрыть группу, но не выйти из неё.");
        }

        EnsureGroupCanBeChanged(group);

        var memberExclusions = await santaDbContext.DrawExclusions
            .Where(exclusion => exclusion.GroupId == groupId
                && (exclusion.GiverId == member.Id || exclusion.RecipientId == member.Id))
            .ToListAsync(cancellationToken);
        santaDbContext.DrawExclusions.RemoveRange(memberExclusions);
        santaDbContext.GroupMembers.Remove(member);
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Draw(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await santaDbContext.SantaGroups
            .AsSplitQuery()
            .Include(santaGroup => santaGroup.Members)
            .Include(santaGroup => santaGroup.Exclusions)
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");
        EnsureOrganizer(group);
        await using var transaction = await santaDbContext.Database.BeginTransactionAsync(cancellationToken);
        await santaDbContext.Entry(group).ReloadAsync(cancellationToken);
        if (group.DrawnAt is not null)
        {
            throw new InvalidOperationException("Жеребьёвка уже проведена.");
        }

        var drawAssignments = drawService.Draw(
            group.Members.Select(member => member.Id).ToArray(),
            group.Exclusions.Select(exclusion => (exclusion.GiverId, exclusion.RecipientId)));

        try
        {
            foreach (var (giverId, recipientId) in drawAssignments)
            {
                santaDbContext.DrawAssignments.Add(new DrawAssignment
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
            await santaDbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            santaDbContext.ChangeTracker.Clear();
            var drawAlreadyCompleted = await santaDbContext.SantaGroups
                .AsNoTracking()
                .AnyAsync(santaGroup => santaGroup.Id == groupId && santaGroup.DrawnAt != null, cancellationToken);

            if (drawAlreadyCompleted)
            {
                throw new InvalidOperationException("Жеребьёвка уже проведена.", exception);
            }

            throw;
        }

        // The draw is committed before notifying the separate bot service.
        await notificationClient.NotifyDrawCompleted(group.Id, cancellationToken);
    }

    public async Task<RecipientResponse> Recipient(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        var recipient = await santaDbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId && assignment.GiverId == member.Id)
            .Join(
                santaDbContext.GroupMembers,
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

    public async Task<IReadOnlyList<ChatPartnerResponse>> ChatPartners(
        Guid groupId,
        CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureDrawCompleted(groupId, cancellationToken);

        var assignments = await santaDbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId
                && (assignment.GiverId == member.Id || assignment.RecipientId == member.Id))
            .ToListAsync(cancellationToken);

        var partners = new Dictionary<Guid, string>();
        foreach (var assignment in assignments)
        {
            if (assignment.GiverId == member.Id)
            {
                partners.TryAdd(assignment.RecipientId, "Получатель");
            }
            else
            {
                partners.TryAdd(assignment.GiverId, "Мой Тайный Санта");
            }
        }

        return partners
            .Select(partner => new ChatPartnerResponse(partner.Key, partner.Value))
            .ToArray();
    }

    public async Task<IReadOnlyList<ChatMessageResponse>> GetChatMessages(
        Guid groupId,
        Guid partnerMemberId,
        CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureChatPair(groupId, member.Id, partnerMemberId, cancellationToken);

        var (memberId1, memberId2) = CanonicalPair(member.Id, partnerMemberId);
        var messages = await santaDbContext.ChatMessages
            .Where(message => message.GroupId == groupId
                && message.MemberId1 == memberId1
                && message.MemberId2 == memberId2)
            .OrderBy(message => message.SentAtUtc)
            .ToListAsync(cancellationToken);

        return messages
            .Select(message => new ChatMessageResponse(
                message.Id,
                message.SenderMemberId == member.Id,
                message.Text,
                message.SentAtUtc))
            .ToArray();
    }

    public async Task SendChatMessage(
        Guid groupId,
        Guid partnerMemberId,
        SendChatMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Text)
            || request.Text.Trim().Length > 2000)
        {
            throw new ArgumentException("Сообщение должно содержать от 1 до 2000 символов.");
        }

        var member = await GetCurrentMember(groupId, cancellationToken);
        var partner = await EnsureChatPair(groupId, member.Id, partnerMemberId, cancellationToken);
        var (memberId1, memberId2) = CanonicalPair(member.Id, partnerMemberId);

        santaDbContext.ChatMessages.Add(new ChatMessage
        {
            GroupId = groupId,
            MemberId1 = memberId1,
            MemberId2 = memberId2,
            SenderMemberId = member.Id,
            Text = request.Text.Trim(),
            SentAtUtc = DateTime.UtcNow
        });
        await santaDbContext.SaveChangesAsync(cancellationToken);
        await notificationClient.NotifyChatMessage(groupId, partner.UserId, cancellationToken);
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

        santaDbContext.WishlistItems.RemoveRange(member.Wishlist);
        member.DoNotGift = request.DoNotGift.Trim();
        var wishlistItems = request.Items.Select(wishlistItem => new WishlistItem
        {
            GroupMemberId = member.Id,
            Name = wishlistItem.Name.Trim(),
            Url = NormalizeOptionalText(wishlistItem.Url),
            Comment = NormalizeOptionalText(wishlistItem.Comment),
            Sizes = NormalizeOptionalText(wishlistItem.Sizes)
        }).ToList();

        santaDbContext.WishlistItems.AddRange(wishlistItems);
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetGiftPurchased(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureDrawCompleted(groupId, cancellationToken);
        member.GiftPurchased = true;
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetGiftReceived(Guid groupId, CancellationToken cancellationToken)
    {
        var member = await GetCurrentMember(groupId, cancellationToken);
        await EnsureDrawCompleted(groupId, cancellationToken);
        member.GiftReceived = true;
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<GiftProgressResponse> Progress(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await santaDbContext.SantaGroups
            .Include(santaGroup => santaGroup.Members)
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");
        EnsureOrganizer(group);

        return new GiftProgressResponse(
            group.Members.Count,
            group.Members.Count(member => member.GiftPurchased),
            group.Members.Count(member => member.GiftReceived));
    }

    public async Task<IReadOnlyList<RevealedPairResponse>> Reveal(Guid groupId, CancellationToken cancellationToken)
    {
        await GetCurrentMember(groupId, cancellationToken);
        var group = await santaDbContext.SantaGroups
            .SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
            ?? throw new KeyNotFoundException("Группа не найдена.");
        if (!group.PairsRevealed && DateTime.UtcNow.Date < group.GiftExchangeDate.Date)
        {
            throw new InvalidOperationException("Пары откроются в день вручения.");
        }

        return await santaDbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId)
            .Join(santaDbContext.GroupMembers,
                assignment => assignment.GiverId,
                member => member.Id,
                (assignment, giver) => new { assignment.RecipientId, Giver = giver.DisplayName })
            .Join(santaDbContext.GroupMembers,
                pair => pair.RecipientId,
                member => member.Id,
                (pair, recipient) => new RevealedPairResponse(pair.Giver, recipient.DisplayName))
            .ToListAsync(cancellationToken);
    }

    public async Task AddExclusion(Guid groupId, ExclusionRequest request, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken, includeMembers: true);
        EnsureGroupCanBeChanged(group);
        EnsureExclusionParticipants(group, request);

        var alreadyExcluded = await santaDbContext.DrawExclusions.AnyAsync(
            exclusion => exclusion.GroupId == groupId
                && exclusion.GiverId == request.GiverId
                && exclusion.RecipientId == request.RecipientId,
            cancellationToken);
        if (alreadyExcluded)
        {
            throw new InvalidOperationException("Это исключение уже добавлено.");
        }

        santaDbContext.DrawExclusions.Add(new DrawExclusion
        {
            GroupId = groupId,
            GiverId = request.GiverId,
            RecipientId = request.RecipientId
        });
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveExclusion(Guid groupId, Guid exclusionId, CancellationToken cancellationToken)
    {
        var group = await GetGroupForOrganizer(groupId, cancellationToken);
        EnsureGroupCanBeChanged(group);

        var exclusion = await santaDbContext.DrawExclusions
            .SingleOrDefaultAsync(
                drawExclusion => drawExclusion.Id == exclusionId && drawExclusion.GroupId == groupId,
                cancellationToken)
            ?? throw new KeyNotFoundException("Исключение не найдено.");

        santaDbContext.DrawExclusions.Remove(exclusion);
        await santaDbContext.SaveChangesAsync(cancellationToken);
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
        await santaDbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<SantaGroup> GetGroupForOrganizer(
        Guid groupId,
        CancellationToken cancellationToken,
        bool includeMembers = false)
    {
        IQueryable<SantaGroup> groupQuery = santaDbContext.SantaGroups;
        if (includeMembers)
        {
            groupQuery = groupQuery.Include(santaGroup => santaGroup.Members);
        }

        var group = await groupQuery.SingleOrDefaultAsync(santaGroup => santaGroup.Id == groupId, cancellationToken)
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
        IQueryable<GroupMember> members = santaDbContext.GroupMembers;
        if (includeWishlist)
        {
            members = members.Include(groupMember => groupMember.Wishlist);
        }

        return await members.SingleOrDefaultAsync(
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

    private static void EnsureGroupCanBeChanged(SantaGroup group)
    {
        if (group.DrawnAt is not null)
        {
            throw new InvalidOperationException("После жеребьёвки менять группу нельзя.");
        }
    }

    private async Task EnsureDrawCompleted(Guid groupId, CancellationToken cancellationToken)
    {
        var drawCompleted = await santaDbContext.SantaGroups
            .AnyAsync(group => group.Id == groupId && group.DrawnAt != null, cancellationToken);
        if (!drawCompleted)
        {
            throw new InvalidOperationException("Статус подарка можно отметить после жеребьёвки.");
        }
    }

    private async Task<GroupMember> EnsureChatPair(
        Guid groupId,
        Guid memberId,
        Guid partnerMemberId,
        CancellationToken cancellationToken)
    {
        await EnsureDrawCompleted(groupId, cancellationToken);
        var isAssignedPair = await santaDbContext.DrawAssignments.AnyAsync(
            assignment => assignment.GroupId == groupId
                && ((assignment.GiverId == memberId && assignment.RecipientId == partnerMemberId)
                    || (assignment.GiverId == partnerMemberId && assignment.RecipientId == memberId)),
            cancellationToken);
        if (!isAssignedPair)
        {
            throw new ForbiddenAccessException("Чат доступен только для пары жеребьёвки.");
        }

        return await santaDbContext.GroupMembers.SingleAsync(
            participant => participant.GroupId == groupId && participant.Id == partnerMemberId,
            cancellationToken);
    }

    private static (Guid MemberId1, Guid MemberId2) CanonicalPair(Guid firstMemberId, Guid secondMemberId)
    {
        var comparison = firstMemberId.CompareTo(secondMemberId);
        return comparison <= 0
            ? (firstMemberId, secondMemberId)
            : (secondMemberId, firstMemberId);
    }

    private static void EnsureExclusionParticipants(SantaGroup group, ExclusionRequest request)
    {
        var memberIds = group.Members.Select(member => member.Id).ToHashSet();
        if (request.GiverId == request.RecipientId
            || !memberIds.Contains(request.GiverId)
            || !memberIds.Contains(request.RecipientId))
        {
            throw new ArgumentException("Укажите двух разных участников этой группы.");
        }
    }

    private static void ValidateGroupDetails(string name, decimal budget, DateTime drawDate, DateTime giftExchangeDate)
    {
        if (string.IsNullOrWhiteSpace(name)
            || name.Trim().Length > 100
            || budget is < 0 or > 99_999_999.99m
            || drawDate.Date < DateTime.UtcNow.Date
            || giftExchangeDate.Date < drawDate.Date)
        {
            throw new ArgumentException("Проверьте название, бюджет и даты группы.");
        }
    }

    private static void ValidateDisplayName(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 80)
        {
            throw new ArgumentException("Укажите имя длиной не более 80 символов.");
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

    private static bool IsInvalidWishlistItem(WishlistItemRequest? wishlistItem)
    {
        if (wishlistItem is null
            || string.IsNullOrWhiteSpace(wishlistItem.Name)
            || wishlistItem.Name.Trim().Length > 140
            || wishlistItem.Comment?.Length > 300
            || wishlistItem.Sizes?.Length > 100)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(wishlistItem.Url)
            && (!Uri.TryCreate(wishlistItem.Url, UriKind.Absolute, out var wishlistUrl)
                || (wishlistUrl.Scheme != Uri.UriSchemeHttp && wishlistUrl.Scheme != Uri.UriSchemeHttps)
                || wishlistItem.Url.Length > 2_048);
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static GroupAccessResponse ToGroupAccessResponse(SantaGroup group) =>
        new(group.Id, group.Name, group.InviteCode, group.Budget, group.DrawDate, group.GiftExchangeDate);

    private static WishlistItemResponse ToWishlistItemResponse(WishlistItem wishlistItem) =>
        new(wishlistItem.Name, wishlistItem.Url, wishlistItem.Comment, wishlistItem.Sizes);
}
