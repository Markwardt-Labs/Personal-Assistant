namespace Markwardt.PersonalAssistant;

/// <summary>
/// A file or a folder in the User folder of the workspace, the files the assistant keeps for the user.
/// </summary>
public sealed record UserFile
{
    /// <summary>
    /// Gets the path relative to the User folder, with <c>/</c> between the names.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the name, which is the last part of the path.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is a folder.
    /// </summary>
    public bool IsFolder { get; init; }

    /// <summary>
    /// Gets the size of a file in bytes, or zero for a folder.
    /// </summary>
    public long Size { get; init; }

    /// <summary>
    /// Gets when the file or folder was last changed.
    /// </summary>
    public required DateTimeOffset Modified { get; init; }
}
