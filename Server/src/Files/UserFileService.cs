namespace Markwardt.PersonalAssistant.Server;

/// <summary>
/// Lets the client see the User folder of the workspace: lists it, reads its files, and tells every client when anything in it changes, whoever changed it.
/// </summary>
internal interface IUserFileService
{
    /// <summary>
    /// Lists everything in the User folder, subfolders included.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The files and folders.</returns>
    Task<UserFilesState> List(CancellationToken cancellation = default);

    /// <summary>
    /// Reads one file of the User folder.
    /// </summary>
    /// <param name="path">The path relative to the User folder.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The file; its text is empty and <see cref="UserFileContent.IsText" /> false when it is not text.</returns>
    /// <exception cref="RequestException">The path is not a file inside the User folder.</exception>
    Task<UserFileContent> Read(string? path, CancellationToken cancellation = default);

    /// <summary>
    /// Starts watching the User folder and publishing its changes.
    /// </summary>
    /// <param name="cancellation">Stops watching when cancelled.</param>
    /// <returns>A task that completes once the folder is being watched, or once it is clear that it cannot be; a failure is logged and never thrown.</returns>
    Task Start(CancellationToken cancellation = default);

    /// <summary>
    /// Stops watching.
    /// </summary>
    void Close();
}

/// <inheritdoc />
internal sealed class UserFileService(IAgentWorkspace workspace, IEventHub events, ILog log) : IUserFileService
{
    private readonly int listLimit = 2000;

    private readonly int readLimit = 256 * 1024;

    private readonly int sniffLimit = 8192;

    private readonly TimeSpan settle = TimeSpan.FromMilliseconds(400);

    private readonly Lock gate = new();

    private FileSystemWatcher? watcher;

    private Timer? timer;

    private bool closed;

    /// <inheritdoc />
    public async Task<UserFilesState> List(CancellationToken cancellation = default)
    {
        await workspace.Prepare(cancellation);
        DirectoryInfo root = new(workspace.User);
        EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        List<UserFile> files = [];
        bool truncated = false;

        foreach (FileSystemInfo info in root.EnumerateFileSystemInfos("*", options))
        {
            string path = Relative(root, info);

            if (path.Split('/').Any(part => part.StartsWith('.')))
            {
                continue;
            }

            if (files.Count >= listLimit)
            {
                truncated = true;
                break;
            }

            files.Add(new() { Path = path, Name = info.Name, IsFolder = info is DirectoryInfo, Size = info is FileInfo file ? file.Length : 0, Modified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) });
        }

        return new() { Files = [.. files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)], Truncated = truncated };
    }

    /// <inheritdoc />
    public async Task<UserFileContent> Read(string? path, CancellationToken cancellation = default)
    {
        await workspace.Prepare(cancellation);
        FileInfo file = Resolve(path);
        byte[] buffer = new byte[readLimit + 1];
        int count = 0;

        await using (FileStream stream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            int read;

            while (count < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(count), cancellation)) > 0)
            {
                count += read;
            }
        }

        bool truncated = count > readLimit;
        count = Math.Min(count, readLimit);
        string relative = Relative(new(workspace.User), file);
        DateTimeOffset modified = new(file.LastWriteTimeUtc, TimeSpan.Zero);
        string? text = Decode(buffer.AsSpan(0, count), truncated);

        return text is null
            ? new() { Path = relative, Text = string.Empty, IsText = false, Modified = modified }
            : new() { Path = relative, Text = text, IsText = true, Truncated = truncated, Modified = modified };
    }

    /// <inheritdoc />
    public async Task Start(CancellationToken cancellation = default)
    {
        try
        {
            await workspace.Prepare(cancellation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Error("The User folder could not be made", exception);
            return;
        }

        lock (gate)
        {
            if (closed || watcher is not null)
            {
                return;
            }

            try
            {
                timer = new Timer(_ => _ = Publish(), null, Timeout.Infinite, Timeout.Infinite);
                watcher = new FileSystemWatcher(workspace.User) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                watcher.Created += (_, _) => Changed();
                watcher.Changed += (_, _) => Changed();
                watcher.Deleted += (_, _) => Changed();
                watcher.Renamed += (_, _) => Changed();
                watcher.Error += (_, args) => log.Error("The User folder could not be watched any longer", args.GetException());
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                log.Error("The User folder cannot be watched, so the Files tab only updates when it is opened", exception);
                watcher?.Dispose();
                watcher = null;
            }
        }
    }

    /// <inheritdoc />
    public void Close()
    {
        lock (gate)
        {
            closed = true;
            watcher?.Dispose();
            watcher = null;
            timer?.Dispose();
            timer = null;
        }
    }

    private string Relative(DirectoryInfo root, FileSystemInfo info)
        => System.IO.Path.GetRelativePath(root.FullName, info.FullName).Replace('\\', '/');

    private void Changed()
    {
        lock (gate)
        {
            timer?.Change(settle, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task Publish()
    {
        try
        {
            events.Publish(new() { Kind = RemoteEventKind.UserFilesChanged, UserFiles = await List() });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            log.Error("The files of the User folder could not be listed", exception);
        }
    }

    private FileInfo Resolve(string? path)
    {
        string root = System.IO.Path.GetFullPath(workspace.User);
        string[] parts = (path ?? string.Empty).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0 || parts.Any(part => part is "." or ".." || part.Contains('\0')) || System.IO.Path.IsPathRooted(path!))
        {
            throw new RequestException("That file is not in the User folder.");
        }

        string current = root;

        foreach (string part in parts)
        {
            current = System.IO.Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);

            if (info.LinkTarget is not null)
            {
                throw new RequestException("That file is not in the User folder.");
            }
        }

        if (Directory.Exists(current))
        {
            throw new RequestException("That is a folder, not a file.");
        }

        if (!File.Exists(current))
        {
            throw new RequestException("That file does not exist any more.");
        }

        return new FileInfo(current);
    }

    private string? Decode(ReadOnlySpan<byte> bytes, bool truncated)
    {
        if (bytes[..Math.Min(bytes.Length, sniffLimit)].Contains((byte)0))
        {
            return null;
        }

        UTF8Encoding strict = new(false, true);

        for (int cut = 0; cut <= (truncated ? 3 : 0) && cut <= bytes.Length; cut++)
        {
            try
            {
                string text = strict.GetString(bytes[..^cut]);
                return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
            }
            catch (DecoderFallbackException)
            {
            }
        }

        return null;
    }
}
