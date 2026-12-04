using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class SecretSantaDrawService
{
    public IReadOnlyDictionary<Guid, Guid> Draw(
        IReadOnlyCollection<Guid> participantIds,
        IEnumerable<(Guid GiverId, Guid RecipientId)> exclusions)
    {
        if (participantIds.Count < 3)
        {
            throw new DrawException("Для жеребьёвки нужно не менее трёх участников.");
        }

        var participants = participantIds.ToArray();
        if (participants.Distinct().Count() != participants.Length)
        {
            throw new DrawException("Список участников содержит повторы.");
        }

        var participantSet = participants.ToHashSet();
        var excludedRecipientsByGiver = exclusions
            .Where(exclusion => participantSet.Contains(exclusion.GiverId) && participantSet.Contains(exclusion.RecipientId))
            .GroupBy(exclusion => exclusion.GiverId)
            .ToDictionary(group => group.Key, group => group.Select(exclusion => exclusion.RecipientId).ToHashSet());
        var recipientToGiver = new Dictionary<Guid, Guid>();
        var randomizedParticipants = Shuffle(participants);

        foreach (var giverId in randomizedParticipants)
        {
            if (!TryAssignRecipient(giverId, randomizedParticipants, excludedRecipientsByGiver, recipientToGiver, []))
            {
                throw new DrawException("При заданных исключениях составить жеребьёвку невозможно.");
            }
        }

        return recipientToGiver.ToDictionary(pair => pair.Value, pair => pair.Key);
    }

    private static bool TryAssignRecipient(
        Guid giverId,
        IReadOnlyCollection<Guid> participantIds,
        IReadOnlyDictionary<Guid, HashSet<Guid>> excludedRecipientsByGiver,
        IDictionary<Guid, Guid> recipientToGiver,
        HashSet<Guid> visitedRecipients)
    {
        foreach (var recipientId in participantIds)
        {
            if (recipientId == giverId || IsExcluded(giverId, recipientId, excludedRecipientsByGiver) || !visitedRecipients.Add(recipientId))
            {
                continue;
            }

            if (!recipientToGiver.TryGetValue(recipientId, out var previousGiverId)
                || TryAssignRecipient(previousGiverId, participantIds, excludedRecipientsByGiver, recipientToGiver, visitedRecipients))
            {
                recipientToGiver[recipientId] = giverId;
                return true;
            }
        }

        return false;
    }

    private static bool IsExcluded(
        Guid giverId,
        Guid recipientId,
        IReadOnlyDictionary<Guid, HashSet<Guid>> excludedRecipientsByGiver) =>
        excludedRecipientsByGiver.TryGetValue(giverId, out var excludedRecipients)
        && excludedRecipients.Contains(recipientId);

    private static Guid[] Shuffle(IReadOnlyCollection<Guid> participantIds)
    {
        var shuffledIds = participantIds.ToArray();
        for (var lastIndex = shuffledIds.Length - 1; lastIndex > 0; lastIndex--)
        {
            var randomIndex = Random.Shared.Next(lastIndex + 1);
            (shuffledIds[lastIndex], shuffledIds[randomIndex]) = (shuffledIds[randomIndex], shuffledIds[lastIndex]);
        }

        return shuffledIds;
    }
}
