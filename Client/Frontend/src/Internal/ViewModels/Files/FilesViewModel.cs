namespace Markwardt.PersonalAssistant.Client;

/// <summary>
/// The files tab: the User folder of the workspace, which holds the files the assistant made, changed or deleted because the user asked it to. It lists one folder at a time, opens folders and shows files (markdown rendered), follows what the server pushes when anything in the folder changes, and never changes a file itself.
/// </summary>
internal sealed class FilesViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FilesViewModel" /> class.
    /// </summary>
    /// <param name="connection">The open connection, whose events about the User folder the tab follows.</param>
    /// <param name="culture">The culture dates and sizes are written in, or <see langword="null" /> for the current one.</param>
    public FilesViewModel(IServerConnection connection, CultureInfo? culture = null)
    {
        this.connection = connection;
        this.culture = culture ?? CultureInfo.CurrentCulture;
        UpCommand = new RelayCommand(() => GoBack());
        connection.EventReceived += Receive;
    }

    private readonly IServerConnection connection;

    private readonly CultureInfo culture;

    private UserFilesState? state;

    private string folder = string.Empty;

    private FileViewModel? page;

    /// <summary>
    /// Gets the entries of the folder that is open: folders first, then files, each by name.
    /// </summary>
    public ObservableCollection<FileEntryViewModel> Entries { get; } = [];

    /// <summary>
    /// Gets the command that goes up one folder, or leaves the file that is open.
    /// </summary>
    public ICommand UpCommand { get; }

    /// <summary>
    /// Gets the page of the file that is open, or <see langword="null" /> while the list shows.
    /// </summary>
    public FileViewModel? Page
    {
        get => page;
        private set
        {
            if (Set(ref page, value))
            {
                Raise(nameof(HasPage));
                Raise(nameof(IsList));
                Raise(nameof(IsRoot));
                Raise(nameof(ShowListBar));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a file is open.
    /// </summary>
    public bool HasPage => page is not null;

    /// <summary>
    /// Gets a value indicating whether the list shows.
    /// </summary>
    public bool IsList => page is null;

    /// <summary>
    /// Gets a value indicating whether the top level of the list shows, which has no bar of its own: the bar of the home screen is over it.
    /// </summary>
    public bool IsRoot => page is null && folder.Length == 0;

    /// <summary>
    /// Gets a value indicating whether the list shows a folder below the top level, which has a bar with the way back.
    /// </summary>
    public bool ShowListBar => page is null && folder.Length > 0;

    /// <summary>
    /// Gets the name of the folder that is open.
    /// </summary>
    public string FolderName => folder.Length == 0 ? "Files" : folder[(folder.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Gets a value indicating whether the folder that is open has nothing in it.
    /// </summary>
    public bool IsEmpty => state is not null && Entries.Count == 0;

    /// <summary>
    /// Gets a value indicating whether the server left out files because there were too many.
    /// </summary>
    public bool IsTruncated => state?.Truncated == true;

    /// <summary>
    /// Reads the files from the server.
    /// </summary>
    /// <returns>A task that completes when they are shown.</returns>
    public async Task Load()
    {
        UserFilesState? read = null;

        if (await Attempt(async () => read = await connection.GetUserFiles()) && read is not null)
        {
            Apply(read);
        }
    }

    /// <summary>
    /// Steps back: leaves the file that is open, or goes up one folder.
    /// </summary>
    /// <returns><see langword="true" /> if there was something to leave.</returns>
    public bool GoBack()
    {
        if (page is not null)
        {
            Page = null;
            return true;
        }

        if (folder.Length > 0)
        {
            Show(folder.Contains('/') ? folder[..folder.LastIndexOf('/')] : string.Empty);
            return true;
        }

        return false;
    }

    private void Receive(RemoteEvent remoteEvent)
    {
        if (remoteEvent is { Kind: RemoteEventKind.UserFilesChanged, UserFiles: { } changed })
        {
            Apply(changed);
        }
    }

    private void Apply(UserFilesState current)
    {
        state = current;

        while (folder.Length > 0 && !current.Files.Any(file => file.IsFolder && file.Path == folder))
        {
            folder = folder.Contains('/') ? folder[..folder.LastIndexOf('/')] : string.Empty;
        }

        if (page is not null)
        {
            _ = page.Follow(current.Files.FirstOrDefault(file => !file.IsFolder && file.Path == page.File.Path));
        }

        Show(folder);
    }

    private void Show(string path)
    {
        folder = path;
        Entries.Clear();
        UserFile[] direct = [.. (state?.Files ?? []).Where(file => Parent(file.Path) == folder)];

        foreach (UserFile file in direct.OrderByDescending(file => file.IsFolder).ThenBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Entries.Add(new FileEntryViewModel(file, file.IsFolder ? (state?.Files ?? []).Count(child => Parent(child.Path) == file.Path) : 0, Open, culture));
        }

        Raise(nameof(FolderName));
        Raise(nameof(IsEmpty));
        Raise(nameof(IsTruncated));
        Raise(nameof(IsRoot));
        Raise(nameof(ShowListBar));
    }

    private string Parent(string path)
        => path.Contains('/') ? path[..path.LastIndexOf('/')] : string.Empty;

    private void Open(FileEntryViewModel entry)
    {
        if (entry.IsFolder)
        {
            Show(entry.File.Path);
            return;
        }

        FileViewModel opened = new(connection, entry.File, () => Page = null);
        Page = opened;
        _ = opened.Load();
    }
}
