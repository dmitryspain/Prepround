using System.Text.Json;

namespace Prepround.Application.History;

/// <summary>camelCase JSON of the jsonb columns of TestResults: the same shape the API returns.</summary>
internal static class HistoryJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>The columns are written only by this class, so a null here is a broken row, not user input.</summary>
    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new InvalidOperationException("A jsonb column of TestResults holds null.");
}
