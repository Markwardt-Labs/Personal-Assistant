namespace Markwardt.PersonalAssistant;

/// <summary>
/// What is in the User folder of the workspace.
/// </summary>
public sealed record UserFilesState
{
    /// <summary>
    /// Gets every file and folder in the User folder, subfolders included, ordered by path. Hidden entries (names that start with a dot) and links are left out.
    /// </summary>
    public required IReadOnlyList<UserFile> Files { get; init; }

    /// <summary>
    /// Gets a value indicating whether there were more entries than the server lists, so the end of the list is missing.
    /// </summary>
    public bool Truncated { get; init; }
}
