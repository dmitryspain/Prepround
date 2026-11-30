namespace Prepround.Api.Authentication;

/// <summary>
/// An endpoint that reads the session when a valid one is sent and works the same without it, so it has no
/// <c>[Authorize]</c>: an invalid or expired token leaves the request anonymous instead of a 401 (ADR 007, section 5).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class OptionalSessionAttribute : Attribute;
