namespace Prepround.Domain.Catalog;

/// <summary>
/// A theory article of a topic (ADR 010). Its id is global, never changes and is never reused, like a question's.
/// The texts live in <see cref="TheoryArticleContent"/>, one row per language, the base language included.
/// </summary>
public sealed class TheoryArticle : CatalogEntity
{
    public TheoryArticle(
        string id,
        string fieldId,
        string topicId,
        int order,
        IReadOnlyList<string> sources,
        DateTimeOffset updatedAt)
    {
        Id = id;
        FieldId = fieldId;
        TopicId = topicId;
        Order = order;
        Sources = sources;
        UpdatedAt = updatedAt;
    }

    public string Id { get; private set; }

    public string FieldId { get; private set; }

    public string TopicId { get; private set; }

    /// <summary>Position among the topic's articles, as the file gives it (1–99).</summary>
    public int Order { get; private set; }

    /// <summary>Links to the official documentation in file order; the page shows them as the article's sources.</summary>
    public IReadOnlyList<string> Sources { get; private set; }

    /// <summary>
    /// UTC time of the last change of the content: the texts in any language, <see cref="Sources"/> or the topic.
    /// A change of <see cref="Order"/> alone or a reactivation does not move it (ADR 010).
    /// </summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// Takes the values of <paramref name="source"/>, built from the files, and reactivates the article.
    /// <see cref="UpdatedAt"/> moves to the source's value only when the content differs.
    /// </summary>
    /// <param name="textsChanged">
    /// Whether the import added, changed or removed a text row of the article: the texts are not part of this entity.
    /// </param>
    /// <returns>True when the row changed.</returns>
    public bool UpdateFrom(TheoryArticle source, bool textsChanged)
    {
        var contentChanged = textsChanged
                             | FieldId != source.FieldId
                             | TopicId != source.TopicId
                             // Order matters: the page shows the links as the file lists them.
                             | !Sources.SequenceEqual(source.Sources);
        var orderChanged = Order != source.Order;
        var activated = Activate();

        FieldId = source.FieldId;
        TopicId = source.TopicId;
        Order = source.Order;
        Sources = source.Sources;
        if (contentChanged)
        {
            UpdatedAt = source.UpdatedAt;
        }

        return contentChanged || orderChanged || activated;
    }
}
