namespace Markwardt.PersonalAssistant.Client;

/// <summary>
/// One row of the list of files: a folder to open or a file to read.
/// </summary>
internal sealed class FileEntryViewModel
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FileEntryViewModel" /> class.
    /// </summary>
    /// <param name="file">The file or folder.</param>
    /// <param name="children">How many entries a folder holds directly; ignored for a file.</param>
    /// <param name="open">Called when the user taps the row.</param>
    /// <param name="culture">The culture dates and sizes are written in.</param>
    public FileEntryViewModel(UserFile file, int children, Action<FileEntryViewModel> open, CultureInfo culture)
    {
        File = file;
        Detail = file.IsFolder ? (children == 1 ? "1 item" : $"{children} items") : $"{Size(file.Size, culture)} - {file.Modified.ToLocalTime().ToString("g", culture)}";
        OpenCommand = new RelayCommand(() => open(this));
    }

    /// <summary>
    /// Gets the file or folder.
    /// </summary>
    public UserFile File { get; }

    /// <summary>
    /// Gets the command that opens the folder or the file.
    /// </summary>
    public ICommand OpenCommand { get; }

    /// <summary>
    /// Gets the name.
    /// </summary>
    public string Name => File.Name;

    /// <summary>
    /// Gets a value indicating whether this is a folder.
    /// </summary>
    public bool IsFolder => File.IsFolder;

    /// <summary>
    /// Gets a value indicating whether this is a file.
    /// </summary>
    public bool IsFile => !File.IsFolder;

    /// <summary>
    /// Gets what is under the name: the number of items of a folder, or the size and the time a file changed.
    /// </summary>
    public string Detail { get; }

    private string Size(long bytes, CultureInfo culture)
        => bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{(bytes / 1024.0).ToString("0.#", culture)} KB",
            _ => $"{(bytes / 1024.0 / 1024.0).ToString("0.#", culture)} MB",
        };
}
