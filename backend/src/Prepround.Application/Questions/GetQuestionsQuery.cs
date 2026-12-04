using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.TestGeneration;

namespace Prepround.Application.Questions;

/// <summary><c>GET /api/questions</c>: full questions by id for the review of a saved test (spec 5.7, ADR 008).</summary>
/// <param name="Ids"><c>?ids=</c> as sent, duplicates included; null or empty fails as required.</param>
/// <param name="Language"><c>?lang=</c> as sent; missing or empty gives the base language (ADR 006).</param>
public sealed record GetQuestionsQuery(IReadOnlyList<string?>? Ids, string? Language) : IQuery<QuestionsResponse>;

/// <param name="Questions">Active questions only, each once, in the order of their first appearance in the request.</param>
public sealed record QuestionsResponse(IReadOnlyList<QuestionResponse> Questions);

/// <summary>The fields of <see cref="TestQuestionResponse"/> plus <paramref name="UpdatedAt"/>.</summary>
/// <param name="Options">In file order, not shuffled: the key is the index.</param>
/// <param name="UpdatedAt">
/// UTC time of the last change of the question's content; a change of sources alone does not move it, so the client
/// marks a question as updated after the test only when what it asks or answers changed.
/// </param>
public sealed record QuestionResponse(
    string Id,
    string TopicId,
    string LevelId,
    string Type,
    string Text,
    QuestionCodeResponse? Code,
    IReadOnlyList<TestOptionResponse> Options,
    string Explanation,
    IReadOnlyList<string> Sources,
    DateTimeOffset UpdatedAt);
