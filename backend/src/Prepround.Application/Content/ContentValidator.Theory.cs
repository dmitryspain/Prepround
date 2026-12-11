namespace Prepround.Application.Content;

/// <summary>Rules 14–20 of ADR 010: theory articles, checked against the topics and the level scale of their field.</summary>
public sealed partial class ContentValidator
{
    private const int MinOrder = 1;
    private const int MaxOrder = 99;
    private const int MaxSummaryLength = 300;
    private const int MinSectionCount = 1;
    private const int MaxSectionCount = 10;
    private const int MinInterviewCount = 1;
    private const int MaxInterviewCount = 5;
    private const int MinListItemCount = 2;
    private const int MaxListItemCount = 12;
    private const int MaxMissingShown = 5;

    private const string HeadingBlock = "heading";
    private const string ParagraphBlock = "paragraph";
    private const string CodeBlockType = "code";
    private const string ListBlock = "list";
    private const string CalloutBlock = "callout";

    private static readonly string[] BlockTypes = [HeadingBlock, ParagraphBlock, CodeBlockType, ListBlock, CalloutBlock];
    private static readonly string[] CalloutKinds = ["note", "warning"];

    private static void ValidateTheory(
        FieldDefinition field, Dictionary<string, string> articleFiles, List<ContentError> errors)
    {
        var topicIds = field.Topics.Select(topic => topic.Id).ToHashSet(StringComparer.Ordinal);

        // A level's rank is its position in the scale; a repeated level id is rule 3's error, the first one counts.
        var levelRanks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < field.Levels.Count; i++)
        {
            levelRanks.TryAdd(field.Levels[i].Id, i);
        }

        var levelScale = string.Join(", ", levelRanks.Keys);

        // (topic, order) → article id that took it first (rule 15).
        var orders = new Dictionary<(string Topic, int Order), string>();

        foreach (var article in field.TheoryArticles)
        {
            ValidateArticle(article, topicIds, levelRanks, levelScale, articleFiles, orders, errors);
        }
    }

    private static void ValidateArticle(
        TheoryArticleDefinition article,
        HashSet<string> topicIds,
        Dictionary<string, int> levelRanks,
        string levelScale,
        Dictionary<string, string> articleFiles,
        Dictionary<(string Topic, int Order), string> orders,
        List<ContentError> errors)
    {
        var file = article.File;
        var fileStem = Path.GetFileNameWithoutExtension(file);
        var shown = Shown(article.Id, fileStem);

        // Rule 14.
        CheckId(article.Id, "статті", file, shown, errors);
        if (article.Id.Length > 0 && article.Id != fileStem)
        {
            errors.Add(new ContentError(file, shown,
                $"Ім'я файлу «{Path.GetFileName(file)}» не збігається з id статті «{article.Id}»."));
        }

        if (article.Id.Length > 0 && !articleFiles.TryAdd(article.Id, file))
        {
            errors.Add(new ContentError(file, shown,
                $"Id статті «{article.Id}» уже використано в {articleFiles[article.Id]}."));
        }

        // Rule 15.
        if (string.IsNullOrWhiteSpace(article.TopicId))
        {
            errors.Add(new ContentError(file, shown, "Не вказано тему статті (topic)."));
        }
        else
        {
            if (!topicIds.Contains(article.TopicId))
            {
                errors.Add(new ContentError(file, shown,
                    $"Теми «{article.TopicId}» немає в галузі: очікується файл topics/{article.TopicId}.yaml з таким id."));
            }

            if (article.Id.Length > 0 && article.Id != article.TopicId
                && !article.Id.StartsWith($"{article.TopicId}-", StringComparison.Ordinal))
            {
                errors.Add(new ContentError(file, shown,
                    $"Id статті «{article.Id}» має дорівнювати темі «{article.TopicId}» " +
                    $"або починатися з «{article.TopicId}-»."));
            }
        }

        switch (article.Order)
        {
            case null:
                errors.Add(new ContentError(file, shown,
                    $"Не вказано порядок статті (order): ціле число від {MinOrder} до {MaxOrder}."));
                break;
            case < MinOrder or > MaxOrder:
                errors.Add(new ContentError(file, shown,
                    $"Порядок статті (order) {article.Order} поза межами: допустимо від {MinOrder} до {MaxOrder}."));
                break;
            case { } order when article.TopicId.Length > 0 && !orders.TryAdd((article.TopicId, order), shown):
                errors.Add(new ContentError(file, shown,
                    $"Порядок {order} у темі «{article.TopicId}» уже має стаття «{orders[(article.TopicId, order)]}»."));
                break;
        }

        // Rule 16.
        CheckTitle(article.Title, "статті", file, shown, errors);
        if (string.IsNullOrWhiteSpace(article.Summary))
        {
            errors.Add(new ContentError(file, shown, "Порожній опис статті (summary)."));
        }
        else if (article.Summary.Length > MaxSummaryLength)
        {
            errors.Add(new ContentError(file, shown,
                $"Опис статті (summary) задовгий: {article.Summary.Length} символів, допустимо до {MaxSummaryLength}."));
        }

        // Rule 17.
        if (article.Sections.Count is < MinSectionCount or > MaxSectionCount)
        {
            errors.Add(new ContentError(file, shown,
                $"Розділів має бути від {MinSectionCount} до {MaxSectionCount}, а їх {article.Sections.Count}."));
        }

        var sectionIds = new HashSet<string>(StringComparer.Ordinal);
        string? previousLevel = null;
        for (var i = 0; i < article.Sections.Count; i++)
        {
            var section = article.Sections[i];
            var sectionShown = $"{shown}#{Shown(section.Id, $"розділ №{i + 1}")}";
            ValidateSection(section, file, sectionShown, levelRanks, levelScale, errors);

            if (section.Id.Length > 0 && !sectionIds.Add(section.Id))
            {
                errors.Add(new ContentError(file, sectionShown, $"Id розділу «{section.Id}» повторюється в статті."));
            }

            if (levelRanks.TryGetValue(section.LevelId, out var rank))
            {
                if (previousLevel is not null && rank < levelRanks[previousLevel])
                {
                    errors.Add(new ContentError(file, sectionShown,
                        $"Розділ рівня «{section.LevelId}» іде після розділу рівня «{previousLevel}»: " +
                        $"розділи йдуть за шкалою рівнів ({levelScale}) не спадаючи."));
                }

                previousLevel = section.LevelId;
            }
        }

        // Rule 19.
        if (article.Sources is { } sources)
        {
            ValidateSources(sources, file, shown, errors);
        }
        else
        {
            errors.Add(new ContentError(file, shown,
                "Немає джерел (sources): додайте посилання на офіційну документацію, на якій побудовано статтю (ADR 010)."));
        }

        // Rule 20.
        foreach (var language in ContentLanguages.Translations)
        {
            var published = !article.IsDraft && !article.DraftLanguages.Contains(language);
            ValidateArticleTranslation(article, language, published, file, shown, errors);
        }
    }

    private static void ValidateSection(
        TheorySectionDefinition section,
        string file,
        string shown,
        Dictionary<string, int> levelRanks,
        string levelScale,
        List<ContentError> errors)
    {
        CheckId(section.Id, "розділу", file, shown, errors);
        CheckTitle(section.Title, "розділу", file, shown, errors);

        if (string.IsNullOrWhiteSpace(section.LevelId))
        {
            errors.Add(new ContentError(file, shown, "Не вказано рівень розділу (level)."));
        }
        else if (!levelRanks.ContainsKey(section.LevelId))
        {
            errors.Add(new ContentError(file, shown,
                $"Рівня «{section.LevelId}» немає в шкалі рівнів галузі. Допустимі рівні: {levelScale}."));
        }

        if (section.Blocks.Count == 0)
        {
            errors.Add(new ContentError(file, shown, "У розділі немає блоків (blocks): потрібен щонайменше один."));
        }

        for (var i = 0; i < section.Blocks.Count; i++)
        {
            ValidateBlock(section.Blocks[i], file, $"{shown}, блок №{i + 1}", errors);
        }

        if (section.Interview.Count is < MinInterviewCount or > MaxInterviewCount)
        {
            errors.Add(new ContentError(file, shown,
                $"Питань «Що питають на співбесіді» (interview) має бути від {MinInterviewCount} " +
                $"до {MaxInterviewCount}, а їх {section.Interview.Count}."));
        }

        CheckBlankItems(section.Interview, "interview", file, shown, errors);
    }

    private static void ValidateBlock(TheoryBlockDefinition block, string file, string shown, List<ContentError> errors)
    {
        switch (block.Type)
        {
            case HeadingBlock or ParagraphBlock:
                CheckBlockText(block, file, shown, errors);
                break;
            case CalloutBlock:
                if (string.IsNullOrWhiteSpace(block.Kind))
                {
                    errors.Add(new ContentError(file, shown,
                        $"Не вказано вид виноски (kind): {string.Join(" або ", CalloutKinds)}."));
                }
                else if (!CalloutKinds.Contains(block.Kind, StringComparer.Ordinal))
                {
                    errors.Add(new ContentError(file, shown,
                        $"Невідомий вид виноски «{block.Kind}»: допустимі {string.Join(" і ", CalloutKinds)}."));
                }

                CheckBlockText(block, file, shown, errors);
                break;
            case CodeBlockType:
                if (string.IsNullOrWhiteSpace(block.Source))
                {
                    errors.Add(new ContentError(file, shown, "Порожній код (source)."));
                }

                if (string.IsNullOrWhiteSpace(block.Lang))
                {
                    errors.Add(new ContentError(file, shown, "Не вказано мову коду (lang)."));
                }
                else if (!KebabCase().IsMatch(block.Lang))
                {
                    errors.Add(new ContentError(file, shown,
                        $"Мова коду «{block.Lang}» має бути в kebab-case: малі латинські літери й цифри, слова через дефіс."));
                }

                break;
            case ListBlock:
                if (block.Items.Count is < MinListItemCount or > MaxListItemCount)
                {
                    errors.Add(new ContentError(file, shown,
                        $"Пунктів списку (items) має бути від {MinListItemCount} до {MaxListItemCount}, " +
                        $"а їх {block.Items.Count}."));
                }

                CheckBlankItems(block.Items, "items", file, shown, errors);
                break;
            case "":
                errors.Add(new ContentError(file, shown,
                    $"Не вказано тип блоку (type): {string.Join(", ", BlockTypes)}."));
                break;
            default:
                errors.Add(new ContentError(file, shown,
                    $"Невідомий тип блоку «{block.Type}»: допустимі {string.Join(", ", BlockTypes)}."));
                break;
        }
    }

    private static void CheckBlockText(TheoryBlockDefinition block, string file, string shown, List<ContentError> errors)
    {
        if (string.IsNullOrWhiteSpace(block.Text))
        {
            errors.Add(new ContentError(file, shown, $"Порожній текст блоку {block.Type} (text)."));
        }
    }

    private static void CheckBlankItems(
        IReadOnlyList<string> items, string key, string file, string shown, List<ContentError> errors)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(items[i]))
            {
                errors.Add(new ContentError(file, shown, $"Пункт №{i + 1} у {key} порожній."));
            }
        }
    }

    /// <summary>
    /// Rule 20 for one language: every text of the article is translated or none is, translated values are not blank
    /// and translated lists keep the base length. A published language (<paramref name="published"/>) needs them all.
    /// Shared values (code, sources, levels) need no translation.
    /// </summary>
    private static void ValidateArticleTranslation(
        TheoryArticleDefinition article,
        string language,
        bool published,
        string file,
        string shown,
        List<ContentError> errors)
    {
        var missing = new List<string>();
        var slotCount = 0;

        void Text(TranslatedTexts translations, string key, string where, string errorId)
        {
            slotCount++;
            var translationKey = ContentLanguages.TranslationKey(key, language);
            if (!translations.TryGetValue(language, out var text))
            {
                missing.Add(where.Length == 0 ? translationKey : $"{where}: {translationKey}");
            }
            else if (string.IsNullOrWhiteSpace(text))
            {
                errors.Add(new ContentError(file, errorId, $"Порожнє значення {translationKey}."));
            }
        }

        void List(
            IReadOnlyDictionary<string, IReadOnlyList<string>> translations,
            IReadOnlyList<string> baseItems,
            string key,
            string where,
            string errorId)
        {
            slotCount++;
            var translationKey = ContentLanguages.TranslationKey(key, language);
            if (!translations.TryGetValue(language, out var items))
            {
                missing.Add($"{where}: {translationKey}");
                return;
            }

            if (items.Count != baseItems.Count)
            {
                errors.Add(new ContentError(file, errorId,
                    $"У {translationKey} {items.Count} пунктів, а в {key} {baseItems.Count}: " +
                    "переклад має мати стільки ж пунктів у тому самому порядку."));
            }

            CheckBlankItems(items, translationKey, file, errorId, errors);
        }

        Text(article.TitleTranslations, "title", string.Empty, shown);
        Text(article.SummaryTranslations, "summary", string.Empty, shown);

        for (var i = 0; i < article.Sections.Count; i++)
        {
            var section = article.Sections[i];
            var sectionName = Shown(section.Id, $"розділ №{i + 1}");
            var sectionShown = $"{shown}#{sectionName}";
            Text(section.TitleTranslations, "title", sectionName, sectionShown);
            List(section.InterviewTranslations, section.Interview, "interview", sectionName, sectionShown);

            for (var j = 0; j < section.Blocks.Count; j++)
            {
                var block = section.Blocks[j];
                var blockName = $"{sectionName}, блок №{j + 1}";
                var blockShown = $"{sectionShown}, блок №{j + 1}";
                switch (block.Type)
                {
                    case HeadingBlock or ParagraphBlock or CalloutBlock:
                        Text(block.TextTranslations, "text", blockName, blockShown);
                        break;
                    case ListBlock:
                        List(block.ItemsTranslations, block.Items, "items", blockName, blockShown);
                        break;
                }
            }
        }

        var draftKey = ContentLanguages.TranslationKey("draft", language);
        if (missing.Count == slotCount)
        {
            if (published)
            {
                errors.Add(new ContentError(file, shown,
                    $"Статтю опубліковано мовою {language}, а перекладу цією мовою немає. " +
                    $"Перекладіть усі тексти або позначте статтю {draftKey}: true."));
            }
        }
        else if (missing.Count > 0)
        {
            var shownMissing = string.Join("; ", missing.Take(MaxMissingShown));
            var more = missing.Count > MaxMissingShown ? $" і ще {missing.Count - MaxMissingShown}" : string.Empty;
            errors.Add(new ContentError(file, shown,
                $"Неповний переклад мовою {language}: немає {shownMissing}{more}. " +
                "Стаття має всі тексти цією мовою або жодного."));
        }
    }
}
