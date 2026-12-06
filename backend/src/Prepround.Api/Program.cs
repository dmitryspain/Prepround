using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Prepround.Api.Authentication;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application;
using Prepround.Infrastructure;
using Prepround.Infrastructure.Auth;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddResendMail(builder.Configuration);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

// Allowed origins come only from configuration (Cors:Origins); an empty list allows none.
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(corsOrigins)
    .AllowAnyMethod()
    .AllowAnyHeader()
    // Authorization makes account requests non-simple; caching the preflight saves a round trip on each (ADR 007, section 8).
    // No AllowCredentials: sessions travel in a header, not in cookies.
    .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

// Opaque session tokens from our own table (ADR 007, section 2); [Authorize] endpoints use this scheme.
// The admin key is not a default scheme: only the Admin policy runs it, so it opens nothing but /api/admin/* (ADR 009).
builder.Services
    .AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null)
    .AddScheme<AuthenticationSchemeOptions, AdminKeyAuthenticationHandler>(AdminKeyAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization(options => options.AddAdminPolicy());
// Scoped like the database context behind IAdminAccess.
builder.Services.AddScoped<IAuthorizationHandler, AdminAuthorizationHandler>();

// Behind the Render proxy (and Cloudflare in front of it) the connection comes from a proxy, so the client IP
// for the rate limit (spec 5.2) and the scheme come from forwarded headers (ADR 005, section 4).
var forwardedHeaders = builder.Configuration.GetSection("ForwardedHeaders");
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Render does not publish its proxy IPs, and the container is reachable only through them, so every
    // hop is trusted. KnownIPNetworks, not KnownNetworks: the latter is obsolete in .NET 10 (ASPDEPR005).
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    // Configurable so a Render variable can switch the header or the limit without a new build;
    // without the section the defaults stay (X-Forwarded-For, 1).
    if (forwardedHeaders["ForwardedForHeaderName"] is { Length: > 0 } headerName)
    {
        options.ForwardedForHeaderName = headerName;
    }

    options.ForwardLimit = forwardedHeaders.GetValue("ForwardLimit", options.ForwardLimit);
});

builder.Services.AddRateLimitPolicies();

var app = builder.Build();

// A malformed hash turns the machine key off (AdminSettings); say so once, without the value, so a typo in the Render
// variable does not pass unnoticed.
if (!string.IsNullOrWhiteSpace(app.Configuration[AdminSettings.ApiKeySha256Key])
    && app.Services.GetRequiredService<AdminSettings>().ApiKeySha256 is null)
{
    app.Logger.LogWarning("{Setting} is set but is not 64 hex digits: the admin key is off.", AdminSettings.ApiKeySha256Key);
}

// First in the pipeline: HTTPS redirection, CORS and the rate limiter must see the client's scheme and IP.
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseCors();
// Before the rate limiter: the account policy counts requests per user id. Which endpoints look the session up is
// decided by SessionAuthenticationHandler, not by a branch here: without this call on the app itself WebApplication
// would add its own UseAuthentication for every request.
app.UseAuthentication();
// After CORS: the CORS middleware answers preflight requests itself, so they never spend rate-limit permits,
// and a 429 still carries Access-Control-Allow-Origin, so the browser lets the frontend read it.
app.UseRateLimiter();
// After the rate limiter: anonymous requests to account endpoints are counted per IP before they get their 401.
app.UseAuthorization();
app.MapControllers();

app.Run();
