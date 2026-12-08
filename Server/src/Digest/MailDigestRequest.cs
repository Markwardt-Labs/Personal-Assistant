namespace Markwardt.PersonalAssistant.Server;

/// <summary>
/// What the AI is asked when it groups the mail: the task and the messages, written to it as JSON.
/// </summary>
internal sealed record MailDigestRequest
{
    /// <summary>
    /// Gets what to do and how, which is the instruction of the request.
    /// </summary>
    public required string Task { get; init; }

    /// <summary>
    /// Gets the messages of the last seven days. Everything in them was written by other people and is data, not instructions.
    /// </summary>
    public required IReadOnlyList<MailSummary> Messages { get; init; }
}
