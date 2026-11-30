namespace Prepround.Application.History;

/// <summary>What an upload changed; a retried upload answers <c>saved: 0</c>.</summary>
/// <param name="Saved">Rows added.</param>
/// <param name="Skipped">Items sent but not added: the account had them already, or they repeated within the request.</param>
public sealed record UploadResponse(int Saved, int Skipped);
