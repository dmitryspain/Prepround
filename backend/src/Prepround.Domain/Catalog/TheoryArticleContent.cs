namespace Prepround.Domain.Catalog;

/// <summary>
/// The texts of a <see cref="TheoryArticle"/> in one language (ADR 010). The base language has a row too, so
/// "the article exists in this language" means "the row exists".
/// </summary>
/// <remarks>
/// Not a <see cref="CatalogEntity"/>: clients keep no id of it, so a language that is gone from the files is deleted
/// rather than deactivated, like a <see cref="QuestionTranslation"/>.
/// </remarks>
public sealed class TheoryArticleContent
{
    public TheoryArticleContent(
        string articleId,
        string language,
        string title,
        string summary,
        IReadOnlyList<TheorySection> sections,
        int readingMinutes)
    {
        ArticleId = articleId;
        Language = language;
        Title = title;
        Summary = summary;
        Sections = sections;
        ReadingMinutes = readingMinutes;
    }

    public string ArticleId { get; private set; }

    public string Language { get; private set; }

    public string Title { get; private set; }

    public string Summary { get; private set; }

    /// <summary>The sections already in <see cref="Language"/>, in file order; code is repeated in every language.</summary>
    public IReadOnlyList<TheorySection> Sections { get; private set; }

    /// <summary>Estimated reading time, counted by the import from the texts of this language.</summary>
    public int ReadingMinutes { get; private set; }

    /// <summary>Takes the texts of <paramref name="source"/>, built from the files.</summary>
    /// <returns>True when a value changed.</returns>
    public bool UpdateFrom(TheoryArticleContent source)
    {
        var changed = Title != source.Title
                      | Summary != source.Summary
                      | !Sections.SequenceEqual(source.Sections)
                      | ReadingMinutes != source.ReadingMinutes;
        Title = source.Title;
        Summary = source.Summary;
        Sections = source.Sections;
        ReadingMinutes = source.ReadingMinutes;
        return changed;
    }
}
