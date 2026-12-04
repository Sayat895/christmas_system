using Santa.Api.Domain;

namespace Santa.Api.Services;

public sealed class SecretSantaDrawService
{
    public IReadOnlyDictionary<Guid, Guid> Draw(
        IReadOnlyCollection<Guid> participantIds,
        IEnumerable<(Guid GiverId, Guid RecipientId)> exclusions)
    {
        if (participantIds.Count < 3)
            throw new DrawException("Для жеребьёвки нужно не менее трёх участников.");
        if (participantIds.Distinct().Count() != participantIds.Count)
            throw new DrawException("Список участников содержит повторы.");

        var participants = participantIds.ToArray();
        var forbidden = exclusions.Select(pair => (pair.GiverId, pair.RecipientId)).ToHashSet();
        var assignments = new Dictionary<Guid, Guid>();
        var availableRecipients = participants.ToHashSet();
        var random = Random.Shared;

        bool AssignNext()
        {
            if (assignments.Count == participants.Length) return true;
            var giver = participants[assignments.Count];
            var candidates = availableRecipients
                .Where(recipient => recipient != giver && !forbidden.Contains((giver, recipient)))
                .OrderBy(_ => random.Next()).ToArray();
            foreach (var recipient in candidates)
            {
                assignments.Add(giver, recipient);
                availableRecipients.Remove(recipient);
                if (AssignNext()) return true;
                assignments.Remove(giver);
                availableRecipients.Add(recipient);
            }
            return false;
        }

        if (!AssignNext())
            throw new DrawException("При заданных исключениях составить жеребьёвку невозможно.");
        return assignments;
    }
}
