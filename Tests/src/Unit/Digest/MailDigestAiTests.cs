namespace Markwardt.PersonalAssistant.Tests.Unit;

public sealed class MailDigestAiTests
{
    private readonly FakePrompter prompter = new();

    private MailSummary Message(string id)
        => new() { Id = id, From = "a@example.com", Subject = "Sale", Received = DateTimeOffset.UnixEpoch, Preview = "50% off" };

    private MailDigestAi Create()
        => new(prompter, new FakeSetups());

    private Task<MailFetchResult> Fetch()
        => Create().Fetch("after:1 before:2", 80, CancellationToken.None);

    private Task<IReadOnlyList<MailTopicDraft>> Group(string background = "")
        => Create().Group([Message("m1")], background, CancellationToken.None);

    [Fact]
    public async Task ReadsTheMessagesOfTheStructuredAnswer()
    {
        prompter.OnCreate = session => session.Reply(new MailFetchResult { Messages = [Message("m1")] });

        MailFetchResult result = await Fetch();

        Assert.Equal("m1", Assert.Single(result.Messages).Id);
        Assert.Null(result.Problem);
    }

    [Fact]
    public async Task PassesTheProblemTheAiReported()
    {
        prompter.OnCreate = session => session.Reply(new MailFetchResult { Messages = [], Problem = "The Gmail connector is not connected." });

        Assert.Equal("The Gmail connector is not connected.", (await Fetch()).Problem);
    }

    [Fact]
    public async Task ReadsWithTheConnectorsInASessionOfItsOwnThatIsDeletedAfterwards()
    {
        FakePromptSession? session = null;
        prompter.OnCreate = created =>
        {
            session = created;
            created.Reply(new MailFetchResult { Messages = [] });
        };

        await Fetch();

        Assert.EndsWith(FakeSetups.Marker, session!.Configuration.Instructions);
        Assert.False(session.Configuration.IsWebAllowed);
        Assert.True(session.IsDisposed);
        Assert.Empty(await prompter.List(CancellationToken.None));
        Assert.Contains("after:1 before:2", session.Prompts.Single().Text);
    }

    [Fact]
    public async Task TellsTheAiThatALongListIsNotAProblem()
    {
        FakePromptSession? session = null;
        prompter.OnCreate = created =>
        {
            session = created;
            created.Reply(new MailFetchResult { Messages = [] });
        };

        await Fetch();

        Assert.Contains("not a problem", session!.Prompts.Single().Text);
    }

    [Fact]
    public async Task ReportsAnAiThatFailedToRead()
    {
        prompter.OnCreate = session => session.Fail("The tool is not signed in.");

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(Fetch);

        Assert.Contains("The tool is not signed in.", exception.Message);
    }

    [Fact]
    public async Task ReadsTheTopicsOfTheStructuredAnswer()
    {
        prompter.OnCreate = session => session.Reply(new MailDigestResult { Topics = [new() { Title = "Store ads", Summary = "One sale.", Importance = MailImportance.Junk, MessageIds = ["m1"] }] });

        IReadOnlyList<MailTopicDraft> topics = await Group();

        MailTopicDraft topic = Assert.Single(topics);
        Assert.Equal(("Store ads", MailImportance.Junk), (topic.Title, topic.Importance));
        Assert.Equal(["m1"], topic.MessageIds);
    }

    [Fact]
    public async Task GroupsInASessionWithoutTheConnectorsWithTheBackgroundAndDeletesItAfterwards()
    {
        FakePromptSession? session = null;
        prompter.OnCreate = created =>
        {
            session = created;
            created.Reply(new MailDigestResult { Topics = [] });
        };

        await Group("\nlikes jazz");

        Assert.EndsWith("\nlikes jazz", session!.Configuration.Instructions);
        Assert.DoesNotContain(FakeSetups.Marker, session.Configuration.Instructions);
        Assert.False(session.Configuration.IsWebAllowed);
        Assert.True(session.IsDisposed);
        Assert.Empty(await prompter.List(CancellationToken.None));
    }

    [Fact]
    public async Task ReportsAnAiThatFailedToGroup()
    {
        prompter.OnCreate = session => session.Fail("The tool is not signed in.");

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Group());

        Assert.Contains("The tool is not signed in.", exception.Message);
    }

    [Fact]
    public async Task ReportsAnAnswerThatIsNotTopics()
    {
        prompter.OnCreate = session => session.Reply("I could not do that.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Group());
    }
}
