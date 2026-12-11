using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Prepround.Api.RateLimiting;

/// <summary>Named rate-limit policies; endpoints opt in with <c>[EnableRateLimiting]</c>, the rest are not limited.</summary>
public static class RateLimitPolicies
{
    /// <summary><c>POST /api/tests</c>: 30 requests a minute per client IP (spec 5.2).</summary>
    public const string Tests = "tests";

    /// <summary><c>GET /api/questions</c>: 30 requests a minute per client IP (spec 5.7).</summary>
    public const string Questions = "questions";

    /// <summary><c>POST /api/auth/google</c>: 10 requests a minute per client IP (ADR 007, section 8).</summary>
    public const string Auth = "auth";

    /// <summary>
    /// <c>/api/me/*</c> and <c>DELETE /api/auth/session</c>: 60 requests a minute per user, or per client IP for a
    /// request without a valid session (ADR 007, section 8). Needs authentication to run before the rate limiter.
    /// </summary>
    public const string Account = "account";

    /// <summary>
    /// <c>POST /api/suggestions</c>: 5 requests a minute per user, or per client IP without a valid session
    /// (ADR 009, section 2). Keyed like <see cref="Account"/>, in partitions of its own.
    /// </summary>
    public const string Suggestions = "suggestions";

    /// <summary>
    /// <c>/api/admin/*</c>: 60 requests a minute per user, or per client IP for the machine key (ADR 009, section 5).
    /// </summary>
    public const string Admin = "admin";

    /// <summary><c>GET /api/theory</c> and <c>GET /api/theory/{id}</c> together: 60 requests a minute per client IP (spec 5.10).</summary>
    public const string Theory = "theory";

    private const int TestsPermitLimit = 30;
    private const int QuestionsPermitLimit = 30;
    private const int AuthPermitLimit = 10;
    private const int AccountPermitLimit = 60;
    private const int SuggestionsPermitLimit = 5;
    private const int AdminPermitLimit = 60;
    private const int TheoryPermitLimit = 60;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddRateLimitPolicies(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(Tests, context => PerMinute(ClientIp(context), TestsPermitLimit));
            options.AddPolicy(Questions, context => PerMinute(ClientIp(context), QuestionsPermitLimit));
            options.AddPolicy(Auth, context => PerMinute(ClientIp(context), AuthPermitLimit));
            options.AddPolicy(Theory, context => PerMinute(ClientIp(context), TheoryPermitLimit));

            options.AddPolicy(Account, context => PerMinute(UserOrIp(context), AccountPermitLimit));
            options.AddPolicy(Suggestions, context => PerMinute(UserOrIp(context), SuggestionsPermitLimit));
            options.AddPolicy(Admin, context => PerMinute(UserOrIp(context), AdminPermitLimit));
        });

    /// <summary>Prefixed, so a user id and an IP never share a partition.</summary>
    private static string UserOrIp(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId
            ? $"user:{userId}"
            : $"ip:{ClientIp(context)}";

    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? string.Empty;

    /// <summary>No queue: a request over the limit is rejected at once instead of waiting for the next window.</summary>
    private static RateLimitPartition<string> PerMinute(string key, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = Window,
            QueueLimit = 0,
        });
}
