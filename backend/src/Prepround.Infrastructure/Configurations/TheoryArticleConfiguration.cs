using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Catalog;

namespace Prepround.Infrastructure.Configurations;

internal sealed class TheoryArticleConfiguration : IEntityTypeConfiguration<TheoryArticle>
{
    private static readonly JsonSerializerOptions SourcesJson = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<TheoryArticle> builder)
    {
        // Article ids are global (ADR 010, rule 14), like question ids.
        builder.HasKey(article => article.Id);

        // The composite key keeps the topic inside the article's field.
        builder.HasOne<Topic>()
            .WithMany()
            .HasForeignKey(article => new { article.FieldId, article.TopicId })
            .OnDelete(DeleteBehavior.Restrict);

        // Like Questions.Sources: jsonb ["https://…"] in file order, compared by value.
        builder.Property(article => article.Sources)
            .HasColumnType("jsonb")
            .HasConversion(
                sources => JsonSerializer.Serialize(sources, SourcesJson),
                json => JsonSerializer.Deserialize<List<string>>(json, SourcesJson)!,
                new ValueComparer<IReadOnlyList<string>>(
                    (left, right) => left!.SequenceEqual(right!),
                    sources => sources.Aggregate(0, (hash, source) => HashCode.Combine(hash, source)),
                    sources => sources.ToList()));
    }
}
