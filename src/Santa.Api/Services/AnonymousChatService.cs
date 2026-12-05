using Santa.Api.Contracts;
using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class AnonymousChatService(
    SantaDbContext santaDbContext,
    ICurrentUserService currentUserService,
    AppNotificationService appNotificationService,
    INotificationClient notificationClient)
{
    public async Task<IReadOnlyList<ChatConversationResponse>> Conversations(
        Guid groupId,
        CancellationToken cancellationToken)
    {
        var currentMember = await GetCurrentMember(groupId, cancellationToken);
        var assignments = await santaDbContext.DrawAssignments
            .Where(assignment => assignment.GroupId == groupId
                && (assignment.GiverId == currentMember.Id || assignment.RecipientId == currentMember.Id))
            .ToListAsync(cancellationToken);

        if (assignments.Count == 0)
        {
            throw new InvalidOperationException("Чат откроется после жеребьёвки.");
        }

        var memberIds = assignments
            .SelectMany(assignment => new[] { assignment.GiverId, assignment.RecipientId })
            .Distinct()
            .ToArray();
        var members = await santaDbContext.GroupMembers
            .AsNoTracking()
            .Where(member => memberIds.Contains(member.Id))
            .ToDictionaryAsync(member => member.Id, cancellationToken);
        var activeMemberUserIds = members.Values.Select(member => member.UserId).Distinct().ToArray();
        var activeUserIds = await santaDbContext.UserAccounts
            .AsNoTracking()
            .Where(account => activeMemberUserIds.Contains(account.Id))
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        var activeUsers = activeUserIds.ToHashSet();
        var availableAssignments = assignments.Where(assignment =>
            members.TryGetValue(assignment.GiverId, out var giver)
            && members.TryGetValue(assignment.RecipientId, out var recipient)
            && activeUsers.Contains(giver.UserId)
            && activeUsers.Contains(recipient.UserId)).ToArray();
        var latestMessages = new Dictionary<Guid, AnonymousChatMessage>();
        foreach (var assignment in availableAssignments)
        {
            var latestMessage = await santaDbContext.AnonymousChatMessages
                .AsNoTracking()
                .Where(message => message.DrawAssignmentId == assignment.Id)
                .OrderByDescending(message => message.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);
            if (latestMessage is not null)
            {
                latestMessages.Add(assignment.Id, latestMessage);
            }
        }

        return availableAssignments
            .Select(assignment =>
            {
                var isGiver = assignment.GiverId == currentMember.Id;
                var counterpart = members[isGiver ? assignment.RecipientId : assignment.GiverId];
                latestMessages.TryGetValue(assignment.Id, out var latestMessage);
                return new ChatConversationResponse(
                    assignment.Id,
                    isGiver ? $"Мой получатель: {counterpart.DisplayName}" : "Мой Тайный Санта",
                    isGiver ? counterpart.AvatarUrl : null,
                    latestMessage?.Text,
                    latestMessage?.CreatedAtUtc,
                    isGiver);
            })
            .OrderByDescending(conversation => conversation.LastMessageAtUtc)
            .ToArray();
    }

    public async Task<IReadOnlyList<AnonymousChatMessageResponse>> Messages(
        Guid groupId,
        Guid assignmentId,
        CancellationToken cancellationToken)
    {
        var thread = await GetThread(groupId, assignmentId, cancellationToken);
        var recentMessages = await santaDbContext.AnonymousChatMessages
            .AsNoTracking()
            .Where(message => message.DrawAssignmentId == assignmentId)
            .OrderByDescending(message => message.CreatedAtUtc)
            .Take(200)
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
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_000)
        {
            throw new ArgumentException("Сообщение должно содержать от 1 до 2000 символов.");
        }

        var thread = await GetThread(groupId, assignmentId, cancellationToken);
        var recipient = thread.Counterpart;
        var recipientIsActive = await santaDbContext.UserAccounts
            .AnyAsync(account => account.Id == recipient.UserId, cancellationToken);
        if (!recipientIsActive)
        {
            throw new InvalidOperationException("Собеседник удалил аккаунт, поэтому чат недоступен.");
        }

        var message = new AnonymousChatMessage
        {
            DrawAssignmentId = assignmentId,
            SenderMemberId = thread.CurrentMember.Id,
            Text = text
        };
        santaDbContext.AnonymousChatMessages.Add(message);
        await appNotificationService.AddForUsers(
            [recipient.UserId],
            thread.GroupName,
            "anonymous-chat",
            "Новое сообщение",
            $"Вам пришло анонимное сообщение в группе «{thread.GroupName}».",
            $"anonymous-chat:{message.Id}",
            cancellationToken);
        await santaDbContext.SaveChangesAsync(cancellationToken);

        await notificationClient.NotifyChatMessage(groupId, recipient.UserId, cancellationToken);
        return new AnonymousChatMessageResponse(message.Id, true, message.Text, message.CreatedAtUtc);
    }

    private async Task<ChatThread> GetThread(
        Guid groupId,
        Guid assignmentId,
        CancellationToken cancellationToken)
    {
        var currentMember = await GetCurrentMember(groupId, cancellationToken);
        var assignment = await santaDbContext.DrawAssignments
            .AsNoTracking()
            .SingleOrDefaultAsync(
            item => item.Id == assignmentId
                && item.GroupId == groupId
                && (item.GiverId == currentMember.Id || item.RecipientId == currentMember.Id),
            cancellationToken)
            ?? throw new ForbiddenAccessException("У вас нет доступа к этой переписке.");
        var isGiver = assignment.GiverId == currentMember.Id;
        var counterpartId = isGiver ? assignment.RecipientId : assignment.GiverId;
        var counterpart = await santaDbContext.GroupMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(
            member => member.Id == counterpartId && member.GroupId == groupId,
            cancellationToken)
            ?? throw new InvalidOperationException("Участник переписки недоступен.");
        var groupName = await santaDbContext.SantaGroups
            .AsNoTracking()
            .Where(group => group.Id == groupId)
            .Select(group => group.Name)
            .SingleAsync(cancellationToken);

        return new ChatThread(currentMember, counterpart, groupName);
    }

    private async Task<GroupMember> GetCurrentMember(Guid groupId, CancellationToken cancellationToken) =>
        await santaDbContext.GroupMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(
            member => member.GroupId == groupId && member.UserId == currentUserService.UserId,
            cancellationToken)
        ?? throw new ForbiddenAccessException("Вы не состоите в этой группе.");

    private sealed record ChatThread(
        GroupMember CurrentMember,
        GroupMember Counterpart,
        string GroupName);
}