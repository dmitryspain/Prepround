using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Prepround.Application.Abstractions;
using Prepround.Domain.Shared;

namespace Prepround.Infrastructure.Mail;

/// <summary>
/// Sends letters through the Resend HTTP API (ADR 009, section 7), without an SDK package. The typed client is
/// registered in the API with <see cref="Timeout"/>.
/// </summary>
/// <remarks>
/// A failure is logged with the HTTP status and Resend's error name only: neither the address nor the key nor
/// Resend's message (which may quote the address) reaches the log.
/// </remarks>
public sealed class ResendEmailSender : IEmailSender
{
    public static readonly Uri Endpoint = new("https://api.resend.com/emails");

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _httpClient;
    private readonly MailSettings _settings;
    private readonly ILogger<ResendEmailSender> _logger;

    public ResendEmailSender(HttpClient httpClient, MailSettings settings, ILogger<ResendEmailSender> logger)
    {
        _httpClient = httpClient;
        _settings = settings;
        _logger = logger;
    }

    public async Task<Result> SendAsync(EmailMessage message, string idempotencyKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ResendApiKey);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = JsonContent.Create(
            new ResendEmail(_settings.From, [message.To], message.Subject, message.Text, _settings.ReplyTo),
            options: JsonOptions);

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return Result.Success();
            }

            _logger.LogWarning(
                "Resend refused the letter: HTTP {StatusCode}, error {ErrorName}.",
                (int)response.StatusCode,
                await ReadErrorNameAsync(response, cancellationToken));
            return Result.Failure(MailErrors.SendFailed);
        }
        // HttpClient.Timeout surfaces as a cancellation the caller did not ask for; the caller's own one propagates.
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException
                                          && !cancellationToken.IsCancellationRequested)
        {
            // The type only: an exception message may carry details we do not want in the log.
            _logger.LogWarning("Resend is unreachable: {ExceptionType}.", exception.GetType().Name);
            return Result.Failure(MailErrors.SendFailed);
        }
    }

    /// <summary>Resend's <c>name</c> (e.g. <c>validation_error</c>), if it looks like one; never its message.</summary>
    private static async Task<string> ReadErrorNameAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ResendError>(JsonOptions, cancellationToken);
            return error?.Name is { Length: > 0 and <= 64 } name && name.All(c => char.IsAsciiLetterLower(c) || c == '_')
                ? name
                : "unknown";
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or HttpRequestException)
        {
            return "unknown";
        }
    }

    private sealed record ResendEmail(string From, string[] To, string Subject, string Text, string? ReplyTo);

    private sealed record ResendError(string? Name);
}
