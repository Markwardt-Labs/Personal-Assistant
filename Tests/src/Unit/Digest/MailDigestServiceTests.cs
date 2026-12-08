namespace Markwardt.PersonalAssistant.Tests.Unit;

public sealed class MailDigestServiceTests : IAsyncDisposable
{
    public MailDigestServiceTests()
    {
        Mock<TimeProvider> time = new();
        time.Setup(item => item.GetUtcNow()).Returns(now);
        preferences.Setup(item => item.Background(false)).Returns("\nlikes jazz");
        service = new(ai.Object, store.Object, preferences.Object, schedule.Object, events, log.Object, time.Object);
    }

    private readonly Mock<IMailDigestAi> ai = new();

    private readonly Mock<IJsonFile<MailDigest>> store = new();

    private readonly Mock<IPreferenceService> preferences = new();

    private readonly Mock<IDailySchedule> schedule = new();

    private readonly Mock<ILog> log = new();

    private readonly EventHub events = new();

    private readonly DateTimeOffset now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly MailDigestService service;

    public async ValueTask DisposeAsync()
        => await service.Close();

    private MailSummary Message(string id, int hoursAgo = 1)
        => new() { Id = id, From = "a@example.com", Subject = $"Subject {id}", Received = now.AddHours(-hoursAgo), Preview = $"Preview {id}" };

    private MailTopicDraft Draft(string title, MailImportance importance, params string[] ids)
        => new() { Title = title, Summary = $"About {title}.", Importance = importance, MessageIds = ids };

    private long Epoch(string query, string word)
        => long.Parse(Regex.Match(query, $@"{word}:(\d+)").Groups[1].Value);

    private void Mailbox(params MailSummary[] mailbox)
        => ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync((string query, int _, CancellationToken _) => new MailFetchResult { Messages = [.. mailbox.Where(message => message.Received.ToUnixTimeSeconds() >= Epoch(query, "after") && message.Received.ToUnixTimeSeconds() < Epoch(query, "before"))] });

    private void Topics(IReadOnlyList<MailTopicDraft> drafts)
        => ai.Setup(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(drafts);

    private async Task<MailDigestState> Finish()
    {
        using IEventSubscription subscription = events.Subscribe();
        await service.Get(true, CancellationToken.None);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        MailDigestState finished = null!;

        await foreach (RemoteEvent remoteEvent in subscription.Events.ReadAllAsync(timeout.Token))
        {
            if (remoteEvent.MailDigest is { Generating: false } state)
            {
                finished = state;
                break;
            }
        }

        return finished;
    }

    private async Task<MailDigestState> Generate(IReadOnlyList<MailSummary> mailbox, IReadOnlyList<MailTopicDraft> drafts)
    {
        Mailbox([.. mailbox]);
        Topics(drafts);
        return await Finish();
    }

    [Fact]
    public async Task ReadsTheLastSevenDaysOneDayAtATimeWithoutSentMail()
    {
        Mailbox();
        Topics([]);

        await Finish();

        List<string> queries = [.. ai.Invocations.Where(call => call.Method.Name == "Fetch").Select(call => (string)call.Arguments[0])];
        Assert.Equal(7, queries.Count);
        Assert.All(queries, query => Assert.EndsWith("-in:sent -in:drafts", query));
        long[] starts = [.. queries.Select(query => Epoch(query, "after")).Order()];
        long[] ends = [.. queries.Select(query => Epoch(query, "before")).Order()];
        Assert.Equal(now.AddDays(-7).ToUnixTimeSeconds(), starts[0]);
        Assert.Equal(now.ToUnixTimeSeconds(), ends[6]);
        Assert.Equal(starts.Skip(1), ends.Take(6));
        ai.Verify(item => item.Fetch(It.IsAny<string>(), 80, It.IsAny<CancellationToken>()), Times.Exactly(7));
    }

    [Fact]
    public async Task GroupsEverythingTheDaysHeldTogetherWithWhatWasLearned()
    {
        IReadOnlyList<MailSummary>? grouped = null;
        Mailbox(Message("a", 2), Message("b", 30), Message("c", 100));
        ai.Setup(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), "\nlikes jazz", It.IsAny<CancellationToken>())).Callback<IReadOnlyList<MailSummary>, string, CancellationToken>((given, _, _) => grouped = given).ReturnsAsync([]);

        await Finish();

        Assert.Equal(["a", "b", "c"], grouped!.Select(message => message.Id));
    }

    [Fact]
    public async Task ListsAMessageOnceEvenWhenTwoDaysReturnIt()
    {
        IReadOnlyList<MailSummary>? grouped = null;
        ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MailFetchResult { Messages = [Message("a")] });
        ai.Setup(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<IReadOnlyList<MailSummary>, string, CancellationToken>((given, _, _) => grouped = given).ReturnsAsync([]);

        await Finish();

        Assert.Equal("a", Assert.Single(grouped!).Id);
    }

    [Fact]
    public async Task OrdersTopicsByImportanceAndThenByTheNewestMessage()
    {
        MailDigestState state = await Generate([Message("a", 5), Message("b", 1), Message("c", 3), Message("d", 2)], [Draft("Ads", MailImportance.Junk, "a"), Draft("Old normal", MailImportance.Normal, "c"), Draft("New normal", MailImportance.Normal, "b"), Draft("Urgent", MailImportance.Critical, "d")]);

        Assert.Equal(["Urgent", "New normal", "Old normal", "Ads"], state.Digest!.Topics.Select(topic => topic.Title));
        Assert.Equal(["t1", "t2", "t3", "t4"], state.Digest.Topics.Select(topic => topic.Id));
    }

    [Fact]
    public async Task OneTopicStandsForAllItsMessagesNewestFirst()
    {
        MailDigestState state = await Generate([Message("a", 3), Message("b", 1), Message("c", 2)], [Draft("Store ads", MailImportance.Junk, "a", "b", "c")]);

        MailTopic topic = Assert.Single(state.Digest!.Topics);
        Assert.Equal(["b", "c", "a"], topic.Messages.Select(message => message.Id));
    }

    [Fact]
    public async Task DropsUnknownAndRepeatedIdsAndTopicsLeftWithNothing()
    {
        MailDigestState state = await Generate([Message("a"), Message("b")], [Draft("First", MailImportance.High, "a", "ghost", "a"), Draft("Repeats", MailImportance.High, "a"), Draft("Empty", MailImportance.High, "ghost"), Draft("Second", MailImportance.Normal, "b")]);

        Assert.Equal(["First", "Second"], state.Digest!.Topics.Select(topic => topic.Title));
        Assert.Equal(["a"], state.Digest.Topics[0].Messages.Select(message => message.Id));
    }

    [Fact]
    public async Task PutsMessagesTheAiLeftOutIntoALowTopic()
    {
        MailDigestState state = await Generate([Message("a"), Message("b"), Message("c")], [Draft("Covered", MailImportance.High, "a")]);

        MailTopic other = state.Digest!.Topics.Last();
        Assert.Equal(("Other mail", MailImportance.Low), (other.Title, other.Importance));
        Assert.Equal(["b", "c"], other.Messages.Select(message => message.Id).Order());
        Assert.Contains("2 messages", other.Summary);
    }

    [Fact]
    public async Task FallsBackToTheSubjectAndPreviewForABlankTitleAndSummary()
    {
        MailDigestState state = await Generate([Message("a")], [new MailTopicDraft { Title = " ", Summary = "", Importance = MailImportance.Normal, MessageIds = ["a"] }]);

        MailTopic topic = Assert.Single(state.Digest!.Topics);
        Assert.Equal(("Subject a", "Preview a"), (topic.Title, topic.Summary));
    }

    [Fact]
    public async Task MakesAnEmptyDigestWithoutAskingTheAiToGroupWhenThereIsNoMail()
    {
        MailDigestState state = await Generate([], []);

        Assert.Empty(state.Digest!.Topics);
        Assert.Null(state.Error);
        ai.Verify(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SavesTheDigestAndMarksTheReactionOfTheUserOnTopics()
    {
        preferences.Setup(item => item.Of(ReactionTarget.Mail, "tax deadline")).Returns(ReactionKind.Dislike);

        MailDigestState state = await Generate([Message("a")], [Draft("Tax Deadline", MailImportance.High, "a")]);

        Assert.Equal(ReactionKind.Dislike, state.Digest!.Topics.Single().Reaction);
        store.Verify(item => item.Save(It.Is<MailDigest>(saved => saved.Topics.Count == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReadsADayAgainWhenTheFirstTryFailsAndGoesOn()
    {
        int calls = 0;
        ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Interlocked.Increment(ref calls) == 1 ? new MailFetchResult { Messages = [], Problem = "The tool timed out." } : new MailFetchResult { Messages = [] });

        MailDigestState state = await Finish();

        Assert.Null(state.Error);
        Assert.NotNull(state.Digest);
        Assert.Equal(8, calls);
    }

    [Fact]
    public async Task ReportsTheProblemTheAiFoundAndKeepsTheOldDigest()
    {
        MailDigest old = new() { Generated = now.AddDays(-1), Topics = [] };
        store.Setup(item => item.Load(It.IsAny<CancellationToken>())).ReturnsAsync(old);
        ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MailFetchResult { Messages = [], Problem = " The Gmail connector is not connected. " });

        MailDigestState failed = await Finish();

        Assert.Equal("The Gmail connector is not connected.", failed.Error);
        Assert.Equal(old.Generated, failed.Digest!.Generated);
        store.Verify(item => item.Save(It.IsAny<MailDigest>(), It.IsAny<CancellationToken>()), Times.Never);
        ai.Verify(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReportsWhyTheDigestCouldNotBeMadeWhenTheAiFailed()
    {
        ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("The AI could not be started."));

        MailDigestState failed = await Finish();

        Assert.Equal("The AI could not be started.", failed.Error);
    }

    [Fact]
    public async Task ReportsWhyTheMailCouldNotBeSortedAndKeepsTheOldDigest()
    {
        Mailbox(Message("a"));
        ai.Setup(item => item.Group(It.IsAny<IReadOnlyList<MailSummary>>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("The AI could not sort the mail."));

        MailDigestState failed = await Finish();

        Assert.Equal("The AI could not sort the mail.", failed.Error);
        Assert.Null(failed.Digest);
    }

    [Fact]
    public async Task StartsAGenerationWhenThereIsNoDigestAndOnlyThenWithoutARefresh()
    {
        store.Setup(item => item.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new MailDigest { Generated = now, Topics = [] });

        MailDigestState state = await service.Get(false, CancellationToken.None);

        Assert.False(state.Generating);
        Assert.NotNull(state.Digest);
        ai.Verify(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReportsThatItIsGeneratingWhenAGenerationWasJustStarted()
    {
        TaskCompletionSource<MailFetchResult> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ai.Setup(item => item.Fetch(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(release.Task);

        MailDigestState state = await service.Get(true, CancellationToken.None);

        Assert.True(state.Generating);
        release.SetResult(new MailFetchResult { Messages = [] });
    }

    [Fact]
    public async Task RunsTheDailyScheduleWhenStarted()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        schedule.Setup(item => item.Run(It.IsAny<Func<DateTimeOffset?>>(), It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            started.TrySetResult();
            return Task.CompletedTask;
        });

        service.Start(CancellationToken.None);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
