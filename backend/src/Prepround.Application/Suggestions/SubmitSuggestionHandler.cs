using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;
using Prepround.Application.Content;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>
/// Saves a question suggested by the signed-in user as pending (ADR 009, sections 2 and 4). Checks run in the order of
/// spec 5.8: credential presence and sign-in availability, the body, then the Google token (a network call at most
/// once per request), then the pending limits.
/// </summary>
/// <remarks>
/// The email comes only from the verified token: one sent by the client could name someone else's address.
/// </remarks>
public sealed class SubmitSuggestionHandler : ICommandHandler<SubmitSuggestionCommand, SubmittedSuggestion>
{
    private readonly ISuggestionRepository _repository;
    private readonly IGoogleIdTokenVerifier _verifier;
    private readonly ISignInAvailability _signIn;
    private readonly SuggestionSettings _settings;
    private readonly TimeProvider _timeProvider;

    public SubmitSuggestionHandler(
        ISuggestionRepository repository,
        IGoogleIdTokenVerifier verifier,
        ISignInAvailability signIn,
        SuggestionSettings settings,
        TimeProvider timeProvider)
    {
        _repository = repository;
        _verifier = verifier;
        _signIn = signIn;
        _settings = settings;
        _timeProvider = timeProvider;
    }

    public async Task<Result<SubmittedSuggestion>> Handle(SubmitSuggestionCommand command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        if (string.IsNullOrWhiteSpace(request.Credential))
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.CredentialRequired);
        }

        // As at sign-in (spec 5.4): only a missing credential comes before "sign-in is off".
        if (!_signIn.IsEnabled)
        {
            return Result.Failure<SubmittedSuggestion>(AuthErrors.SignInDisabled);
        }

        if (request.Consent != true)
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.ConsentRequired);
        }

        var language = request.Language?.Trim();
        if (language is null || !ContentLanguages.All.Contains(language))
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.InvalidLanguage);
        }

        var catalogCheck = await CheckCatalogAsync(request.TopicId?.Trim(), request.LevelId?.Trim(), cancellationToken);
        if (catalogCheck.IsFailure)
        {
            return Result.Failure<SubmittedSuggestion>(catalogCheck.Error);
        }

        var payload = ReadPayload(request);
        if (payload.IsFailure)
        {
            return Result.Failure<SubmittedSuggestion>(payload.Error);
        }

        var identity = await _verifier.VerifyAsync(request.Credential, cancellationToken);
        if (identity.IsFailure)
        {
            // SignInDisabled goes up as is (503); every other failure is the suggestion's own code.
            return Result.Failure<SubmittedSuggestion>(identity.Error.Code == AuthErrors.SignInDisabledCode
                ? identity.Error
                : SuggestionRequestErrors.InvalidCredential);
        }

        if (!await _repository.HasGoogleIdentityAsync(command.UserId, identity.Value.Subject, cancellationToken))
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.IdentityMismatch);
        }

        if (!identity.Value.EmailVerified || identity.Value.Email is not { } email)
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.EmailUnverified);
        }

        if (await _repository.CountPendingAsync(command.UserId, cancellationToken) >= _settings.MaxPendingPerUser)
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.TooManyPending(_settings.MaxPendingPerUser));
        }

        if (await _repository.CountPendingAsync(cancellationToken) >= _settings.MaxPendingTotal)
        {
            return Result.Failure<SubmittedSuggestion>(SuggestionRequestErrors.QueueFull(_settings.MaxPendingTotal));
        }

        var now = _timeProvider.GetUtcNow();
        var (topicId, levelId) = catalogCheck.Value;
        var suggestion = new QuestionSuggestion(
            Guid.CreateVersion7(now), command.UserId, topicId, levelId, language, payload.Value, email, now);

        // The account was deleted after authentication (e.g. from another device).
        if (!await _repository.TryAddAsync(suggestion, cancellationToken))
        {
            return Result.Failure<SubmittedSuggestion>(AuthErrors.AccountNotFound);
        }

        return new SubmittedSuggestion(suggestion.Id, suggestion.Status, suggestion.CreatedAt);
    }

    /// <summary>
    /// The topic must be active; the level must be in the scale of the topic's field. A topic id may repeat across
    /// fields (the key is field + id), so any field that has it will do.
    /// </summary>
    private async Task<Result<(string TopicId, string LevelId)>> CheckCatalogAsync(
        string? topicId, string? levelId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(topicId))
        {
            return Result.Failure<(string, string)>(SuggestionRequestErrors.TopicNotFound);
        }

        var fieldIds = await _repository.GetActiveTopicFieldIdsAsync(topicId, cancellationToken);
        if (fieldIds.Count == 0)
        {
            return Result.Failure<(string, string)>(SuggestionRequestErrors.TopicNotFound);
        }

        if (string.IsNullOrEmpty(levelId) || !await _repository.IsActiveLevelAsync(fieldIds, levelId, cancellationToken))
        {
            return Result.Failure<(string, string)>(SuggestionRequestErrors.LevelNotFound);
        }

        return (topicId, levelId);
    }

    /// <summary>The typed part, trimmed and checked against <see cref="SuggestionLimits"/>; empty optional fields become null.</summary>
    private static Result<SuggestionPayload> ReadPayload(SubmitSuggestionRequest request)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length is < SuggestionLimits.MinTextLength or > SuggestionLimits.MaxTextLength)
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidText);
        }

        var code = TrimCode(request.Code);
        if (code?.Length > SuggestionLimits.MaxCodeLength)
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidCode);
        }

        var options = ReadOptions(request.Options);
        if (options is null)
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidOptions);
        }

        var correct = options.Count(option => option.IsCorrect);
        if (correct is < SuggestionLimits.MinCorrectCount or > SuggestionLimits.MaxCorrectCount)
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidCorrectCount);
        }

        var explanation = EmptyToNull(request.Explanation?.Trim());
        if (explanation?.Length > SuggestionLimits.MaxExplanationLength)
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidExplanation);
        }

        var sourceUrl = EmptyToNull(request.SourceUrl?.Trim());
        if (sourceUrl is not null && !IsHttpsUrl(sourceUrl))
        {
            return Result.Failure<SuggestionPayload>(SuggestionRequestErrors.InvalidSourceUrl);
        }

        return new SuggestionPayload(text, code, options, explanation, sourceUrl);
    }

    /// <returns>Null unless there are exactly four options of allowed length, pairwise different ignoring case.</returns>
    private static IReadOnlyList<SuggestionOption>? ReadOptions(IReadOnlyList<SuggestionOptionRequest?>? requested)
    {
        if (requested is not { Count: SuggestionLimits.OptionCount })
        {
            return null;
        }

        var options = new List<SuggestionOption>(requested.Count);
        var texts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in requested)
        {
            var text = option?.Text?.Trim() ?? string.Empty;
            if (text.Length is < SuggestionLimits.MinOptionLength or > SuggestionLimits.MaxOptionLength
                || !texts.Add(text))
            {
                return null;
            }

            options.Add(new SuggestionOption(text, option!.IsCorrect));
        }

        return options;
    }

    /// <summary>
    /// Code keeps the indentation of its first line, so only blank lines around it and trailing spaces go;
    /// whitespace alone is no code.
    /// </summary>
    private static string? TrimCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var lines = code.TrimEnd().Split('\n');
        var first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        return string.Join('\n', lines[first..]);
    }

    private static bool IsHttpsUrl(string url) =>
        url.Length <= SuggestionLimits.MaxSourceUrlLength
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Length > 0;

    private static string? EmptyToNull(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
