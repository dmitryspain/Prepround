using Prepround.Application.History;
using Prepround.Domain.Catalog;

namespace Prepround.Tests.History;

/// <summary>
/// Server grading of spec 3.3 (ADR 007, section 6). The cases are the same as in
/// <c>PreproundWeb/src/app/core/grading.spec.ts</c>, so both copies of the rules are held to one list.
/// </summary>
public class ResultGradingTests
{
    /// <summary>Four options in file order; the keys of <paramref name="correctKeys"/> are the correct ones.</summary>
    private static IReadOnlyList<QuestionOption> Options(params int[] correctKeys) =>
        Enumerable.Range(0, 4).Select(key => new QuestionOption($"o{key}", correctKeys.Contains(key))).ToList();

    private static readonly IReadOnlyList<QuestionOption> Single = Options(3);
    private static readonly IReadOnlyList<QuestionOption> Multiple = Options(0, 3);

    [Fact]
    public void Single_the_correct_option_is_right_any_other_is_wrong()
    {
        Assert.True(ResultGrading.IsCorrect(Single, [3]));
        Assert.False(ResultGrading.IsCorrect(Single, [0]));
        Assert.False(ResultGrading.IsCorrect(Single, [2]));
    }

    [Fact]
    public void Multiple_only_the_exact_set_is_right_whatever_the_order()
    {
        Assert.True(ResultGrading.IsCorrect(Multiple, [0, 3]));
        Assert.True(ResultGrading.IsCorrect(Multiple, [3, 0]));
    }

    [Fact]
    public void Multiple_a_subset_is_wrong()
    {
        Assert.False(ResultGrading.IsCorrect(Multiple, [0]));
        Assert.False(ResultGrading.IsCorrect(Multiple, [3]));
    }

    [Fact]
    public void Multiple_a_superset_is_wrong()
    {
        Assert.False(ResultGrading.IsCorrect(Multiple, [0, 3, 1]));
        Assert.False(ResultGrading.IsCorrect(Multiple, [2, 0, 3, 1]));
    }

    [Fact]
    public void Multiple_the_same_number_of_options_but_another_set_is_wrong()
    {
        Assert.False(ResultGrading.IsCorrect(Multiple, [0, 1]));
    }

    [Fact]
    public void No_answer_is_wrong_for_both_types()
    {
        Assert.False(ResultGrading.IsCorrect(Single, []));
        Assert.False(ResultGrading.IsCorrect(Multiple, []));
    }

    [Theory]
    [InlineData(2, 3, 67)]
    [InlineData(1, 3, 33)]
    [InlineData(1, 2, 50)]
    // Half up as Math.round of JavaScript, not to even as Math.Round of .NET (12.5 → 13, 62.5 → 63).
    [InlineData(1, 8, 13)]
    [InlineData(5, 8, 63)]
    [InlineData(0, 10, 0)]
    [InlineData(2, 2, 100)]
    [InlineData(0, 0, 0)]
    public void Percent_rounds_like_grading_ts(int correct, int total, int percent)
    {
        Assert.Equal(percent, ResultGrading.Percent(correct, total));
    }

    [Fact]
    public void Percent_matches_javascript_math_round_for_every_test_size()
    {
        for (var total = 1; total <= 100; total++)
        {
            for (var correct = 0; correct <= total; correct++)
            {
                // Math.round(x) in JavaScript is floor(x + 0.5); x = correct * 100 / total as a double, as in grading.ts.
                var expected = (int)Math.Floor(correct * 100.0 / total + 0.5);
                Assert.Equal(expected, ResultGrading.Percent(correct, total));
            }
        }
    }

    [Fact]
    public void Breakdown_counts_per_topic_and_orders_weakest_first()
    {
        // a: 2/2, b: 0/2, c: 1/2 in mixed test order.
        var graded = new List<(string, bool)> { ("a", true), ("b", false), ("c", true), ("a", true), ("b", false), ("c", false) };

        var topics = ResultGrading.BreakdownByTopic(graded, ["a", "b", "c"]);

        Assert.Equal(
            [new HistoryTopicScore("b", 0, 2), new HistoryTopicScore("c", 1, 2), new HistoryTopicScore("a", 2, 2)],
            topics);
    }

    [Fact]
    public void Breakdown_ties_keep_the_setup_order_even_for_equal_shares_of_different_sizes()
    {
        // x: 2 of 4, y: 1 of 2 — the same share; the setup lists y first.
        var graded = new List<(string, bool)>
            { ("x", true), ("x", true), ("x", false), ("x", false), ("y", true), ("y", false) };

        Assert.Equal(["y", "x"], ResultGrading.BreakdownByTopic(graded, ["y", "x"]).Select(topic => topic.TopicId));
        Assert.Equal(["x", "y"], ResultGrading.BreakdownByTopic(graded, ["x", "y"]).Select(topic => topic.TopicId));
    }

    [Fact]
    public void Breakdown_drops_setup_topics_without_questions_and_puts_unlisted_topics_after_in_order_of_appearance()
    {
        var graded = new List<(string, bool)> { ("z", false), ("a", false), ("q", false) };

        var topics = ResultGrading.BreakdownByTopic(graded, ["inactive", "a"]);

        Assert.Equal(["a", "z", "q"], topics.Select(topic => topic.TopicId));
        Assert.All(topics, topic => Assert.Equal((0, 1), (topic.Correct, topic.Total)));
    }

    [Fact]
    public void Breakdown_cross_multiplies_so_33_of_100_is_weaker_than_1_of_3()
    {
        var graded = Enumerable.Range(0, 100).Select(index => ("big", index < 33))
            .Concat([("small", true), ("small", false), ("small", false)])
            .ToList();

        Assert.Equal(["big", "small"], ResultGrading.BreakdownByTopic(graded, ["small", "big"]).Select(topic => topic.TopicId));
    }
}
