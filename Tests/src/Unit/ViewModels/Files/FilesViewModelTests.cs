namespace Markwardt.PersonalAssistant.Tests.Unit;

public sealed class FilesViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Eventually eventually = new();

    private readonly CultureInfo culture = CultureInfo.GetCultureInfo("en-US");

    private UserFile Entry(string path, bool folder = false, long size = 0, int minute = 0)
        => new() { Path = path, Name = path[(path.LastIndexOf('/') + 1)..], IsFolder = folder, Size = size, Modified = new DateTimeOffset(2026, 11, 18, 15, minute, 0, TimeSpan.Zero) };

    private UserFilesState State(params UserFile[] files)
        => new() { Files = files };

    private FilesViewModel Create()
        => new(connection.Object, culture);

    private void Push(UserFilesState state)
        => connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.UserFilesChanged, UserFiles = state });

    private void Listing(params UserFile[] files)
        => connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ReturnsAsync(State(files));

    private void Reading(string path, string text, bool isText = true, bool truncated = false)
        => connection.Setup(item => item.ReadUserFile(path, It.IsAny<CancellationToken>())).ReturnsAsync(new UserFileContent { Path = path, Text = text, IsText = isText, Truncated = truncated, Modified = DateTimeOffset.UnixEpoch });

    [Fact]
    public async Task ListsTheTopLevelWithFoldersFirstAndThenFilesByName()
    {
        Listing(Entry("zebra.md", size: 10), Entry("Apple.txt", size: 2048), Entry("notes", true), Entry("notes/inner.md"), Entry("archive", true));
        FilesViewModel files = Create();

        await files.Load();

        Assert.Equal(["archive", "notes", "Apple.txt", "zebra.md"], files.Entries.Select(entry => entry.Name));
        Assert.Equal(["0 items", "1 item"], files.Entries.Where(entry => entry.IsFolder).Select(entry => entry.Detail));
        Assert.StartsWith("2 KB - 11/18/2026 9:00", files.Entries[2].Detail);
        Assert.StartsWith("10 B - 11/18/2026 9:00", files.Entries[3].Detail);
        Assert.True(files.IsRoot);
        Assert.False(files.ShowListBar);
        Assert.Equal("Files", files.FolderName);
    }

    [Fact]
    public async Task ShowsMegabytesForABigFile()
    {
        Listing(Entry("big.txt", size: 3 * 1024 * 1024));
        FilesViewModel files = Create();

        await files.Load();

        Assert.StartsWith("3 MB", files.Entries.Single().Detail);
    }

    [Fact]
    public async Task SaysSoWhenThereAreNoFiles()
    {
        Listing();
        FilesViewModel files = Create();
        Assert.False(files.IsEmpty);

        await files.Load();

        Assert.True(files.IsEmpty);
    }

    [Fact]
    public async Task OpensAFolderAndStepsBackUpOneLevelAtATime()
    {
        Listing(Entry("a", true), Entry("a/b", true), Entry("a/b/deep.md"), Entry("a/top.md"), Entry("root.md"));
        FilesViewModel files = Create();
        await files.Load();

        files.Entries.Single(entry => entry.Name == "a").OpenCommand.Execute(null);
        Assert.Equal(["b", "top.md"], files.Entries.Select(entry => entry.Name));
        Assert.Equal(("a", true, false), (files.FolderName, files.ShowListBar, files.IsRoot));

        files.Entries.Single(entry => entry.Name == "b").OpenCommand.Execute(null);
        Assert.Equal(["deep.md"], files.Entries.Select(entry => entry.Name));
        Assert.Equal("b", files.FolderName);

        Assert.True(files.GoBack());
        Assert.Equal("a", files.FolderName);
        files.UpCommand.Execute(null);
        Assert.Equal(["a", "root.md"], files.Entries.Select(entry => entry.Name));
        Assert.True(files.IsRoot);
        Assert.False(files.GoBack());
    }

    [Fact]
    public async Task OpensAFileOnItsOwnPageAndReadsIt()
    {
        Listing(Entry("Shopping.md", size: 20));
        Reading("Shopping.md", "# Shopping\n- milk");
        FilesViewModel files = Create();
        await files.Load();

        files.Entries.Single().OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });

        FileViewModel page = files.Page!;
        Assert.Equal(("Shopping.md", "# Shopping\n- milk", true, false), (page.Name, page.Text, page.IsMarkdown, page.IsPlain));
        Assert.False(page.HasNotice);
        Assert.Equal((true, false, false), (files.HasPage, files.IsList, files.IsRoot));
    }

    [Fact]
    public async Task ShowsOtherTextFilesAsTheyAreAndNeverAsMarkdown()
    {
        Listing(Entry("data.txt"), Entry("README.MARKDOWN"));
        Reading("data.txt", "# not markdown");
        Reading("README.MARKDOWN", "# markdown");
        FilesViewModel files = Create();
        await files.Load();

        files.Entries.Single(entry => entry.Name == "data.txt").OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Assert.Equal((false, true), (files.Page!.IsMarkdown, files.Page.IsPlain));

        files.GoBack();
        files.Entries.Single(entry => entry.Name == "README.MARKDOWN").OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Assert.True(files.Page!.IsMarkdown);
    }

    [Fact]
    public async Task TellsWhenAFileCannotBeShownOrOnlyItsStartIs()
    {
        Listing(Entry("picture.png"), Entry("long.txt"));
        Reading("picture.png", string.Empty, isText: false);
        Reading("long.txt", "start", truncated: true);
        FilesViewModel files = Create();
        await files.Load();

        files.Entries.Single(entry => entry.Name == "picture.png").OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Assert.Equal(("This file cannot be shown.", false, false), (files.Page!.Notice, files.Page.IsMarkdown, files.Page.IsPlain));

        files.GoBack();
        files.Entries.Single(entry => entry.Name == "long.txt").OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Assert.Equal("Only the start of this long file is shown.", files.Page!.Notice);
    }

    [Fact]
    public async Task ShowsWhyAFileCouldNotBeRead()
    {
        Listing(Entry("a.md"));
        connection.Setup(item => item.ReadUserFile("a.md", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("That file does not exist any more."));
        FilesViewModel files = Create();
        await files.Load();

        files.Entries.Single().OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });

        Assert.Equal("That file does not exist any more.", files.Page!.Error);
    }

    [Fact]
    public async Task LeavesTheFileWithTheBackStepAndTheBackButtonOfThePage()
    {
        Listing(Entry("a.md"));
        Reading("a.md", "x");
        FilesViewModel files = Create();
        await files.Load();
        files.Entries.Single().OpenCommand.Execute(null);

        Assert.True(files.GoBack());
        Assert.False(files.HasPage);

        files.Entries.Single().OpenCommand.Execute(null);
        files.Page!.BackCommand.Execute(null);

        Assert.True(files.IsList);
    }

    [Fact]
    public async Task FollowsWhatTheServerPushesWithoutLeavingTheFolder()
    {
        Listing(Entry("a", true), Entry("a/one.md"));
        FilesViewModel files = Create();
        await files.Load();
        files.Entries.Single().OpenCommand.Execute(null);

        Push(State(Entry("a", true), Entry("a/one.md"), Entry("a/two.md"), Entry("new.md")));

        Assert.Equal("a", files.FolderName);
        Assert.Equal(["one.md", "two.md"], files.Entries.Select(entry => entry.Name));
    }

    [Fact]
    public async Task GoesUpToTheNearestFolderThatStillExists()
    {
        Listing(Entry("a", true), Entry("a/b", true), Entry("a/b/c.md"));
        FilesViewModel files = Create();
        await files.Load();
        files.Entries.Single().OpenCommand.Execute(null);
        files.Entries.Single().OpenCommand.Execute(null);
        Assert.Equal("b", files.FolderName);

        Push(State(Entry("a", true), Entry("a/x.md")));

        Assert.Equal("a", files.FolderName);
        Assert.Equal(["x.md"], files.Entries.Select(entry => entry.Name));

        Push(State());

        Assert.Equal(("Files", true), (files.FolderName, files.IsRoot));
    }

    [Fact]
    public async Task ReadsTheOpenFileAgainWhenItChangedAndNotesWhenItIsDeleted()
    {
        Listing(Entry("a.md", size: 5, minute: 0));
        Reading("a.md", "old");
        FilesViewModel files = Create();
        await files.Load();
        files.Entries.Single().OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Reading("a.md", "new text");

        Push(State(Entry("a.md", size: 8, minute: 1)));
        await eventually.Be(() => files.Page!.Text == "new text");

        Push(State(Entry("a.md", size: 8, minute: 1)));
        connection.Verify(item => item.ReadUserFile("a.md", It.IsAny<CancellationToken>()), Times.Exactly(2));

        Push(State());
        await eventually.Be(() => files.Page!.IsGone);

        Assert.Equal(("This file was deleted.", "new text"), (files.Page!.Notice, files.Page.Text));
    }

    [Fact]
    public async Task ReadsAFileAgainThatCameBackAfterItWasDeleted()
    {
        Listing(Entry("a.md", size: 3));
        Reading("a.md", "first");
        FilesViewModel files = Create();
        await files.Load();
        files.Entries.Single().OpenCommand.Execute(null);
        await eventually.Be(() => files.Page is { IsLoading: false });
        Push(State());
        await eventually.Be(() => files.Page!.IsGone);
        Reading("a.md", "second");

        Push(State(Entry("a.md", size: 3)));
        await eventually.Be(() => files.Page!.Text == "second");

        Assert.False(files.Page!.IsGone);
    }

    [Fact]
    public async Task MentionsThatTheListWasCutShort()
    {
        connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ReturnsAsync(new UserFilesState { Files = [Entry("a.md")], Truncated = true });
        FilesViewModel files = Create();

        await files.Load();

        Assert.True(files.IsTruncated);
    }

    [Fact]
    public async Task ShowsWhyTheListCouldNotBeRead()
    {
        connection.Setup(item => item.GetUserFiles(It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The server is busy."));
        FilesViewModel files = Create();

        await files.Load();

        Assert.Equal("The server is busy.", files.Error);
    }

    [Fact]
    public void IgnoresOtherEvents()
    {
        FilesViewModel files = Create();

        connection.Raise(item => item.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, Working = true });

        Assert.Empty(files.Entries);
    }
}
