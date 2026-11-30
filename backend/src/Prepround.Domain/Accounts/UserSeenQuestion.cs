namespace Prepround.Domain.Accounts;

/// <summary>
/// A question the user has already met. No foreign key to questions: ids are stable and a deactivated question
/// stays seen (ADR 007, section 3).
/// </summary>
public sealed class UserSeenQuestion
{
    public UserSeenQuestion(Guid userId, string questionId)
    {
        UserId = userId;
        QuestionId = questionId;
    }

    public Guid UserId { get; private set; }

    public string QuestionId { get; private set; }
}
