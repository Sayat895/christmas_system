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

        // Перемешиваем участников для случайности, а паросочетание ищем алгоритмом Куна, чтобы не зависать на сложных исключениях.
        var shuffledParticipants = Shuffle(participants);
        var recipientToGiver = new Dictionary<Guid, Guid>(shuffledParticipants.Length);

        foreach (var giverId in shuffledParticipants)
        {
            if (!TryAssignRecipient(giverId, shuffledParticipants, excludedRecipientsByGiver, recipientToGiver, []))
            {
                throw new DrawException("При заданных исключениях составить жеребьёвку невозможно.");
            }
        }

        return recipientToGiver.ToDictionary(pair => pair.Value, pair => pair.Key);
    }

    private static bool TryAssignRecipient(
        Guid giverId,
        IReadOnlyCollection<Guid> candidateRecipients,
        IReadOnlyDictionary<Guid, HashSet<Guid>> excludedRecipientsByGiver,
        IDictionary<Guid, Guid> recipientToGiver,
        HashSet<Guid> visitedRecipients)
    {
        foreach (var recipientId in candidateRecipients)
        {
            if (recipientId == giverId
                || IsExcluded(giverId, recipientId, excludedRecipientsByGiver)
                || !visitedRecipients.Add(recipientId))
            {
                continue;
            }

            if (!recipientToGiver.TryGetValue(recipientId, out var currentGiverId)
                || TryAssignRecipient(currentGiverId, candidateRecipients, excludedRecipientsByGiver, recipientToGiver, visitedRecipients))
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
        var shuffled = participantIds.ToArray();
        for (var i = shuffled.Length - 1; i > 0; i--)
        {
            var swapIndex = Random.Shared.Next(i + 1);
            (shuffled[i], shuffled[swapIndex]) = (shuffled[swapIndex], shuffled[i]);
        }

        return shuffled;
    }
}
