using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;
using Prepround.Application.TestGeneration;
using Prepround.Domain.Accounts;
using Prepround.Domain.Shared;

namespace Prepround.Application.History;

/// <summary>
/// Validates the whole batch first (ADR 007, section 6), stopping at the first violation, so a bad result saves nothing
/// of the batch. Then grades every result from the options in the database (spec 3.3) and stores it with its
/// questions marked seen, starting a new round of a topic whose unseen questions ran out (spec 3.5).
/// </summary>
public sealed class SaveResultsHandler : ICommandHandler<SaveResultsCommand, UploadResponse>
{
    private readonly IHistoryRepository _repository;
    private readonly TimeProvider _timeProvider;

    public SaveResultsHandler(IHistoryRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<Result<UploadResponse>> Handle(SaveResultsCommand command, CancellationToken cancellationToken)
    {
        if (command.Results is not { Count: >= 1 and <= HistoryLimits.MaxBatchSize } uploads)
        {
            return Result.Failure<UploadResponse>(
                HistoryErrors.BatchOutOfRange(command.Results?.Count ?? 0, HistoryLimits.MaxBatchSize));
        }

        var now = _timeProvider.GetUtcNow();
        var valid = new List<ValidResult>(uploads.Count);
        var ids = new HashSet<long>();
        for (var index = 0; index < uploads.Count; index++)
        {
            var result = Validate(index, uploads[index], now);
            if (result.IsFailure)
            {
                return Result.Failure<UploadResponse>(result.Error);
            }

            if (!ids.Add(result.Value.Id))
            {
                return Result.Failure<UploadResponse>(HistoryErrors.DuplicateId(result.Value.Id));
            }

            valid.Add(result.Value);
        }

        var fieldIds = await _repository.GetExistingFieldIdsAsync(
            valid.Select(result => result.Setup.FieldId).Distinct(StringComparer.Ordinal).ToList(), cancellationToken);
        var questions = (await _repository.GetGradingQuestionsAsync(
                valid.SelectMany(result => result.Answers).Select(answer => answer.QuestionId)
                    .Distinct(StringComparer.Ordinal).ToList(),
                cancellationToken))
            .ToDictionary(question => question.Id, StringComparer.Ordinal);

        var rows = new List<TestResult>(valid.Count);
        foreach (var result in valid)
        {
            var row = Grade(command.UserId, result, fieldIds, questions, now);
            if (row.IsFailure)
            {
                return Result.Failure<UploadResponse>(row.Error);
            }

            rows.Add(row.Value);
        }

        // Every answer's question exists: grading above failed otherwise.
        var shown = valid.ToDictionary(
            result => result.Id,
            IReadOnlyList<ShownQuestion> (result) => result.Answers
                .Select(answer => new ShownQuestion(answer.QuestionId, questions[answer.QuestionId].TopicId))
                .ToList());
        var write = await _repository.AddResultsAsync(
            command.UserId, rows, shown, HistoryLimits.MaxResultsPerUser, HistoryLimits.MaxSeenPerUser, cancellationToken);

        return write.Status == HistoryWriteStatus.Done
            ? new UploadResponse(write.Added, rows.Count - write.Added)
            : Result.Failure<UploadResponse>(AuthErrors.AccountNotFound);
    }

    /// <summary>Everything that needs no database, in the order of ADR 007, section 6.</summary>
    private static Result<ValidResult> Validate(int index, ResultUpload? upload, DateTimeOffset now)
    {
        if (upload?.Id is not { } id || id <= 0)
        {
            return Result.Failure<ValidResult>(HistoryErrors.InvalidId(index));
        }

        if (upload.FinishedAt is not { } finishedAt || finishedAt > now + HistoryLimits.FinishedAtTolerance)
        {
            return Result.Failure<ValidResult>(HistoryErrors.InvalidFinishedAt(id, HistoryLimits.FinishedAtTolerance));
        }

        var maxElapsedMs = (long)HistoryLimits.MaxElapsed.TotalMilliseconds;
        if (upload.ElapsedMs is not { } elapsedMs || elapsedMs < 0 || elapsedMs > maxElapsedMs)
        {
            return Result.Failure<ValidResult>(HistoryErrors.ElapsedOutOfRange(id, maxElapsedMs));
        }

        var setup = ValidateSetup(id, upload.Setup);
        if (setup.IsFailure)
        {
            return Result.Failure<ValidResult>(setup.Error);
        }

        var answers = ValidateAnswers(id, upload.Answers);
        if (answers.IsFailure)
        {
            return Result.Failure<ValidResult>(answers.Error);
        }

        // Npgsql writes timestamptz only from a UTC offset.
        return new ValidResult(id, finishedAt.ToUniversalTime(), elapsedMs, setup.Value, answers.Value);
    }

    /// <summary>
    /// Only the shape: levels and topics may have been deactivated since the test, and the history must still keep it.
    /// The stored setup is rebuilt from the checked values, so nothing else the client sent reaches the database.
    /// </summary>
    private static Result<HistorySetup> ValidateSetup(long id, ResultSetupUpload? setup)
    {
        if (setup is null)
        {
            return Result.Failure<HistorySetup>(HistoryErrors.InvalidSetup(id, "setup відсутній"));
        }

        if (!IsValidId(setup.FieldId))
        {
            return Result.Failure<HistorySetup>(HistoryErrors.InvalidSetup(id, "fieldId"));
        }

        var levelIds = setup.LevelIds ?? [];
        if (levelIds.Count > GenerateTestHandler.MaxTotalCount || !levelIds.All(IsValidId))
        {
            return Result.Failure<HistorySetup>(HistoryErrors.InvalidSetup(id, "levelIds"));
        }

        // A test of at most 100 questions has at most 100 topics with at least one question each.
        var topics = setup.Topics ?? [];
        if (topics.Count > GenerateTestHandler.MaxTotalCount
            || !topics.All(topic => topic is not null
                                    && IsValidId(topic.TopicId)
                                    && topic.Count is >= GenerateTestHandler.MinTotalCount and <= GenerateTestHandler.MaxTotalCount))
        {
            return Result.Failure<HistorySetup>(HistoryErrors.InvalidSetup(id, "topics"));
        }

        if (setup.StackId is not null && !IsValidId(setup.StackId))
        {
            return Result.Failure<HistorySetup>(HistoryErrors.InvalidSetup(id, "stackId"));
        }

        return new HistorySetup(
            setup.FieldId!,
            levelIds.Select(levelId => levelId!).ToList(),
            topics.Select(topic => new HistorySetupTopic(topic!.TopicId!, topic.Count)).ToList(),
            setup.TimerEnabled ?? false,
            setup.StackId);
    }

    /// <summary>Keys are checked here only for being distinct and not negative; the upper bound needs the question.</summary>
    private static Result<List<HistoryAnswer>> ValidateAnswers(long id, IReadOnlyList<ResultAnswerUpload?>? answers)
    {
        var count = answers?.Count ?? 0;
        if (answers is null || count is < GenerateTestHandler.MinTotalCount or > GenerateTestHandler.MaxTotalCount)
        {
            return Result.Failure<List<HistoryAnswer>>(HistoryErrors.QuestionCountOutOfRange(
                id, count, GenerateTestHandler.MinTotalCount, GenerateTestHandler.MaxTotalCount));
        }

        var questionIds = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<HistoryAnswer>(answers.Count);
        foreach (var answer in answers)
        {
            if (answer?.QuestionId is not { Length: > 0 } questionId)
            {
                return Result.Failure<List<HistoryAnswer>>(HistoryErrors.QuestionNotFound(id, answer?.QuestionId));
            }

            if (!questionIds.Add(questionId))
            {
                return Result.Failure<List<HistoryAnswer>>(HistoryErrors.DuplicateQuestion(id, questionId));
            }

            var keys = answer.SelectedKeys ?? [];
            if (keys.Any(key => key < 0) || keys.Distinct().Count() != keys.Count)
            {
                return Result.Failure<List<HistoryAnswer>>(HistoryErrors.InvalidSelectedKeys(id, questionId));
            }

            valid.Add(new HistoryAnswer(questionId, keys.ToList()));
        }

        return valid;
    }

    /// <summary>The topic of each answer comes from the question in the database, never from the client.</summary>
    private static Result<TestResult> Grade(
        Guid userId,
        ValidResult result,
        IReadOnlySet<string> fieldIds,
        IReadOnlyDictionary<string, GradingQuestion> questions,
        DateTimeOffset now)
    {
        if (!fieldIds.Contains(result.Setup.FieldId))
        {
            return Result.Failure<TestResult>(HistoryErrors.FieldNotFound(result.Id, result.Setup.FieldId));
        }

        var graded = new List<(string TopicId, bool IsCorrect)>(result.Answers.Count);
        foreach (var answer in result.Answers)
        {
            if (!questions.TryGetValue(answer.QuestionId, out var question))
            {
                return Result.Failure<TestResult>(HistoryErrors.QuestionNotFound(result.Id, answer.QuestionId));
            }

            if (answer.SelectedKeys.Any(key => key >= question.Options.Count))
            {
                return Result.Failure<TestResult>(HistoryErrors.InvalidSelectedKeys(result.Id, answer.QuestionId));
            }

            graded.Add((question.TopicId, ResultGrading.IsCorrect(question.Options, answer.SelectedKeys)));
        }

        var correct = graded.Count(question => question.IsCorrect);
        var total = graded.Count;
        var topics = ResultGrading.BreakdownByTopic(
            graded, result.Setup.Topics.Select(topic => topic.TopicId).ToList());

        return new TestResult(
            userId,
            result.Id,
            result.FinishedAt,
            result.Setup.FieldId,
            HistoryJson.Serialize(result.Setup),
            correct,
            total,
            ResultGrading.Percent(correct, total),
            result.ElapsedMs,
            HistoryJson.Serialize(topics),
            HistoryJson.Serialize(result.Answers),
            now);
    }

    private static bool IsValidId(string? id) => id is { Length: > 0 and <= HistoryLimits.MaxIdLength };

    private sealed record ValidResult(
        long Id, DateTimeOffset FinishedAt, long ElapsedMs, HistorySetup Setup, IReadOnlyList<HistoryAnswer> Answers);
}
