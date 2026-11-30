using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;
using Prepround.Domain.Shared;

namespace Prepround.Application.History;

/// <summary>
/// Ids are not checked against the catalog: seen questions have no foreign key (ADR 007, section 3), and a question
/// deactivated after it was shown stays seen.
/// </summary>
public sealed class SaveSeenHandler : ICommandHandler<SaveSeenCommand, UploadResponse>
{
    private readonly IHistoryRepository _repository;

    public SaveSeenHandler(IHistoryRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<UploadResponse>> Handle(SaveSeenCommand command, CancellationToken cancellationToken)
    {
        if (command.QuestionIds is null)
        {
            return Result.Failure<UploadResponse>(HistoryErrors.SeenRequired);
        }

        if (command.QuestionIds.Count > HistoryLimits.MaxSeenPerUser)
        {
            return Result.Failure<UploadResponse>(
                HistoryErrors.SeenTooManyInRequest(command.QuestionIds.Count, HistoryLimits.MaxSeenPerUser));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < command.QuestionIds.Count; index++)
        {
            if (command.QuestionIds[index] is not { Length: > 0 and <= HistoryLimits.MaxIdLength } id)
            {
                return Result.Failure<UploadResponse>(HistoryErrors.SeenInvalidId(index, HistoryLimits.MaxIdLength));
            }

            ids.Add(id);
        }

        var write = await _repository.AddSeenAsync(command.UserId, ids, HistoryLimits.MaxSeenPerUser, cancellationToken);
        return write.Status switch
        {
            HistoryWriteStatus.Done => new UploadResponse(write.Added, command.QuestionIds.Count - write.Added),
            HistoryWriteStatus.SeenLimitExceeded =>
                Result.Failure<UploadResponse>(HistoryErrors.SeenTooManyForUser(HistoryLimits.MaxSeenPerUser)),
            _ => Result.Failure<UploadResponse>(AuthErrors.AccountNotFound),
        };
    }
}
