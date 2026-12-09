namespace Markwardt.PersonalAssistant.Client;

/// <summary>
/// The page that shows one file: markdown rendered, any other text as it is.
/// </summary>
internal sealed class FileViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FileViewModel" /> class.
    /// </summary>
    /// <param name="connection">The open connection the file is read from.</param>
    /// <param name="file">The file to show.</param>
    /// <param name="back">Called when the user leaves the page.</param>
    public FileViewModel(IServerConnection connection, UserFile file, Action back)
    {
        this.connection = connection;
        File = file;
        BackCommand = new RelayCommand(back);
    }

    private readonly IServerConnection connection;

    private string text = string.Empty;

    private bool isText = true;

    private bool truncated;

    private bool isLoading = true;

    private bool isGone;

    /// <summary>
    /// Gets the file as the list last showed it.
    /// </summary>
    public UserFile File { get; private set; }

    /// <summary>
    /// Gets the command that leaves the page.
    /// </summary>
    public ICommand BackCommand { get; }

    /// <summary>
    /// Gets the name of the file.
    /// </summary>
    public string Name => File.Name;

    /// <summary>
    /// Gets the text of the file.
    /// </summary>
    public string Text
    {
        get => text;
        private set => Set(ref text, value);
    }

    /// <summary>
    /// Gets a value indicating whether the file is markdown, which is shown rendered.
    /// </summary>
    public bool IsMarkdown => IsText && (File.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || File.Name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gets a value indicating whether the file is text that shows as it is, which is every text file that is not markdown.
    /// </summary>
    public bool IsPlain => IsText && !IsMarkdown;

    /// <summary>
    /// Gets a value indicating whether the file is text; a file with binary content cannot be shown.
    /// </summary>
    public bool IsText
    {
        get => isText;
        private set
        {
            if (Set(ref isText, value))
            {
                Raise(nameof(IsMarkdown));
                Raise(nameof(IsPlain));
                Raise(nameof(Notice));
                Raise(nameof(HasNotice));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether only the start of a long file is shown.
    /// </summary>
    public bool Truncated
    {
        get => truncated;
        private set
        {
            if (Set(ref truncated, value))
            {
                Raise(nameof(Notice));
                Raise(nameof(HasNotice));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the file is being read.
    /// </summary>
    public bool IsLoading
    {
        get => isLoading;
        private set => Set(ref isLoading, value);
    }

    /// <summary>
    /// Gets a value indicating whether the file was removed while it was open.
    /// </summary>
    public bool IsGone
    {
        get => isGone;
        private set
        {
            if (Set(ref isGone, value))
            {
                Raise(nameof(Notice));
                Raise(nameof(HasNotice));
            }
        }
    }

    /// <summary>
    /// Gets what the page says about the file instead of, or besides, its text, or <see langword="null" />.
    /// </summary>
    public string? Notice => isGone ? "This file was deleted." : !isText ? "This file cannot be shown." : truncated ? "Only the start of this long file is shown." : null;

    /// <summary>
    /// Gets a value indicating whether <see cref="Notice" /> is set.
    /// </summary>
    public bool HasNotice => Notice is not null;

    /// <summary>
    /// Reads the file from the server.
    /// </summary>
    /// <returns>A task that completes when the file is shown or the reason it is not.</returns>
    public async Task Load()
    {
        UserFileContent? read = null;
        IsLoading = true;

        if (await Attempt(async () => read = await connection.ReadUserFile(File.Path)) && read is not null)
        {
            Text = read.Text;
            IsText = read.IsText;
            Truncated = read.Truncated;
            IsGone = false;
        }

        IsLoading = false;
    }

    /// <summary>
    /// Takes the newest listing of the file and reads it again when it changed, or notes that it is gone.
    /// </summary>
    /// <param name="current">The file as the newest listing has it, or <see langword="null" /> when the listing no longer has it.</param>
    /// <returns>A task that completes when that is done.</returns>
    public async Task Follow(UserFile? current)
    {
        if (current is null)
        {
            IsGone = true;
            return;
        }

        bool changed = current.Modified != File.Modified || current.Size != File.Size || isGone;
        File = current;

        if (changed)
        {
            await Load();
        }
    }
}
