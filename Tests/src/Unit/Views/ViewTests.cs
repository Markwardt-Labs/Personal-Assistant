namespace Markwardt.PersonalAssistant.Tests.Unit;

[Collection("Headless")]
public sealed class ViewTests(HeadlessFixture fixture)
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Mock<ILinkLauncher> launcher = new();

    private readonly CultureInfo culture = CultureInfo.GetCultureInfo("en-US");

    private (IReadOnlyList<string> Texts, IReadOnlyList<string> Buttons) Render(Control content)
    {
        Window window = new() { Width = 420, Height = 800, Content = content };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        List<string> texts = [.. content.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Inlines is { Count: > 0 } ? Flatten(block.Inlines) : block.Text ?? string.Empty)];
        List<string> buttons = [.. content.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => Avalonia.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name ? name : button.Content as string ?? button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? string.Empty)];
        window.Close();
        return (texts, buttons);
    }

    private MailTopic Topic(string id, string title, MailImportance importance, params string[] subjects)
        => new() { Id = id, Title = title, Importance = importance, Messages = [.. subjects.Select((subject, index) => new MailSummary { Id = $"{id}-{index}", From = "Anna <anna@example.com>", Subject = subject, Received = DateTimeOffset.UnixEpoch.AddDays(index), Preview = "Preview" })] };

    [Fact]
    public async Task ShowsTheConnectScreen()
    {
        Mock<IAppInfo> info = new();
        info.SetupGet(item => item.Name).Returns("Personal Assistant");
        info.SetupGet(item => item.Version).Returns("1.0.0");

        (IReadOnlyList<string> texts, IReadOnlyList<string> buttons) = await fixture.Run(() => Render(new MainView { DataContext = new HolderViewModel(new ConnectViewModel(info.Object, Mock.Of<IServerConnection.IFactory>(), Mock.Of<ISettingsStore>(), null, (_, _) => { })) }));

        Assert.Contains("Personal Assistant", texts);
        Assert.Contains("Version 1.0.0", texts);
        Assert.Contains("Connect", buttons);
    }

    [Fact]
    public async Task ShowsTheConversationAndItsButtons()
    {
        ChatViewModel chat = new(connection.Object);
        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, Message = new() { Index = 0, Role = ChatRole.User, Text = "What is on today?", Time = DateTimeOffset.UnixEpoch } });
        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, Message = new() { Index = 1, Role = ChatRole.Assistant, Text = "A dentist visit at 3 pm.", Time = DateTimeOffset.UnixEpoch } });

        (IReadOnlyList<string> texts, IReadOnlyList<string> buttons) = await fixture.Run(() => Render(new ChatView { DataContext = chat }));

        Assert.Contains("What is on today?", texts);
        Assert.Contains("A dentist visit at 3 pm.", texts);
        Assert.Contains("Send", buttons);
        Assert.DoesNotContain("Change Server", buttons);
    }

    [Fact]
    public async Task BuildsTheRootViewWhichStartsOnTheConnectScreen()
    {
        using TempFolder folder = new();

        MainViewModel model = await fixture.Run(() => (MainViewModel)((MainView)((ClientApp)Avalonia.Application.Current!).CreateMainView(typeof(ViewTests).Assembly, folder.Path)).DataContext!);
        await new Eventually().Be(() => model.Current is ConnectViewModel);

        Assert.IsType<ConnectViewModel>(model.Current);
    }

    [Fact]
    public async Task ShowsTheMailTabWithTheImportantTopicsAndTheCollapsedOnes()
    {
        MailViewModel mail = new(connection.Object, culture);
        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MailDigestChanged, MailDigest = new() { Generating = false, Digest = new() { Generated = DateTimeOffset.UnixEpoch, Topics = [Topic("t1", "Tax deadline", MailImportance.Critical, "Reminder"), Topic("t2", "Store promotions", MailImportance.Junk, "Sale", "Offer", "Deal")] } } });

        (IReadOnlyList<string> collapsed, _) = await fixture.Run(() => Render(new MailView { DataContext = mail }));
        mail.ToggleOtherCommand.Execute(null);
        (IReadOnlyList<string> expanded, _) = await fixture.Run(() => Render(new MailView { DataContext = mail }));

        Assert.Contains("Tax deadline", collapsed);
        Assert.DoesNotContain(collapsed, text => text.Contains("Preview", StringComparison.Ordinal));
        Assert.Contains("Critical", collapsed);
        Assert.DoesNotContain("Store promotions", collapsed);
        Assert.Contains(collapsed, text => text.StartsWith("Spam, ads and unimportant (1)", StringComparison.Ordinal));
        Assert.Contains("Store promotions", expanded);
        Assert.Contains(expanded, text => text.StartsWith("3 emails", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShowsTheEventsTabWithTheCalendarAndSuggestionsOfTheWeek()
    {
        EventsViewModel events = new(connection.Object, launcher.Object, culture, new FixedTime(new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero)));
        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AgendaChanged, Agenda = new() { From = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), To = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), Events = [new() { Id = "e1", Title = "Dentist", Start = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero), End = new(2026, 11, 18, 16, 0, 0, TimeSpan.Zero) }], Feeds = [new() { Id = "f1", Name = "Jazz", Description = "live jazz" }], Suggestions = [new() { Id = "s1", FeedId = "f1", Title = "Jazz Night", Start = new(2026, 11, 19, 20, 0, 0, TimeSpan.Zero), Description = "Live trio.", Url = "https://example.com/jazz" }], Generating = false } });

        (IReadOnlyList<string> texts, IReadOnlyList<string> buttons) = await fixture.Run(() => Render(new EventsView { DataContext = events }));

        Assert.Contains("Dentist", texts);
        Assert.Contains("Jazz Night", texts);
        Assert.Equal(["Previous", "Today", "Next"], buttons.Where(text => text is "Previous" or "Today" or "Next"));
    }

    [Fact]
    public async Task ShowsTheNewsTabWithTheEntriesUnderTheirFeeds()
    {
        NewsViewModel news = new(connection.Object, launcher.Object, culture);
        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.NewsChanged, News = new() { Generating = false, Feeds = [new() { Id = "f1", Name = "Tech", Description = "chips" }, new() { Id = "f2", Name = "Sport", Description = "football" }], Items = [new() { Id = "n1", FeedId = "f1", Title = "New chip", Source = "Wire", Url = "https://example.com/chip" }] } });

        (IReadOnlyList<string> texts, _) = await fixture.Run(() => Render(new NewsView { DataContext = news }));

        Assert.Contains("Tech", texts);
        Assert.Contains("New chip", texts);
        Assert.Contains("Sport", texts);
        Assert.Contains("Nothing found yet.", texts);
    }

    [Fact]
    public async Task ShowsTheHomeScreenWithChatAsTheLastTab()
    {
        Mock<IAppInfo> info = new();
        info.SetupGet(item => item.Version).Returns("1.0.0");
        UpdateViewModel update = new(info.Object, null, null);
        HomeViewModel home = new(new MailViewModel(connection.Object, culture), new EventsViewModel(connection.Object, launcher.Object, culture), new NewsViewModel(connection.Object, launcher.Object, culture), new FilesViewModel(connection.Object, culture), new ChatViewModel(connection.Object), back => new SettingsViewModel(connection.Object, update, () => { }, back), update);

        (IReadOnlyList<string> texts, IReadOnlyList<string> buttons) = await fixture.Run(() => Render(new HomeView { DataContext = home }));

        Assert.Contains("Mail", texts);
        Assert.Equal(["Settings", "Mail", "Events", "News", "Files", "Chat"], buttons);
    }

    private static string Flatten(Avalonia.Controls.Documents.InlineCollection inlines)
        => string.Concat(inlines.Select(inline => inline switch
        {
            Avalonia.Controls.Documents.Run run => run.Text,
            Avalonia.Controls.Documents.Span span => Flatten(span.Inlines),
            Avalonia.Controls.Documents.LineBreak => "\n",
            _ => string.Empty,
        }));

    private async Task<IReadOnlyList<string>> Blocks(string markdown)
        => await fixture.Run(() =>
        {
            MarkdownView view = new() { Source = markdown };
            Window window = new() { Width = 420, Height = 800, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            List<string> texts = [.. view.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Inlines is { Count: > 0 } ? Flatten(block.Inlines) : block.Text ?? string.Empty)];
            window.Close();
            return texts;
        });

    [Fact]
    public async Task RendersMarkdownInsteadOfShowingItsSyntax()
    {
        IReadOnlyList<string> texts = await Blocks("# Shopping list\n\nBuy **milk**, _eggs_ and `salt`. See [the shop](https://example.com).\n\n- one\n- two\n  - nested\n\n1. first\n2. second\n\n- [x] done\n- [ ] open\n\n> quoted text\n\n```\ncode line\n```\n\n---\n\n~~gone~~");

        Assert.Contains("Shopping list", texts);
        Assert.Contains("Buy milk, eggs and salt. See the shop.", texts);
        Assert.Contains("one", texts);
        Assert.Contains("nested", texts);
        Assert.Contains("first", texts);
        Assert.Contains("1.", texts);
        Assert.Contains("2.", texts);
        Assert.Equal(3, texts.Count(text => text == "\u2022"));
        Assert.Contains("\u2611 done", texts);
        Assert.Contains("\u2610 open", texts);
        Assert.Contains("quoted text", texts);
        Assert.Contains("code line", texts);
        Assert.Contains("gone", texts);
        Assert.DoesNotContain(texts, text => text.Contains("**", StringComparison.Ordinal) || text.Contains("# ", StringComparison.Ordinal) || text.Contains("](", StringComparison.Ordinal) || text.Contains("```", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RendersATableWithItsHeaderAndCells()
    {
        IReadOnlyList<string> texts = await Blocks("| Item | Price |\n| --- | --- |\n| Milk | 2 |\n| Eggs | 3 |");

        Assert.Equal(["Item", "Price", "Milk", "2", "Eggs", "3"], texts);
    }

    [Fact]
    public async Task ShowsPlainWordsRawHtmlAndAnEmptyDocument()
    {
        Assert.Contains("plain words", await Blocks("plain words"));
        Assert.Empty(await Blocks(string.Empty));
        Assert.Contains(await Blocks("<div>\nraw html\n</div>"), text => text.Contains("raw html", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShowsTheFilesTabWithFoldersAndFiles()
    {
        connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ReturnsAsync(new UserFilesState { Files = [new() { Path = "Notes", Name = "Notes", IsFolder = true, Modified = DateTimeOffset.UnixEpoch }, new() { Path = "Todo.md", Name = "Todo.md", Size = 12, Modified = DateTimeOffset.UnixEpoch }] });
        FilesViewModel files = new(connection.Object, culture);
        await files.Load();

        (IReadOnlyList<string> texts, _) = await fixture.Run(() => Render(new FilesView { DataContext = files }));

        Assert.Contains("Notes", texts);
        Assert.Contains("Todo.md", texts);
        Assert.Contains("0 items", texts);
        Assert.DoesNotContain("Nothing here yet. Ask the assistant in the chat to make a file.", texts);
    }

    [Fact]
    public async Task ShowsAnEmptyFilesTabWithAHint()
    {
        connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ReturnsAsync(new UserFilesState { Files = [] });
        FilesViewModel files = new(connection.Object, culture);
        await files.Load();

        (IReadOnlyList<string> texts, _) = await fixture.Run(() => Render(new FilesView { DataContext = files }));

        Assert.Contains("Nothing here yet. Ask the assistant in the chat to make a file.", texts);
    }

    [Fact]
    public async Task ShowsAMarkdownFileRenderedAndATextFileAsItIs()
    {
        connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ReturnsAsync(new UserFilesState { Files = [new() { Path = "Todo.md", Name = "Todo.md", Modified = DateTimeOffset.UnixEpoch }, new() { Path = "data.txt", Name = "data.txt", Modified = DateTimeOffset.UnixEpoch }] });
        connection.Setup(item => item.ReadUserFile("Todo.md", It.IsAny<CancellationToken>())).ReturnsAsync(new UserFileContent { Path = "Todo.md", Text = "# Todo\n\n- **milk**", IsText = true, Modified = DateTimeOffset.UnixEpoch });
        connection.Setup(item => item.ReadUserFile("data.txt", It.IsAny<CancellationToken>())).ReturnsAsync(new UserFileContent { Path = "data.txt", Text = "# raw **text**", IsText = true, Modified = DateTimeOffset.UnixEpoch });
        FilesViewModel files = new(connection.Object, culture);
        await files.Load();

        files.Entries.Single(entry => entry.Name == "Todo.md").OpenCommand.Execute(null);
        await new Eventually().Be(() => files.Page is { IsLoading: false });
        (IReadOnlyList<string> markdown, IReadOnlyList<string> buttons) = await fixture.Run(() => Render(new FilesView { DataContext = files }));
        files.GoBack();
        files.Entries.Single(entry => entry.Name == "data.txt").OpenCommand.Execute(null);
        await new Eventually().Be(() => files.Page is { IsLoading: false });
        (IReadOnlyList<string> plain, _) = await fixture.Run(() => Render(new FilesView { DataContext = files }));

        Assert.Contains("Todo", markdown);
        Assert.Contains("milk", markdown);
        Assert.DoesNotContain(markdown, text => text.Contains("**", StringComparison.Ordinal));
        Assert.Contains("Back", buttons);
        Assert.Contains("# raw **text**", plain);
    }
}
