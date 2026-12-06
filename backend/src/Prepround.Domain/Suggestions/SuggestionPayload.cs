namespace Prepround.Domain.Suggestions;

/// <summary>What the person typed (ADR 009, section 2), stored as jsonb. A hint for an author, not catalog content.</summary>
/// <param name="Code">Optional plain-text code shown in monospace.</param>
/// <param name="Options">Exactly four options, one to three of them correct; the request validation enforces it.</param>
/// <param name="SourceUrl">Optional absolute https link.</param>
public sealed record SuggestionPayload(
    string Text,
    string? Code,
    IReadOnlyList<SuggestionOption> Options,
    string? Explanation,
    string? SourceUrl);
