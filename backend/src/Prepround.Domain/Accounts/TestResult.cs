namespace Prepround.Domain.Accounts;

/// <summary>A finished test kept in the account (ADR 007, section 3).</summary>
/// <remarks>
/// <see cref="ClientId"/> is the device's history id: the page id and the key that makes uploads idempotent per user.
/// There is no foreign key to questions or fields: content is deactivated, never deleted, and history stays.
/// </remarks>
public sealed class TestResult
{
    /// <param name="setup">JSON of the test setup, stored as jsonb.</param>
    /// <param name="topics">JSON of the per-topic breakdown, stored as jsonb.</param>
    /// <param name="answers">JSON of the answers, stored as jsonb.</param>
    public TestResult(
        Guid userId,
        long clientId,
        DateTimeOffset finishedAt,
        string fieldId,
        string setup,
        int correct,
        int total,
        int percent,
        long elapsedMs,
        string topics,
        string answers,
        DateTimeOffset createdAt)
    {
        UserId = userId;
        ClientId = clientId;
        FinishedAt = finishedAt;
        FieldId = fieldId;
        Setup = setup;
        Correct = correct;
        Total = total;
        Percent = percent;
        ElapsedMs = elapsedMs;
        Topics = topics;
        Answers = answers;
        CreatedAt = createdAt;
    }

    /// <summary>Database identity; clients use <see cref="ClientId"/> instead.</summary>
    public long Id { get; private set; }

    public Guid UserId { get; private set; }

    public long ClientId { get; private set; }

    public DateTimeOffset FinishedAt { get; private set; }

    public string FieldId { get; private set; }

    public string Setup { get; private set; }

    public int Correct { get; private set; }

    public int Total { get; private set; }

    public int Percent { get; private set; }

    public long ElapsedMs { get; private set; }

    public string Topics { get; private set; }

    public string Answers { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
