using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class SecretSantaDrawServiceTests
{
    private readonly SecretSantaDrawService drawService = new();

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(10)]
    public void Draw_AssignsEachParticipantOnce(int participantCount)
    {
        var participants = Enumerable.Range(0, participantCount).Select(_ => Guid.NewGuid()).ToArray();
        var assignments = drawService.Draw(participants, []);

        Assert.Equal(participantCount, assignments.Count);
        Assert.Equal(participants.Order().ToArray(), assignments.Values.Order().ToArray());
        Assert.All(assignments, pair => Assert.NotEqual(pair.Key, pair.Value));
    }

    [Fact]
    public void Draw_RespectsDirectionalExclusions()
    {
        var participants = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var exclusions = new[] { (participants[0], participants[1]), (participants[1], participants[0]) };

        var assignments = drawService.Draw(participants, exclusions);

        Assert.DoesNotContain(new KeyValuePair<Guid, Guid>(participants[0], participants[1]), assignments);
        Assert.DoesNotContain(new KeyValuePair<Guid, Guid>(participants[1], participants[0]), assignments);
    }

    [Fact]
    public void Draw_FindsACompleteAssignmentWhenAnEarlierRecipientMustMove()
    {
        var participants = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var exclusions = new[]
        {
            (participants[0], participants[3]),
            (participants[1], participants[0]),
            (participants[1], participants[3]),
            (participants[2], participants[0]),
            (participants[2], participants[1]),
            (participants[3], participants[2])
        };

        var assignments = drawService.Draw(participants, exclusions);

        AssertValidDraw(participants, assignments);
        foreach (var (giverId, recipientId) in exclusions)
        {
            Assert.DoesNotContain(new KeyValuePair<Guid, Guid>(giverId, recipientId), assignments);
        }
    }

    [Fact]
    public void Draw_CanRunRepeatedlyForSameParticipants()
    {
        var participants = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();

        var firstDraw = drawService.Draw(participants, []);
        var secondDraw = drawService.Draw(participants, []);

        AssertValidDraw(participants, firstDraw);
        AssertValidDraw(participants, secondDraw);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Draw_RejectsFewerThanThreeParticipants(int participantCount)
    {
        var participants = Enumerable.Range(0, participantCount).Select(_ => Guid.NewGuid()).ToArray();

        Assert.Throws<DrawException>(() => drawService.Draw(participants, []));
    }

    [Fact]
    public void Draw_RejectsImpossibleExclusionGraph()
    {
        var participants = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var exclusions = from giver in participants from recipient in participants where giver != recipient select (giver, recipient);

        Assert.Throws<DrawException>(() => drawService.Draw(participants, exclusions));
    }

    [Fact]
    public void Draw_RejectsDuplicateParticipantIds()
    {
        var participant = Guid.NewGuid();
        Assert.Throws<DrawException>(() => drawService.Draw([participant, participant, Guid.NewGuid()], []));
    }

    private static void AssertValidDraw(IReadOnlyCollection<Guid> participants, IReadOnlyDictionary<Guid, Guid> assignments)
    {
        Assert.Equal(participants.Count, assignments.Count);
        Assert.Equal(participants.Order().ToArray(), assignments.Values.Order().ToArray());
        Assert.All(assignments, pair => Assert.NotEqual(pair.Key, pair.Value));
    }
}

