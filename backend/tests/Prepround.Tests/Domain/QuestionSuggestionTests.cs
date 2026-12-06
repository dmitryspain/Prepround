using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Tests.Domain;

/// <summary>PRP-073: the suggestion state machine follows the transition table of ADR 009, section 6.</summary>
public class QuestionSuggestionTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reviewed = Created.AddHours(1);

    [Fact]
    public void New_suggestion_is_pending_with_email_and_owes_no_letter()
    {
        var suggestion = New();

        Assert.Equal(SuggestionStatuses.Pending, suggestion.Status);
        Assert.Equal("person@example.com", suggestion.Email);
        Assert.Null(suggestion.MailPending);
        Assert.Null(suggestion.ReviewedAt);
    }

    [Fact]
    public void Pending_to_approved_succeeds_and_owes_the_approved_letter()
    {
        var suggestion = New();

        var result = suggestion.Approve(Reviewed);

        Assert.True(result.IsSuccess);
        Assert.Equal(SuggestionStatuses.Approved, suggestion.Status);
        Assert.Equal(SuggestionStatuses.Approved, suggestion.MailPending);
        Assert.Equal(Reviewed, suggestion.ReviewedAt);
    }

    [Theory]
    [InlineData(SuggestionStatuses.Pending)]
    [InlineData(SuggestionStatuses.Approved)]
    public void Pending_or_approved_to_rejected_succeeds_with_reason_and_note(string from)
    {
        var suggestion = In(from);

        var result = suggestion.Reject(RejectReasons.Duplicate, "Вже є sql-012.", Reviewed);

        Assert.True(result.IsSuccess);
        Assert.Equal(SuggestionStatuses.Rejected, suggestion.Status);
        Assert.Equal(RejectReasons.Duplicate, suggestion.RejectReason);
        Assert.Equal("Вже є sql-012.", suggestion.ReviewNote);
        Assert.Equal(SuggestionStatuses.Rejected, suggestion.MailPending);
    }

    [Fact]
    public void Approved_to_published_succeeds_and_keeps_the_question_id()
    {
        var suggestion = In(SuggestionStatuses.Approved);

        var result = suggestion.Publish("sql-125", Reviewed);

        Assert.True(result.IsSuccess);
        Assert.Equal(SuggestionStatuses.Published, suggestion.Status);
        Assert.Equal("sql-125", suggestion.PublishedQuestionId);
        Assert.Equal(Reviewed, suggestion.PublishedAt);
        Assert.Equal(SuggestionStatuses.Published, suggestion.MailPending);
    }

    [Theory]
    [InlineData(SuggestionStatuses.Approved)]
    [InlineData(SuggestionStatuses.Rejected)]
    [InlineData(SuggestionStatuses.Published)]
    public void Approve_from_anything_but_pending_is_an_invalid_transition(string from) =>
        AssertInvalidTransition(from, suggestion => suggestion.Approve(Reviewed));

    [Theory]
    [InlineData(SuggestionStatuses.Rejected)]
    [InlineData(SuggestionStatuses.Published)]
    public void Reject_from_a_final_status_is_an_invalid_transition(string from) =>
        AssertInvalidTransition(from, suggestion => suggestion.Reject(RejectReasons.Other, null, Reviewed));

    [Theory]
    [InlineData(SuggestionStatuses.Pending)]
    [InlineData(SuggestionStatuses.Rejected)]
    [InlineData(SuggestionStatuses.Published)]
    public void Publish_from_anything_but_approved_is_an_invalid_transition(string from) =>
        AssertInvalidTransition(from, suggestion => suggestion.Publish("sql-125", Reviewed));

    [Fact]
    public void Unknown_reject_reason_fails_and_keeps_the_status()
    {
        var suggestion = New();

        var result = suggestion.Reject("spam", null, Reviewed);

        Assert.True(result.IsFailure);
        Assert.Equal(SuggestionStatuses.Pending, suggestion.Status);
        Assert.Null(suggestion.RejectReason);
        Assert.Null(suggestion.MailPending);
    }

    [Theory]
    [InlineData(SuggestionStatuses.Rejected)]
    [InlineData(SuggestionStatuses.Published)]
    public void Mail_sent_after_a_final_status_removes_the_email(string status)
    {
        var suggestion = In(status);

        var result = suggestion.MarkMailSent();

        Assert.True(result.IsSuccess);
        Assert.Null(suggestion.Email);
        Assert.Null(suggestion.MailPending);
    }

    [Fact]
    public void Mail_sent_after_approved_keeps_the_email_for_the_next_letter()
    {
        var suggestion = In(SuggestionStatuses.Approved);

        var result = suggestion.MarkMailSent();

        Assert.True(result.IsSuccess);
        Assert.Equal("person@example.com", suggestion.Email);
        Assert.Null(suggestion.MailPending);
    }

    [Fact]
    public void Mail_sent_twice_fails_the_second_time_and_changes_nothing()
    {
        var suggestion = In(SuggestionStatuses.Approved);
        suggestion.MarkMailSent();

        var result = suggestion.MarkMailSent();

        Assert.True(result.IsFailure);
        Assert.Equal("person@example.com", suggestion.Email);
    }

    [Fact]
    public void Rejecting_before_the_approved_letter_went_out_owes_only_the_rejected_one()
    {
        var suggestion = In(SuggestionStatuses.Approved);

        suggestion.Reject(RejectReasons.Incorrect, null, Reviewed);
        suggestion.MarkMailSent();

        Assert.Null(suggestion.MailPending);
        Assert.Null(suggestion.Email);
    }

    private static void AssertInvalidTransition(string from, Func<QuestionSuggestion, Result> transition)
    {
        var suggestion = In(from);
        var before = (suggestion.Status, suggestion.MailPending, suggestion.Email, suggestion.ReviewedAt, suggestion.PublishedAt);

        var result = transition(suggestion);

        Assert.True(result.IsFailure);
        Assert.Equal("Suggestions.InvalidTransition", result.Error.Code);
        Assert.Equal(before, (suggestion.Status, suggestion.MailPending, suggestion.Email, suggestion.ReviewedAt, suggestion.PublishedAt));
    }

    /// <summary>A suggestion brought to <paramref name="status"/> by allowed transitions only.</summary>
    private static QuestionSuggestion In(string status)
    {
        var suggestion = New();
        var steps = status switch
        {
            SuggestionStatuses.Pending => [],
            SuggestionStatuses.Approved => new Func<Result>[] { () => suggestion.Approve(Created) },
            SuggestionStatuses.Rejected => [() => suggestion.Reject(RejectReasons.Unclear, null, Created)],
            SuggestionStatuses.Published => [() => suggestion.Approve(Created), () => suggestion.Publish("sql-125", Created)],
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };
        foreach (var step in steps)
        {
            Assert.True(step().IsSuccess);
        }

        Assert.Equal(status, suggestion.Status);
        return suggestion;
    }

    private static QuestionSuggestion New() => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        "sql",
        "level-b",
        "uk",
        new SuggestionPayload(
            "Що поверне запит?",
            null,
            [new("1", true), new("2", false), new("3", false), new("4", false)],
            null,
            null),
        "person@example.com",
        Created);
}
