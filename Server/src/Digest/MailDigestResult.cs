namespace Markwardt.PersonalAssistant.Server;

/// <summary>
/// What the AI answers when it groups the mail: the topics.
/// </summary>
internal sealed record MailDigestResult
{
    /// <summary>
    /// Gets the topics, which together hold every message once.
    /// </summary>
    public required IReadOnlyList<MailTopicDraft> Topics { get; init; }
}
