using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Theory;

/// <summary><c>GET /api/theory</c>: the articles available in the language of the request (spec 5.10).</summary>
/// <param name="Language"><c>?lang=</c> as sent; missing or empty gives the base language (ADR 006).</param>
public sealed record GetTheoryListQuery(string? Language = null) : IQuery<TheoryListResponse>;
