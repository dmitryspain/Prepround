using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Catalog;

namespace Prepround.Infrastructure.Configurations;

internal sealed class TheoryArticleContentConfiguration : IEntityTypeConfiguration<TheoryArticleContent>
{
    // camelCase without nulls: a block keeps only the values of its type, as the API returns it (ADR 010).
    private static readonly JsonSerializerOptions SectionsJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void Configure(EntityTypeBuilder<TheoryArticleContent> builder)
    {
        // One text of an article per language, the base language included (ADR 010).
        builder.HasKey(content => new { content.ArticleId, content.Language });

        // Articles are never deleted by the import; the cascade only keeps a manual delete from leaving texts behind.
        builder.HasOne<TheoryArticle>()
            .WithMany()
            .HasForeignKey(content => content.ArticleId)
            .OnDelete(DeleteBehavior.Cascade);

        // [{id, levelId, title, blocks: […], interview: […]}] in file order; the comparer compares by value.
        builder.Property(content => content.Sections)
            .HasColumnType("jsonb")
            .HasConversion(
                sections => JsonSerializer.Serialize(sections, SectionsJson),
                json => JsonSerializer.Deserialize<List<TheorySection>>(json, SectionsJson)!,
                new ValueComparer<IReadOnlyList<TheorySection>>(
                    (left, right) => left!.SequenceEqual(right!),
                    sections => sections.Aggregate(0, (hash, section) => HashCode.Combine(hash, section)),
                    sections => sections.ToList()));
    }
}
