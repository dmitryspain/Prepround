using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Prepround.Application.Abstractions;
using Prepround.Infrastructure.Mail;

namespace Prepround.Tests.Mail;

/// <summary>PRP-076: the Resend request shape and the failure path, through a fake HttpMessageHandler.</summary>
public class ResendEmailSenderTests
{
    private const string ApiKey = "test-resend-key";
    private const string From = "Prepround <noreply@prepround.space>";
    private const string ReplyTo = "reply@example.org";
    private const string Recipient = "person@example.com";

    private static readonly EmailMessage Message = new(Recipient, "Тема листа", "Текст листа\nрядок 2");

    [Fact]
    public async Task Posts_to_resend_with_bearer_idempotency_key_and_json_body()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"x\"}") });
        var sender = Create(handler, new MailSettings(ApiKey, From, ReplyTo));

        var result = await sender.SendAsync(Message, "suggestion-1-approved", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.resend.com/emails", request.Uri.ToString());
        Assert.Equal($"Bearer {ApiKey}", request.Authorization);
        Assert.Equal("suggestion-1-approved", request.IdempotencyKey);
        Assert.StartsWith("application/json", request.ContentType);

        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.Equal(From, root.GetProperty("from").GetString());
        Assert.Equal([Recipient], root.GetProperty("to").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal("Тема листа", root.GetProperty("subject").GetString());
        Assert.Equal("Текст листа\nрядок 2", root.GetProperty("text").GetString());
        Assert.Equal(ReplyTo, root.GetProperty("reply_to").GetString());
        Assert.False(root.TryGetProperty("html", out _));
        Assert.Equal(5, root.EnumerateObject().Count());
    }

    [Fact]
    public async Task Omits_reply_to_when_not_configured()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var sender = Create(handler, new MailSettings(ApiKey, From, null));

        await sender.SendAsync(Message, "k", TestContext.Current.CancellationToken);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.False(body.RootElement.TryGetProperty("reply_to", out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Non_success_status_is_send_failed_and_the_log_has_no_address_or_key(HttpStatusCode status)
    {
        // Resend's message may quote the address; it must not reach the log.
        var handler = new FakeHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(
                $$"""{"statusCode":{{(int)status}},"name":"validation_error","message":"Invalid `to` field: {{Recipient}} key {{ApiKey}}"}"""),
        });
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(new HttpClient(handler), new MailSettings(ApiKey, From, ReplyTo), logger);

        var result = await sender.SendAsync(Message, "k", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(MailErrors.SendFailedCode, result.Error.Code);
        var line = Assert.Single(logger.Lines);
        Assert.Contains(((int)status).ToString(), line);
        Assert.Contains("validation_error", line);
        AssertNoSecrets(logger);
    }

    [Fact]
    public async Task Garbage_error_name_is_logged_as_unknown()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent($$"""{"name":"{{Recipient}}"}"""),
        });
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(new HttpClient(handler), new MailSettings(ApiKey, From, ReplyTo), logger);

        var result = await sender.SendAsync(Message, "k", TestContext.Current.CancellationToken);

        Assert.Equal(MailErrors.SendFailedCode, result.Error.Code);
        Assert.Contains("unknown", Assert.Single(logger.Lines));
        AssertNoSecrets(logger);
    }

    [Fact]
    public async Task Timeout_is_send_failed_without_address_in_log()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var logger = new CapturingLogger<ResendEmailSender>();
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(100) };
        var sender = new ResendEmailSender(client, new MailSettings(ApiKey, From, ReplyTo), logger);

        var result = await sender.SendAsync(Message, "k", TestContext.Current.CancellationToken);

        Assert.Equal(MailErrors.SendFailedCode, result.Error.Code);
        Assert.Single(logger.Lines);
        AssertNoSecrets(logger);
    }

    [Fact]
    public async Task Network_error_is_send_failed_and_exception_message_is_not_logged()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException($"connection to {Recipient} failed"));
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(new HttpClient(handler), new MailSettings(ApiKey, From, ReplyTo), logger);

        var result = await sender.SendAsync(Message, "k", TestContext.Current.CancellationToken);

        Assert.Equal(MailErrors.SendFailedCode, result.Error.Code);
        AssertNoSecrets(logger);
        Assert.Null(Assert.Single(logger.Entries).Exception);
    }

    [Fact]
    public async Task Caller_cancellation_propagates_instead_of_send_failed()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHandler(async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var sender = Create(handler, new MailSettings(ApiKey, From, ReplyTo));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(Message, "k", cts.Token));
    }

    [Fact]
    public void Registered_timeout_is_ten_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), ResendEmailSender.Timeout);
    }

    private static void AssertNoSecrets(CapturingLogger<ResendEmailSender> logger)
    {
        foreach (var entry in logger.Entries)
        {
            var text = entry.Message + entry.Exception;
            Assert.DoesNotContain("@", text);
            Assert.DoesNotContain(ApiKey, text);
        }
    }

    private static ResendEmailSender Create(FakeHandler handler, MailSettings settings) =>
        new(new HttpClient(handler), settings, new CapturingLogger<ResendEmailSender>());
}

internal sealed record CapturedRequest(
    HttpMethod Method, Uri Uri, string? Authorization, string? IdempotencyKey, string? ContentType, string Body);

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = (r, _) => Task.FromResult(respond(r));

    public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    public List<CapturedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(new CapturedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("Idempotency-Key", out var keys) ? string.Join(",", keys) : null,
            request.Content?.Headers.ContentType?.ToString(),
            request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        return await _respond(request, cancellationToken);
    }
}

internal sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<LogEntry> Entries { get; } = [];

    public IEnumerable<string> Lines => Entries.Select(e => e.Message);

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
}
