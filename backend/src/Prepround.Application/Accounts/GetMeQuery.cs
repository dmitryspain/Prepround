using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary><c>GET /api/me</c> (ADR 007, section 2).</summary>
public sealed record GetMeQuery(Guid UserId) : IQuery<MeResponse>;

/// <param name="Provider">One of <see cref="Domain.Accounts.IdentityProviders"/>.</param>
public sealed record MeResponse(DateTimeOffset CreatedAt, string Provider);
