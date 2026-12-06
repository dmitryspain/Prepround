using Prepround.Domain.Shared;

namespace Prepround.Domain.Suggestions;

/// <summary>
/// A question suggested by a signed-in person, kept apart from the catalog until an author rewrites it into YAML
/// (ADR 009, section 1). Deleting the user keeps their suggestions but anonymizes them (ADR 009, section 4).
/// </summary>
/// <remarks>
/// <see cref="TopicId"/> and <see cref="LevelId"/> have no foreign keys: catalog entries get deactivated and the
/// suggestion must outlive that. Every status change that owes the person a letter sets <see cref="MailPending"/>;
/// the email stays until the last letter (rejected or published) is sent, or until the account is deleted and the
/// suggestion is anonymized (ADR 009, section 4).
/// </remarks>
public sealed class QuestionSuggestion
{
    public QuestionSuggestion(
        Guid id,
        Guid userId,
        string topicId,
        string levelId,
        string language,
        SuggestionPayload payload,
        string email,
        DateTimeOffset createdAt)
        : this(id, (Guid?)userId, topicId, levelId, language, payload, email, createdAt)
    {
    }

    // EF Core binds a constructor by property type; an anonymized suggestion has no user.
    private QuestionSuggestion(
        Guid id,
        Guid? userId,
        string topicId,
        string levelId,
        string language,
        SuggestionPayload payload,
        string? email,
        DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        TopicId = topicId;
        LevelId = levelId;
        Language = language;
        Payload = payload;
        Status = SuggestionStatuses.Pending;
        Email = email;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>The author; null once the account is deleted.</summary>
    public Guid? UserId { get; private set; }

    public string TopicId { get; private set; }

    public string LevelId { get; private set; }

    /// <summary>The language the person wrote in (uk | en); letters go out in it.</summary>
    public string Language { get; private set; }

    public SuggestionPayload Payload { get; private set; }

    /// <summary>One of <see cref="SuggestionStatuses.All"/>.</summary>
    public string Status { get; private set; }

    /// <summary>Verified Google email; null once the last letter is sent.</summary>
    public string? Email { get; private set; }

    /// <summary>The status whose letter is owed, or null when nothing is owed.</summary>
    public string? MailPending { get; private set; }

    /// <summary>One of <see cref="RejectReasons.All"/> when <see cref="Status"/> is rejected.</summary>
    public string? RejectReason { get; private set; }

    /// <summary>Optional note for the person, sent with the rejection.</summary>
    public string? ReviewNote { get; private set; }

    /// <summary>The catalog question written from this suggestion.</summary>
    public string? PublishedQuestionId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>pending → approved: the question is fine by content, publishing comes later.</summary>
    public Result Approve(DateTimeOffset at)
    {
        if (Status != SuggestionStatuses.Pending)
        {
            return Result.Failure(SuggestionErrors.InvalidTransition);
        }

        Status = SuggestionStatuses.Approved;
        ReviewedAt = at;
        MailPending = OwedLetter(SuggestionStatuses.Approved);
        return Result.Success();
    }

    /// <summary>pending | approved → rejected; an approved one is rejected when the fact-check finds a problem.</summary>
    public Result Reject(string reason, string? note, DateTimeOffset at)
    {
        if (Status != SuggestionStatuses.Pending && Status != SuggestionStatuses.Approved)
        {
            return Result.Failure(SuggestionErrors.InvalidTransition);
        }

        if (!RejectReasons.All.Contains(reason))
        {
            return Result.Failure(SuggestionErrors.InvalidReason);
        }

        Status = SuggestionStatuses.Rejected;
        RejectReason = reason;
        ReviewNote = note;
        ReviewedAt = at;
        MailPending = OwedLetter(SuggestionStatuses.Rejected);
        return Result.Success();
    }

    /// <summary>approved → published; the caller checks that the question is already active in the catalog.</summary>
    public Result Publish(string questionId, DateTimeOffset at)
    {
        if (Status != SuggestionStatuses.Approved)
        {
            return Result.Failure(SuggestionErrors.InvalidTransition);
        }

        Status = SuggestionStatuses.Published;
        PublishedQuestionId = questionId;
        PublishedAt = at;
        MailPending = OwedLetter(SuggestionStatuses.Published);
        return Result.Success();
    }

    /// <summary>Records that the owed letter went out; after the final one the email is no longer needed.</summary>
    public Result MarkMailSent()
    {
        if (MailPending is null)
        {
            return Result.Failure(SuggestionErrors.NothingToNotify);
        }

        MailPending = null;
        if (Status is SuggestionStatuses.Rejected or SuggestionStatuses.Published)
        {
            Email = null;
        }

        return Result.Success();
    }

    /// <summary>
    /// The account is being deleted: the suggestion stays, but nothing links it to the person any more and no letter
    /// is owed (ADR 009, section 4). Status, text and review stay as they are.
    /// </summary>
    public void Anonymize()
    {
        UserId = null;
        Email = null;
        MailPending = null;
    }

    // Without an email there is nobody to write to: the transition still happens, the letter is not owed.
    private string? OwedLetter(string status) => Email is null ? null : status;
}
