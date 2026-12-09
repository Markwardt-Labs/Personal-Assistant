namespace Markwardt.PersonalAssistant.Tests.Unit;

public sealed class UserFileServiceTests : IDisposable
{
    public UserFileServiceTests()
    {
        workspace = new(folder.Path);
        Directory.CreateDirectory(workspace.User);
        service = new(workspace, events, log.Object);
    }

    private readonly TempFolder folder = new();

    private readonly AgentWorkspace workspace;

    private readonly EventHub events = new();

    private readonly Mock<ILog> log = new();

    private readonly UserFileService service;

    public void Dispose()
    {
        service.Close();
        folder.Dispose();
    }

    private async Task Write(string relative, string text)
    {
        string path = Path.Combine(workspace.User, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text);
    }

    [Fact]
    public async Task MakesTheUserFolderAndListsNothingInIt()
    {
        UserFilesState state = await service.List(CancellationToken.None);

        Assert.True(Directory.Exists(workspace.User));
        Assert.Empty(state.Files);
        Assert.False(state.Truncated);
    }

    [Fact]
    public async Task ListsFilesAndFoldersAtEveryDepthWithRelativePathsOrderedByPath()
    {
        await Write("b.md", "# B");
        await Write("a/notes.txt", "text");
        await Write("a/deep/c.md", "# C");

        UserFilesState state = await service.List(CancellationToken.None);

        Assert.Equal(["a", "a/deep", "a/deep/c.md", "a/notes.txt", "b.md"], state.Files.Select(file => file.Path));
        Assert.Equal([true, true, false, false, false], state.Files.Select(file => file.IsFolder));
        UserFile notes = state.Files.Single(file => file.Path == "a/notes.txt");
        Assert.Equal(("notes.txt", 4L), (notes.Name, notes.Size));
        Assert.True(notes.Modified > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task LeavesOutHiddenEntriesAndLinks()
    {
        await Write("shown.md", "x");
        await Write(".hidden.md", "x");
        await Write(".git/config", "x");
        await Write("sub/.secret", "x");
        await Write("outside/real.md", "x");
        Directory.CreateDirectory(Path.Combine(folder.Path, "elsewhere"));
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "elsewhere", "private.md"), "private");

        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(workspace.User, "link.md"), Path.Combine(folder.Path, "elsewhere", "private.md"));
            Directory.CreateSymbolicLink(Path.Combine(workspace.User, "linked"), Path.Combine(folder.Path, "elsewhere"));
        }

        UserFilesState state = await service.List(CancellationToken.None);

        Assert.Equal(["outside", "outside/real.md", "shown.md", "sub"], state.Files.Select(file => file.Path));
    }

    [Fact]
    public async Task StopsListingWhenThereAreTooManyEntries()
    {
        for (int number = 0; number < 2001; number++)
        {
            await File.WriteAllTextAsync(Path.Combine(workspace.User, $"f{number}.txt"), string.Empty);
        }

        UserFilesState state = await service.List(CancellationToken.None);

        Assert.Equal(2000, state.Files.Count);
        Assert.True(state.Truncated);
    }

    [Fact]
    public async Task ReadsATextFile()
    {
        await Write("sub/Shopping.md", "# Shopping\n\n- milk\n");

        UserFileContent content = await service.Read("sub/Shopping.md", CancellationToken.None);

        Assert.Equal(("sub/Shopping.md", "# Shopping\n\n- milk\n", true, false), (content.Path, content.Text, content.IsText, content.Truncated));
        Assert.True(content.Modified > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task DropsTheByteOrderMark()
    {
        await File.WriteAllBytesAsync(Path.Combine(workspace.User, "bom.md"), [0xEF, 0xBB, 0xBF, (byte)'h', (byte)'i']);

        Assert.Equal("hi", (await service.Read("bom.md", CancellationToken.None)).Text);
    }

    [Fact]
    public async Task ReadsOnlyTheStartOfAVeryLongFile()
    {
        await Write("long.txt", new string('x', 300 * 1024));

        UserFileContent content = await service.Read("long.txt", CancellationToken.None);

        Assert.True(content.Truncated);
        Assert.Equal(256 * 1024, content.Text.Length);
    }

    [Fact]
    public async Task DoesNotBreakACharacterWhereALongFileIsCut()
    {
        await Write("long.txt", new string('x', (256 * 1024) - 1) + "é" + new string('y', 100));

        UserFileContent content = await service.Read("long.txt", CancellationToken.None);

        Assert.True(content.IsText);
        Assert.True(content.Truncated);
        Assert.DoesNotContain('�', content.Text);
    }

    [Fact]
    public async Task SaysThatABinaryFileIsNotText()
    {
        await File.WriteAllBytesAsync(Path.Combine(workspace.User, "picture.png"), [0x89, 0x50, 0x4E, 0x47, 0, 1, 2]);
        await File.WriteAllBytesAsync(Path.Combine(workspace.User, "latin.txt"), [0xE9, 0xE8]);

        UserFileContent picture = await service.Read("picture.png", CancellationToken.None);
        UserFileContent latin = await service.Read("latin.txt", CancellationToken.None);

        Assert.Equal((false, string.Empty), (picture.IsText, picture.Text));
        Assert.False(latin.IsText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("../secret.txt")]
    [InlineData("sub/../../secret.txt")]
    [InlineData("..\\secret.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("a\0b")]
    public async Task RefusesAPathThatIsNotInsideTheUserFolder(string? path)
    {
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "secret.txt"), "secret");

        await Assert.ThrowsAsync<RequestException>(() => service.Read(path, CancellationToken.None));
    }

    [Fact]
    public async Task RefusesAFolderAndAMissingFile()
    {
        await Write("sub/a.md", "x");

        RequestException folderError = await Assert.ThrowsAsync<RequestException>(() => service.Read("sub", CancellationToken.None));
        RequestException missing = await Assert.ThrowsAsync<RequestException>(() => service.Read("gone.md", CancellationToken.None));

        Assert.Equal("That is a folder, not a file.", folderError.Message);
        Assert.Equal("That file does not exist any more.", missing.Message);
    }

    [Fact]
    public async Task RefusesALinkThatLeadsOutOfTheUserFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(Path.Combine(folder.Path, "elsewhere"));
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "elsewhere", "private.md"), "private");
        File.CreateSymbolicLink(Path.Combine(workspace.User, "link.md"), Path.Combine(folder.Path, "elsewhere", "private.md"));
        Directory.CreateSymbolicLink(Path.Combine(workspace.User, "linked"), Path.Combine(folder.Path, "elsewhere"));

        await Assert.ThrowsAsync<RequestException>(() => service.Read("link.md", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => service.Read("linked/private.md", CancellationToken.None));
    }

    [Fact]
    public async Task PublishesTheListWhenAFileIsAddedChangedAndRemoved()
    {
        await service.Start(CancellationToken.None);
        using IEventSubscription subscription = events.Subscribe();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));

        async Task<UserFilesState> Next(Func<UserFilesState, bool> done)
        {
            await foreach (RemoteEvent remoteEvent in subscription.Events.ReadAllAsync(timeout.Token))
            {
                if (remoteEvent is { Kind: RemoteEventKind.UserFilesChanged, UserFiles: { } state } && done(state))
                {
                    return state;
                }
            }

            throw new InvalidOperationException("No event.");
        }

        await Write("Todo.md", "- one");
        UserFilesState added = await Next(state => state.Files.Any(file => file.Path == "Todo.md"));
        long size = added.Files.Single().Size;

        await Write("Todo.md", "- one\n- two");
        UserFilesState changed = await Next(state => state.Files.Any(file => file.Size > size));

        File.Delete(Path.Combine(workspace.User, "Todo.md"));
        UserFilesState removed = await Next(state => state.Files.Count == 0);

        Assert.Equal(["Todo.md"], added.Files.Select(file => file.Path));
        Assert.Equal(11, changed.Files.Single().Size);
        Assert.Empty(removed.Files);
    }

    [Fact]
    public async Task WatchesOnceEvenWhenStartedTwiceAndNotAfterItWasClosed()
    {
        await service.Start(CancellationToken.None);
        await service.Start(CancellationToken.None);
        service.Close();
        using IEventSubscription subscription = events.Subscribe();

        await service.Start(CancellationToken.None);
        await Write("a.md", "x");
        await Task.Delay(800);

        Assert.False(subscription.Events.TryRead(out _));
    }
}
