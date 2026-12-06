using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace MilsimPlanning.Api.Infrastructure;

/// <summary>
/// Request limits. They run after authentication, so they are keyed by the BLUFOR account when there is
/// one and by client IP otherwise (after UseForwardedHeaders, i.e. the real caller behind cloudflared).
///
///   * global: 300 requests a minute per account or IP. Far above what a person clicking can do.
///   * <see cref="EmailCode"/>: 10 confirmation sends or tries per 10 minutes per account (the service adds
///     its own per-code and per-hour limits).
///   * <see cref="Mcp"/>: 60 MCP calls a minute per account, so a looping AI assistant is stopped.
///
/// Refused tokens are limited separately, before Tracking is asked (see <see cref="Auth.TrackingAuthHandler"/>).
/// Refusals are 429 with Retry-After and <c>{ error, reason: "rateLimited" }</c>.
/// </summary>
public static class RateLimits
{
    public const string EmailCode = "email-code";
    public const string Mcp = "mcp";

    public static IServiceCollection AddPlanningRateLimits(this IServiceCollection services)
    {
        // Limits are read per request from the app's final configuration (not at registration), so a
        // deployment or a test can set them.
        static int Limit(HttpContext ctx, string key, int fallback) =>
            ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue(key, fallback);

        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retry))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString();
                await ctx.HttpContext.Response.WriteAsJsonAsync(
                    new { error = "Too many requests. Wait a moment and try again.", reason = "rateLimited" }, ct);
            };

            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter("global|" + Key(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Limit(ctx, "RateLimit:GlobalPerMinute", 300), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                }));

            o.AddPolicy(EmailCode, ctx => RateLimitPartition.GetFixedWindowLimiter("email|" + Key(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Limit(ctx, "RateLimit:EmailCodePer10Minutes", 10), Window = TimeSpan.FromMinutes(10), QueueLimit = 0,
            }));

            o.AddPolicy(Mcp, ctx => RateLimitPartition.GetFixedWindowLimiter("mcp|" + Key(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Limit(ctx, "RateLimit:McpPerMinute", 60), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            }));
        });
    }

    /// <summary>The account id when signed in, otherwise the client IP.</summary>
    public static string Key(HttpContext ctx) =>
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id
            ? "acct:" + id
            : "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
}
