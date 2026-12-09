namespace Markwardt.PersonalAssistant;

/// <summary>
/// One file of the User folder, read for showing.
/// </summary>
public sealed record UserFileContent
{
    /// <summary>
    /// Gets the path relative to the User folder, with <c>/</c> between the names.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the text of the file, which is empty when <see cref="IsText" /> is <see langword="false" />.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether the file is text that can be shown. A file with binary content is not.
    /// </summary>
    public bool IsText { get; init; }

    /// <summary>
    /// Gets a value indicating whether the file is longer than the server reads, so <see cref="Text" /> is only its start.
    /// </summary>
    public bool Truncated { get; init; }

    /// <summary>
    /// Gets when the file was last changed.
    /// </summary>
    public required DateTimeOffset Modified { get; init; }
}
