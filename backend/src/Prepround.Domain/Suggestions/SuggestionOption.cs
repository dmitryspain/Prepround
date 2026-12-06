namespace Prepround.Domain.Suggestions;

/// <summary>An answer option of a suggestion, in the order the person typed it.</summary>
public sealed record SuggestionOption(string Text, bool IsCorrect);
