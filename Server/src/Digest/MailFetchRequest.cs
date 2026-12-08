namespace Markwardt.PersonalAssistant.Server;

/// <summary>
/// What the AI is asked when it lists the mail of one stretch of time: the task, the Gmail search and the most messages to list, written to it as JSON.
/// </summary>
internal sealed record MailFetchRequest
{
    /// <summary>
    /// Gets what to do and how, which is the instruction of the request.
    /// </summary>
    public required string Task { get; init; }

    /// <summary>
    /// Gets the Gmail search that finds the mail of the stretch.
    /// </summary>
    public required string Query { get; init; }

    /// <summary>
    /// Gets the most messages to list.
    /// </summary>
    public required int Limit { get; init; }
}
