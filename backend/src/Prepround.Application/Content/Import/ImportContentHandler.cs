using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Catalog;
using Prepround.Domain.Shared;

namespace Prepround.Application.Content.Import;

/// <summary>
/// Puts the content files into the database (ADR 002): the same read-and-check step as validate, then an upsert by id.
/// No catalog row is deleted: rows missing from the files are deactivated, and reactivated when they return.
/// Questions of draft topics count as missing unless <see cref="ImportContentCommand.IncludeDrafts"/> is set.
/// Question translations are the exception (ADR 006, section 2): the import keeps exactly those of the questions it
/// makes active and deletes the rest, since no client keeps a translation's id.
/// Theory articles (ADR 010) follow the questions: draft articles count as missing unless drafts are included, and
/// the text rows of an imported article are exactly its languages in the files. The texts of an article left out
/// of the import stay as they are, so bringing it back with the same texts does not move its date.
/// </summary>
public sealed class ImportContentHandler : ICommandHandler<ImportContentCommand, ImportSummary>
{
    private readonly ContentLoader _loader;
    private readonly ICatalogImportRepository _repository;
    private readonly TimeProvider _timeProvider;

    public ImportContentHandler(ContentLoader loader, ICatalogImportRepository repository, TimeProvider timeProvider)
    {
        _loader = loader;
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<Result<ImportSummary>> Handle(ImportContentCommand command, CancellationToken cancellationToken)
    {
        // Reading stays synchronous: the files are local, and the database is not touched until all of them pass.
        var content = _loader.Load(command.RootDirectory);
        if (content.Errors.Count > 0)
        {
            return Result.Failure<ImportSummary>(ImportContentErrors.ContentInvalid(content.Errors));
        }

        var status = await _repository.GetStatusAsync(cancellationToken);
        if (!status.IsReachable)
        {
            return Result.Failure<ImportSummary>(ImportContentErrors.DatabaseUnavailable);
        }

        // Writing the current model into an older schema would fail halfway through with a raw SQL error.
        if (status.PendingMigrations.Count > 0)
        {
            return Result.Failure<ImportSummary>(ImportContentErrors.MigrationsPending(status.PendingMigrations));
        }

        var rows = await _repository.LoadAsync(cancellationToken);
        var files = FromFiles(content.Fields, command.IncludeDrafts, _timeProvider.GetUtcNow());
        var newRows = new NewRows();
        var removedTranslations = new List<QuestionTranslation>();
        var removedArticleContents = new List<TheoryArticleContent>();

        // Texts go first: a change in them counts as an update of the article and moves its date.
        var changedArticles = new HashSet<string>(StringComparer.Ordinal);
        var articleContents = SyncArticleContents(rows.TheoryArticleContents, files.TheoryArticles,
            files.TheoryArticleContents, newRows.TheoryArticleContents, removedArticleContents, changedArticles);

        // Stack topics go first: a change in a stack's topic list or order counts as an update of the stack itself.
        var changedStacks = new HashSet<(string FieldId, string StackId)>();
        Sync(rows.StackTopics, files.StackTopics, link => (link.FieldId, link.StackId, link.TopicId),
            (row, source) => row.UpdateFrom(source), newRows.StackTopics,
            changed: link => changedStacks.Add((link.FieldId, link.StackId)));

        var summary = new ImportSummary(
            Fields: Sync(rows.Fields, files.Fields, field => field.Id,
                (row, source) => row.UpdateFrom(source), newRows.Fields),
            Levels: Sync(rows.Levels, files.Levels, level => (level.FieldId, level.Id),
                (row, source) => row.UpdateFrom(source), newRows.Levels),
            Directions: Sync(rows.Directions, files.Directions, direction => (direction.FieldId, direction.Id),
                (row, source) => row.UpdateFrom(source), newRows.Directions),
            Stacks: Sync(rows.Stacks, files.Stacks, stack => (stack.FieldId, stack.Id),
                (row, source) => row.UpdateFrom(source) | changedStacks.Contains((row.FieldId, row.Id)), newRows.Stacks),
            Topics: Sync(rows.Topics, files.Topics, topic => (topic.FieldId, topic.Id),
                (row, source) => row.UpdateFrom(source), newRows.Topics),
            Questions: Sync(rows.Questions, files.Questions, question => question.Id,
                (row, source) => row.UpdateFrom(source), newRows.Questions),
            QuestionTranslations: SyncTranslations(rows.QuestionTranslations, files.QuestionTranslations,
                newRows.QuestionTranslations, removedTranslations),
            TheoryArticles: Sync(rows.TheoryArticles, files.TheoryArticles, article => article.Id,
                (row, source) => row.UpdateFrom(source, changedArticles.Contains(row.Id)), newRows.TheoryArticles),
            TheoryArticleContents: articleContents);

        await _repository.SaveAsync(
            newRows.ToCatalogRows(), removedTranslations, removedArticleContents, cancellationToken);

        return summary;
    }

    /// <summary>
    /// Upsert by key: a row from the files is added to <paramref name="newRows"/> when new and updated when it exists;
    /// every existing row missing from the files is deactivated.
    /// </summary>
    /// <param name="changed">Called for every added, updated or deactivated row.</param>
    private static ImportCounts Sync<TEntity, TKey>(
        IReadOnlyList<TEntity> rows,
        IReadOnlyList<TEntity> sources,
        Func<TEntity, TKey> keyOf,
        Func<TEntity, TEntity, bool> update,
        List<TEntity> newRows,
        Action<TEntity>? changed = null)
        where TEntity : CatalogEntity
        where TKey : notnull
    {
        var existing = rows.ToDictionary(keyOf);
        var inFiles = new HashSet<TKey>();
        int addedCount = 0, updatedCount = 0, deactivatedCount = 0;

        foreach (var source in sources)
        {
            var key = keyOf(source);
            inFiles.Add(key);

            if (!existing.TryGetValue(key, out var row))
            {
                newRows.Add(source);
                changed?.Invoke(source);
                addedCount++;
            }
            else if (update(row, source))
            {
                changed?.Invoke(row);
                updatedCount++;
            }
        }

        foreach (var (key, row) in existing)
        {
            if (!inFiles.Contains(key) && row.Deactivate())
            {
                changed?.Invoke(row);
                deactivatedCount++;
            }
        }

        return new ImportCounts(addedCount, updatedCount, deactivatedCount);
    }

    /// <summary>
    /// Makes the translations exactly <paramref name="sources"/>, keyed by question and language: a new one is added
    /// to <paramref name="newRows"/>, an existing one updated, and every other existing one goes to
    /// <paramref name="removedRows"/>.
    /// </summary>
    private static TranslationCounts SyncTranslations(
        IReadOnlyList<QuestionTranslation> rows,
        IReadOnlyList<QuestionTranslation> sources,
        List<QuestionTranslation> newRows,
        List<QuestionTranslation> removedRows)
    {
        var existing = rows.ToDictionary(row => (row.QuestionId, row.Language));
        int addedCount = 0, updatedCount = 0;

        foreach (var source in sources)
        {
            // Taken out of the map, so what stays in it at the end is exactly what the files no longer have.
            if (!existing.Remove((source.QuestionId, source.Language), out var row))
            {
                newRows.Add(source);
                addedCount++;
            }
            else if (row.UpdateFrom(source))
            {
                updatedCount++;
            }
        }

        removedRows.AddRange(existing.Values);
        return new TranslationCounts(addedCount, updatedCount, existing.Count);
    }

    /// <summary>
    /// Makes the texts of the imported <paramref name="articles"/> exactly <paramref name="sources"/>, keyed by article
    /// and language, as <see cref="SyncTranslations"/> does; texts of other articles are left alone.
    /// </summary>
    /// <param name="changedArticles">Gets the id of every article with an added, updated or removed text.</param>
    private static TranslationCounts SyncArticleContents(
        IReadOnlyList<TheoryArticleContent> rows,
        IReadOnlyList<TheoryArticle> articles,
        IReadOnlyList<TheoryArticleContent> sources,
        List<TheoryArticleContent> newRows,
        List<TheoryArticleContent> removedRows,
        HashSet<string> changedArticles)
    {
        var imported = articles.Select(article => article.Id).ToHashSet(StringComparer.Ordinal);
        var existing = rows
            .Where(row => imported.Contains(row.ArticleId))
            .ToDictionary(row => (row.ArticleId, row.Language));
        int addedCount = 0, updatedCount = 0;

        foreach (var source in sources)
        {
            // Taken out of the map, so what stays in it at the end is exactly what the files no longer have.
            if (!existing.Remove((source.ArticleId, source.Language), out var row))
            {
                newRows.Add(source);
                changedArticles.Add(source.ArticleId);
                addedCount++;
            }
            else if (row.UpdateFrom(source))
            {
                changedArticles.Add(source.ArticleId);
                updatedCount++;
            }
        }

        removedRows.AddRange(existing.Values);
        changedArticles.UnionWith(existing.Keys.Select(key => key.ArticleId));
        return new TranslationCounts(addedCount, updatedCount, existing.Count);
    }

    /// <summary>The catalog as the files describe it. Rank and orders are 1-based positions in the files.</summary>
    /// <param name="includeDrafts">
    /// When false, the questions of draft topics are left out as if absent from the files, and so are the question
    /// translations into a language the topic marks <c>draft_L: true</c>; likewise draft articles and the texts of an
    /// article in a language it marks <c>draft_L: true</c>.
    /// </param>
    private static CatalogRows FromFiles(IReadOnlyList<FieldDefinition> definitions, bool includeDrafts, DateTimeOffset now)
    {
        var fields = new List<Field>();
        var levels = new List<Level>();
        var directions = new List<Direction>();
        var stacks = new List<Stack>();
        var stackTopics = new List<StackTopic>();
        var topics = new List<Topic>();
        var questions = new List<Question>();
        var translations = new List<QuestionTranslation>();
        var articles = new List<TheoryArticle>();
        var articleContents = new List<TheoryArticleContent>();

        foreach (var field in definitions)
        {
            fields.Add(new Field(field.Id, field.Title, field.TitleTranslations));

            for (var i = 0; i < field.Levels.Count; i++)
            {
                var level = field.Levels[i];
                levels.Add(new Level(field.Id, level.Id, level.Title, i + 1, level.TitleTranslations));
            }

            for (var i = 0; i < field.Directions.Count; i++)
            {
                var direction = field.Directions[i];
                directions.Add(new Direction(field.Id, direction.Id, direction.Title, i + 1, direction.TitleTranslations));

                for (var j = 0; j < direction.Stacks.Count; j++)
                {
                    var stack = direction.Stacks[j];
                    stacks.Add(new Stack(field.Id, stack.Id, direction.Id, stack.Title, j + 1, stack.TitleTranslations,
                        stack.Icon, stack.Symbol));

                    for (var k = 0; k < stack.TopicIds.Count; k++)
                    {
                        stackTopics.Add(new StackTopic(field.Id, stack.Id, stack.TopicIds[k], k + 1));
                    }
                }
            }

            foreach (var topic in field.Topics)
            {
                // A draft topic itself stays in the catalog; only its questions count as absent (ADR 002), so the sync
                // below adds none of them and deactivates those imported before: also the emergency switch-off.
                topics.Add(new Topic(field.Id, topic.Id, topic.Title, topic.Description,
                    topic.TitleTranslations, topic.DescriptionTranslations, topic.Icon));
                if (!includeDrafts && topic.IsDraft)
                {
                    continue;
                }

                // draft_L holds back only the question translations into L: the base questions stay, and the topic's
                // titles are checked apart from them (ADR 006).
                var languages = ContentLanguages.Translations
                    .Where(language => includeDrafts || !topic.DraftLanguages.Contains(language))
                    .ToList();
                foreach (var question in topic.Questions)
                {
                    questions.Add(ToQuestion(field.Id, topic.Id, question, now));
                    translations.AddRange(languages
                        .Where(question.IsTranslatedTo)
                        .Select(language => ToTranslation(question, language)));
                }
            }

            foreach (var article in field.TheoryArticles)
            {
                if (!includeDrafts && article.IsDraft)
                {
                    continue;
                }

                articles.Add(new TheoryArticle(article.Id, field.Id, article.TopicId,
                    // The validator has already required the order (rule 15) and the sources (rule 19).
                    article.Order!.Value, article.Sources ?? [], now));
                // An article is translated to L fully or not at all (rule 20), so its title tells which.
                articleContents.AddRange(ContentLanguages.All
                    .Where(language => language == ContentLanguages.Base
                                       || (article.TitleTranslations.ContainsKey(language)
                                           && (includeDrafts || !article.DraftLanguages.Contains(language))))
                    .Select(language => ToArticleContent(article, language)));
            }
        }

        return new CatalogRows(fields, levels, directions, stacks, stackTopics, topics, questions, translations,
            articles, articleContents);
    }

    private static Question ToQuestion(string fieldId, string topicId, QuestionDefinition question, DateTimeOffset now) =>
        new(
            question.Id,
            fieldId,
            topicId,
            question.LevelId,
            // The validator has already accepted only "single" or "multiple".
            Enum.Parse<QuestionType>(question.Type, ignoreCase: true),
            question.Text,
            question.Code?.Lang,
            question.Code?.Source,
            question.Options.Select(option => new QuestionOption(option.Text, option.IsCorrect)).ToList(),
            question.Explanation,
            // YAML cannot hold an empty list (rule 10), so [] in the database means the key is absent.
            question.Sources ?? [],
            now);

    /// <summary>Only for a language the question is fully translated to: the validator rejects a partial one (rule 11).</summary>
    private static QuestionTranslation ToTranslation(QuestionDefinition question, string language) =>
        new(
            question.Id,
            language,
            question.TextTranslations[language],
            question.Options.Select(option => option.TextTranslations[language]).ToList(),
            question.ExplanationTranslations[language]);

    /// <summary>The article's texts in <paramref name="language"/>, with code shared by every language.</summary>
    private static TheoryArticleContent ToArticleContent(TheoryArticleDefinition article, string language)
    {
        var isBase = language == ContentLanguages.Base;
        string Text(string baseText, TranslatedTexts translations) => isBase ? baseText : translations[language];
        IReadOnlyList<string> List(IReadOnlyList<string> baseItems, IReadOnlyDictionary<string, IReadOnlyList<string>> translations) =>
            isBase ? baseItems : translations[language];

        var sections = article.Sections
            .Select(section => new TheorySection(
                section.Id,
                section.LevelId,
                Text(section.Title, section.TitleTranslations),
                section.Blocks.Select(block => ToBlock(block, Text, List)).ToList(),
                List(section.Interview, section.InterviewTranslations)))
            .ToList();
        var title = Text(article.Title, article.TitleTranslations);
        var summary = Text(article.Summary, article.SummaryTranslations);

        return new TheoryArticleContent(article.Id, language, title, summary, sections,
            TheoryReadingTime.Minutes(title, summary, sections));
    }

    /// <summary>Keeps only the values of the block's type (ADR 010); the validator has already checked the type.</summary>
    private static TheoryBlock ToBlock(
        TheoryBlockDefinition block,
        Func<string, TranslatedTexts, string> text,
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, IReadOnlyList<string>>, IReadOnlyList<string>> list) =>
        block.Type switch
        {
            "code" => new TheoryBlock(block.Type, Lang: block.Lang, Source: block.Source),
            "list" => new TheoryBlock(block.Type, Items: list(block.Items, block.ItemsTranslations)),
            "callout" => new TheoryBlock(block.Type, Text: text(block.Text, block.TextTranslations), Kind: block.Kind),
            _ => new TheoryBlock(block.Type, Text: text(block.Text, block.TextTranslations)),
        };

    private sealed class NewRows
    {
        public List<Field> Fields { get; } = [];

        public List<Level> Levels { get; } = [];

        public List<Direction> Directions { get; } = [];

        public List<Stack> Stacks { get; } = [];

        public List<StackTopic> StackTopics { get; } = [];

        public List<Topic> Topics { get; } = [];

        public List<Question> Questions { get; } = [];

        public List<QuestionTranslation> QuestionTranslations { get; } = [];

        public List<TheoryArticle> TheoryArticles { get; } = [];

        public List<TheoryArticleContent> TheoryArticleContents { get; } = [];

        public CatalogRows ToCatalogRows() =>
            new(Fields, Levels, Directions, Stacks, StackTopics, Topics, Questions, QuestionTranslations,
                TheoryArticles, TheoryArticleContents);
    }
}
