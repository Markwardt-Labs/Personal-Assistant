namespace Markwardt.PersonalAssistant.Server;

/// <summary>
/// What the AI answers when it lists the mail of one stretch of time: the messages, or why it could not read the mail.
/// </summary>
internal sealed record MailFetchResult
{
    /// <summary>
    /// Gets the messages of the stretch, newest first, each once.
    /// </summary>
    public required IReadOnlyList<MailSummary> Messages { get; init; }

    /// <summary>
    /// Gets one sentence that says what is wrong when the Gmail tools are missing or fail, or <see langword="null" /> when the mail was read.
    /// </summary>
    public string? Problem { get; init; }
}
