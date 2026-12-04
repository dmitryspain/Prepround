using Microsoft.EntityFrameworkCore;
using Prepround.Domain.Catalog;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Domain;

/// <summary>
/// Sources of a question (PRP-062, ADR 008, section 2): a change of them alone updates the row but keeps UpdatedAt,
/// so history does not mark a question as changed just because its links moved.
/// </summary>
public class QuestionSourcesTests
{
    private static readonly DateTimeOffset Imported = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private const string A = "https://learn.microsoft.com/en-us/dotnet/csharp/a";
    private const string B = "https://learn.microsoft.com/en-us/dotnet/csharp/b";

    private static Question Make(IReadOnlyList<string> sources, DateTimeOffset at, string text = "Питання?") =>
        new("csharp-001", "it", "csharp", "junior", QuestionType.Single, text, null, null,
            [new QuestionOption("Так", true), new QuestionOption("Ні", false)], "Пояснення.", sources, at);

    [Fact]
    public void Only_different_sources_update_the_row_and_keep_UpdatedAt()
    {
        var question = Make([], Imported);

        Assert.True(question.UpdateFrom(Make([A, B], Now)));

        Assert.Equal([A, B], question.Sources);
        Assert.Equal(Imported, question.UpdatedAt);
        // The same again is no change at all.
        Assert.False(question.UpdateFrom(Make([A, B], Now)));
    }

    [Fact]
    public void Reordered_sources_are_a_change_that_keeps_UpdatedAt()
    {
        var question = Make([A, B], Imported);

        Assert.True(question.UpdateFrom(Make([B, A], Now)));

        Assert.Equal([B, A], question.Sources);
        Assert.Equal(Imported, question.UpdatedAt);
    }

    [Fact]
    public void Different_text_moves_UpdatedAt_and_takes_the_sources_too()
    {
        var question = Make([A], Imported);

        Assert.True(question.UpdateFrom(Make([B], Now, "Інше питання?")));

        Assert.Equal(("Інше питання?", Now), (question.Text, question.UpdatedAt));
        Assert.Equal([B], question.Sources);
    }

    [Fact]
    public void Reactivation_with_only_different_sources_keeps_UpdatedAt()
    {
        var question = Make([A], Imported);
        question.Deactivate();

        Assert.True(question.UpdateFrom(Make([A, B], Now)));

        Assert.True(question.IsActive);
        Assert.Equal([A, B], question.Sources);
        Assert.Equal(Imported, question.UpdatedAt);
    }

    [Fact]
    public void Ef_stores_sources_as_jsonb_compared_by_value_in_order()
    {
        // Building the model needs no server.
        using var context = PostgresFixture.CreateContext("Host=localhost;Database=model-only");
        var property = context.Model.FindEntityType(typeof(Question))!.FindProperty(nameof(Question.Sources))!;
        var comparer = property.GetValueComparer();
        IReadOnlyList<string> ab = [A, B];

        Assert.Equal("jsonb", property.GetColumnType());
        Assert.False(property.IsNullable);
        Assert.True(comparer.Equals(ab, new List<string> { A, B }));
        Assert.False(comparer.Equals(ab, new List<string> { B, A }));
        var snapshot = comparer.Snapshot(ab);
        Assert.NotSame(ab, snapshot);
        Assert.True(comparer.Equals(ab, snapshot));
    }
}
