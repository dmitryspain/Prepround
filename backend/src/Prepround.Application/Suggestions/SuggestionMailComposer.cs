using System.Globalization;
using System.Text;
using Prepround.Application.Abstractions;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>
/// Plain-text letters about a status change, in the language of the suggestion (ADR 009, section 6). Server letters
/// are not frontend UI, so their texts live here and not in the frontend i18n messages.
/// </summary>
/// <remarks>
/// Only <c>text</c>, never HTML: the person's words go into the letter as they are and cannot turn into markup.
/// The subject is fixed per status and never carries the person's text.
/// </remarks>
public sealed class SuggestionMailComposer : ISuggestionMailComposer
{
    /// <summary>Longest excerpt of the question, in graphemes, before the ellipsis (ADR 009, section 6).</summary>
    public const int MaxExcerptLength = 120;

    public const string SiteUrl = "https://prepround.space";

    private const string English = "en";

    private readonly ISuggestionRepository _repository;

    public SuggestionMailComposer(ISuggestionRepository repository)
    {
        _repository = repository;
    }

    public async Task<EmailMessage> ComposeAsync(
        QuestionSuggestion suggestion, string to, CancellationToken cancellationToken)
    {
        var texts = suggestion.Language == English ? Texts.En : Texts.Uk;
        var excerpt = Excerpt(suggestion.Payload.Text);

        var (subject, body) = suggestion.MailPending switch
        {
            SuggestionStatuses.Approved => (texts.ApprovedSubject, texts.Approved(excerpt)),
            SuggestionStatuses.Rejected => (texts.RejectedSubject, texts.Rejected(
                excerpt, texts.Reason(suggestion.RejectReason), suggestion.ReviewNote)),
            SuggestionStatuses.Published => (texts.PublishedSubject, texts.Published(
                excerpt,
                await _repository.GetTopicTitleAsync(suggestion.TopicId, suggestion.Language, cancellationToken)
                ?? suggestion.TopicId)),
            // SuggestionMailer asks only for an owed letter, and only these three statuses owe one.
            _ => throw new InvalidOperationException($"No letter for status '{suggestion.MailPending}'."),
        };

        return new EmailMessage(to, subject, body + texts.Footer);
    }

    /// <summary>
    /// The question on one line, at most <see cref="MaxExcerptLength"/> graphemes plus an ellipsis. Cut by text
    /// elements, so an emoji or a letter with a combining mark is never split in half.
    /// </summary>
    public static string Excerpt(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var elements = StringInfo.GetTextElementEnumerator(line);
        var builder = new StringBuilder();
        var count = 0;
        while (elements.MoveNext())
        {
            if (count == MaxExcerptLength)
            {
                return builder.ToString().TrimEnd() + "…";
            }

            builder.Append(elements.GetTextElement());
            count++;
        }

        return line;
    }

    private sealed record Texts(
        string ApprovedSubject,
        string RejectedSubject,
        string PublishedSubject,
        Func<string, string> Approved,
        Func<string, string, string?, string> Rejected,
        Func<string, string, string> Published,
        Func<string?, string> Reason,
        string Footer)
    {
        public static readonly Texts Uk = new(
            "Prepround: ваше питання схвалено",
            "Prepround: ваше питання не опубліковано",
            "Prepround: ваше питання опубліковано",
            excerpt =>
                $"Вітаємо!\n\nВаше питання «{excerpt}» схвалено. Ми готуємо його до публікації: перевіряємо факти " +
                "за офіційною документацією й доводимо до формату тесту. Коли воно з'явиться на сайті, напишемо ще раз.\n",
            (excerpt, reason, note) =>
                $"Дякуємо за питання «{excerpt}». На жаль, опублікувати його ми не можемо.\n\nПричина: {reason}.\n" +
                (note is null ? "" : $"Коментар модератора: {note}\n"),
            (excerpt, topic) =>
                $"Вітаємо!\n\nВаше питання «{excerpt}» опубліковано в темі «{topic}». Тепер воно трапляється " +
                $"всім, хто проходить тест із цієї теми: {SiteUrl}\n",
            reason => reason switch
            {
                RejectReasons.Duplicate => "схоже питання вже є в тестах",
                RejectReasons.Incorrect => "в умові або відповідях є фактична помилка",
                RejectReasons.Unclear => "умову або варіанти важко зрозуміти однозначно",
                RejectReasons.OffTopic => "питання не стосується вибраної теми",
                _ => "інша причина",
            },
            "\nДякуємо, що допомагаєте Prepround! Якщо маєте запитання, просто відповідайте на цей лист.\n\n" +
            $"Prepround · {SiteUrl}\n");

        public static readonly Texts En = new(
            "Prepround: your question is approved",
            "Prepround: your question was not published",
            "Prepround: your question is published",
            excerpt =>
                $"Good news!\n\nYour question \"{excerpt}\" is approved. We are preparing it for publication: checking " +
                "the facts against the official documentation and fitting it to the test format. We will write again " +
                "once it is on the site.\n",
            (excerpt, reason, note) =>
                $"Thank you for the question \"{excerpt}\". Unfortunately, we cannot publish it.\n\nReason: {reason}.\n" +
                (note is null ? "" : $"Moderator's note: {note}\n"),
            (excerpt, topic) =>
                $"Good news!\n\nYour question \"{excerpt}\" is published in the topic \"{topic}\". Everyone taking " +
                $"a test on this topic can now get it: {SiteUrl}\n",
            reason => reason switch
            {
                RejectReasons.Duplicate => "a similar question is already in the tests",
                RejectReasons.Incorrect => "the question or the answers contain a factual error",
                RejectReasons.Unclear => "the question or the options are hard to read unambiguously",
                RejectReasons.OffTopic => "the question does not fit the chosen topic",
                _ => "another reason",
            },
            "\nThank you for helping Prepround! If you have any questions, just reply to this letter.\n\n" +
            $"Prepround · {SiteUrl}\n");
    }
}
