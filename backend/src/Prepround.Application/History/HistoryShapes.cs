namespace Prepround.Application.History;

// The JSON shapes of a history entry, the same as HistoryEntry of the frontend (spec 3.5). They are stored in the
// jsonb columns of TestResults and returned as they are: only ids and numbers, so nothing depends on the language.

/// <param name="LevelIds">In scale order, as the device kept them.</param>
/// <param name="Topics">Topics that had questions in the test, in the order of the setup.</param>
/// <param name="StackId">The stack the test was started from; null for a custom setup and for entries saved before it was kept.</param>
public sealed record HistorySetup(
    string FieldId,
    IReadOnlyList<string> LevelIds,
    IReadOnlyList<HistorySetupTopic> Topics,
    bool TimerEnabled,
    string? StackId);

public sealed record HistorySetupTopic(string TopicId, int Count);

/// <summary>Result of one topic of a test, counted by the server (spec 3.4).</summary>
public sealed record HistoryTopicScore(string TopicId, int Correct, int Total);

/// <param name="SelectedKeys">Option keys as the device sent them; empty for a question left without an answer.</param>
public sealed record HistoryAnswer(string QuestionId, IReadOnlyList<int> SelectedKeys);
