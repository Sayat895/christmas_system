namespace Santa.Api.Services;

public sealed class AnonymousChatService(
    SantaDbContext dbContext,
    ICurrentUserService currentUserService,
    AppNotificationService appNotificationService,
    INotificationClient notificationClient)
{
    private const int MaxMessageLength = 2_000;
    private const int MessageHistoryLimit = 200;

    public async Task<IReadOnlyList<ChatConversationResponse>> Conversations(
        Guid groupId,
        CancellationToken cancellationToken)
    {
        var currentMember = await GetCurrentMember(groupId, cancellationToken);
        var assignments = await dbContext.DrawAssignments
            .AsNoTracking()
            .Where(assignment => assignment.GroupId == groupId
                && (assignment.GiverId == currentMember.Id || assignment.RecipientId == currentMember.Id))
            .ToListAsync(cancellationToken);

        if (assignments.Count == 0)
        {
            throw new InvalidOperationException("Чат откроется после жеребьёвки.");
        }

        var membersById = await LoadConversationMembers(assignments, cancellationToken);
        var activeUserIds = await LoadActiveUserIds(membersById.Values, cancellationToken);

        var activeAssignments = assignments
            .Where(assignment => IsBothParticipantsActive(assignment, membersById, activeUserIds))
            .ToArray();
        var latestMessagesByAssignment = await LoadLatestMessages(activeAssignments, cancellationToken);

        return activeAssignments
            .Select(assignment => BuildConversationSummary(assignment, currentMember.Id, membersById, latestMessagesByAssignment))
            .OrderByDescending(conversation => conversation.LastMessageAtUtc)
            .ToArray();
    }

    public async Task<IReadOnlyList<AnonymousChatMessageResponse>> Messages(
        Guid groupId,
        Guid assignmentId,
        CancellationToken cancellationToken)
    {
        var thread = await ResolveAuthorizedThread(groupId, assignmentId, cancellationToken);
        var recentMessages = await dbContext.AnonymousChatMessages
            .AsNoTracking()
            .Where(message => message.DrawAssignmentId == assignmentId)
            .OrderByDescending(message => message.CreatedAtUtc)
            .Take(MessageHistoryLimit)
            .ToListAsync(cancellationToken);

        return recentMessages
            .OrderBy(message => message.CreatedAtUtc)
            .Select(message => new AnonymousChatMessageResponse(
                message.Id,
                message.SenderMemberId == thread.CurrentMember.Id,
                message.Text,
                message.CreatedAtUtc))
            .ToArray();
    }

    public async Task<AnonymousChatMessageResponse> Send(
        Guid groupId,
        Guid assignmentId,
        SendAnonymousMessageRequest request,
        CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxMessageLength)
        {
            throw new ArgumentException("Сообщение должно содержать от 1 до 2000 символов.");
        }

        var thread = await ResolveAuthorizedThread(groupId, assignmentId, cancellationToken);
        var counterpartIsActive = await dbContext.UserAccounts
            .AnyAsync(account => account.Id == thread.Counterpart.UserId, cancellationToken);
        if (!counterpartIsActive)
        {
            throw new InvalidOperationException("Собеседник удалил аккаунт, поэтому чат недоступен.");
        }

        var message = new AnonymousChatMessage
        {
            DrawAssignmentId = assignmentId,
            SenderMemberId = thread.CurrentMember.Id,
            Text = text
        };
        dbContext.AnonymousChatMessages.Add(message);

        // Текст сообщения не включается в уведомление, чтобы не раскрывать контекст вне защищённого чата.
        await appNotificationService.AddForUsers(
            [thread.Counterpart.UserId],
            thread.GroupName,
            "anonymous-chat",
            "Новое сообщение",
            $"Вам пришло анонимное сообщение в группе «{thread.GroupName}».",
            $"anonymous-chat:{message.Id}",
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        await notificationClient.NotifyChatMessage(groupId, thread.Counterpart.UserId, cancellationToken);
        return new AnonymousChatMessageResponse(message.Id, true, message.Text, message.CreatedAtUtc);
    }

    private async Task<Dictionary<Guid, GroupMember>> LoadConversationMembers(
        IReadOnlyCollection<DrawAssignment> assignments,
        CancellationToken cancellationToken)
    {
        var memberIds = assignments
            .SelectMany(assignment => new[] { assignment.GiverId, assignment.RecipientId })
            .Distinct()
            .ToArray();

        return await dbContext.GroupMembers
            .AsNoTracking()
            .Where(member => memberIds.Contains(member.Id))
            .ToDictionaryAsync(member => member.Id, cancellationToken);
    }

    private async Task<HashSet<Guid>> LoadActiveUserIds(
        IEnumerable<GroupMember> members,
        CancellationToken cancellationToken)
    {
        var candidateUserIds = members.Select(member => member.UserId).Distinct().ToArray();
        var existingIds = await dbContext.UserAccounts
            .AsNoTracking()
            .Where(account => candidateUserIds.Contains(account.Id))
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);

        return existingIds.ToHashSet();
    }

    private async Task<Dictionary<Guid, AnonymousChatMessage>> LoadLatestMessages(
        IReadOnlyCollection<DrawAssignment> assignments,
        CancellationToken cancellationToken)
    {
        var latestByAssignment = new Dictionary<Guid, AnonymousChatMessage>(assignments.Count);
        foreach (var assignment in assignments)
        {
            var latestMessage = await dbContext.AnonymousChatMessages
                .AsNoTracking()
                .Where(message => message.DrawAssignmentId == assignment.Id)
                .OrderByDescending(message => message.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);
            if (latestMessage is not null)
            {
                latestByAssignment.Add(assignment.Id, latestMessage);
            }
        }

        return latestByAssignment;
    }

    private static bool IsBothParticipantsActive(
        DrawAssignment assignment,
        IReadOnlyDictionary<Guid, GroupMember> membersById,
        IReadOnlySet<Guid> activeUserIds) =>
        membersById.TryGetValue(assignment.GiverId, out var giver)
        && membersById.TryGetValue(assignment.RecipientId, out var recipient)
        && activeUserIds.Contains(giver.UserId)
        && activeUserIds.Contains(recipient.UserId);

    private static ChatConversationResponse BuildConversationSummary(
        DrawAssignment assignment,
        Guid currentMemberId,
        IReadOnlyDictionary<Guid, GroupMember> membersById,
        IReadOnlyDictionary<Guid, AnonymousChatMessage> latestMessagesByAssignment)
    {
        var isGiver = assignment.GiverId == currentMemberId;
        var counterpart = membersById[isGiver ? assignment.RecipientId : assignment.GiverId];
        latestMessagesByAssignment.TryGetValue(assignment.Id, out var latestMessage);

        return new ChatConversationResponse(
            assignment.Id,
            isGiver ? $"Мой получатель: {counterpart.DisplayName}" : "Мой Тайный Санта",
            isGiver ? counterpart.AvatarUrl : null,
            latestMessage?.Text,
            latestMessage?.CreatedAtUtc,
            isGiver);
    }

    private async Task<AuthorizedChatThread> ResolveAuthorizedThread(
        Guid groupId,
        Guid assignmentId,
        CancellationToken cancellationToken)
    {
        var currentMember = await GetCurrentMember(groupId, cancellationToken);
        var assignment = await dbContext.DrawAssignments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == assignmentId
                    && item.GroupId == groupId
                    && (item.GiverId == currentMember.Id || item.RecipientId == currentMember.Id),
                cancellationToken)
            ?? throw new ForbiddenAccessException("У вас нет доступа к этой переписке.");

        var counterpartId = assignment.GiverId == currentMember.Id ? assignment.RecipientId : assignment.GiverId;
        var counterpart = await dbContext.GroupMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(member => member.Id == counterpartId && member.GroupId == groupId, cancellationToken)
            ?? throw new InvalidOperationException("Участник переписки недоступен.");

        var groupName = await dbContext.SantaGroups
            .AsNoTracking()
            .Where(group => group.Id == groupId)
            .Select(group => group.Name)
            .SingleAsync(cancellationToken);

        return new AuthorizedChatThread(currentMember, counterpart, groupName);
    }

    private async Task<GroupMember> GetCurrentMember(Guid groupId, CancellationToken cancellationToken) =>
        await dbContext.GroupMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                member => member.GroupId == groupId && member.UserId == currentUserService.UserId,
                cancellationToken)
        ?? throw new ForbiddenAccessException("Вы не состоите в этой группе.");

    private sealed record AuthorizedChatThread(
        GroupMember CurrentMember,
        GroupMember Counterpart,
        string GroupName);
}