using Prepround.Domain.Catalog;

namespace Prepround.Application.History;

/// <summary>
/// Grading of spec 3.3 on the server, the same rules as <c>grading.ts</c> of the frontend; both repos test the same cases
/// (ADR 007, section 6). The server counts the score itself, so what a client claims is never stored.
/// </summary>
public static class ResultGrading
{
    /// <summary>
    /// The selected keys must match the correct ones exactly: one for <c>single</c>, the whole set for <c>multiple</c>,
    /// so a subset or a superset is wrong. No answer is wrong.
    /// </summary>
    public static bool IsCorrect(IReadOnlyList<QuestionOption> options, IReadOnlyCollection<int> selectedKeys)
    {
        var selected = selectedKeys.ToHashSet();
        var correct = Enumerable.Range(0, options.Count).Where(key => options[key].IsCorrect).ToList();
        return selected.Count > 0 && selected.Count == correct.Count && correct.All(selected.Contains);
    }

    /// <summary>
    /// <c>correct / total</c> in percent, half rounded up like <c>Math.round</c> of JavaScript (12.5 → 13), not to even;
    /// in integers, so no floating-point edge differs from the frontend. 0 for an empty test.
    /// </summary>
    public static int Percent(int correct, int total) =>
        total <= 0 ? 0 : (int)((200L * correct + total) / (2L * total));

    /// <summary>
    /// Correct answers by topic, weakest first, as <c>breakdownByTopic</c>: ordered by the exact share of correct
    /// answers, ties keep the order of <paramref name="topicOrder"/>; a topic missing from it goes after the others in
    /// the order it first appears in the test. Only topics with questions are listed.
    /// </summary>
    /// <param name="graded">Every question of the test in test order: its topic and whether it was answered correctly.</param>
    public static IReadOnlyList<HistoryTopicScore> BreakdownByTopic(
        IReadOnlyList<(string TopicId, bool IsCorrect)> graded,
        IReadOnlyList<string> topicOrder)
    {
        var order = new List<string>();
        var counts = new Dictionary<string, (int Correct, int Total)>(StringComparer.Ordinal);
        foreach (var topicId in topicOrder.Concat(graded.Select(question => question.TopicId)))
        {
            if (counts.TryAdd(topicId, (0, 0)))
            {
                order.Add(topicId);
            }
        }

        foreach (var (topicId, isCorrect) in graded)
        {
            var (correct, total) = counts[topicId];
            counts[topicId] = (correct + (isCorrect ? 1 : 0), total + 1);
        }

        // OrderBy is stable, so ties keep the order built above; cross-multiplied, so 33 of 100 sorts before 1 of 3.
        return order
            .Select(topicId => new HistoryTopicScore(topicId, counts[topicId].Correct, counts[topicId].Total))
            .Where(topic => topic.Total > 0)
            .OrderBy(topic => topic, Comparer<HistoryTopicScore>.Create(
                (left, right) => ((long)left.Correct * right.Total).CompareTo((long)right.Correct * left.Total)))
            .ToList();
    }
}
