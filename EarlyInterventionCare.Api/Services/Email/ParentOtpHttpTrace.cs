using System.Diagnostics;

namespace EarlyInterventionCare.Api.Services.Email;

internal sealed class ParentOtpHttpTrace(RequestDelegate next, ILogger<ParentOtpHttpTrace> logger)
{
    public Task InvokeAsync(HttpContext context)
    {
        var route = context.Request.Path.StartsWithSegments("/api/parent/auth/email", StringComparison.OrdinalIgnoreCase, out var action)
            ? action.Value?.TrimEnd('/').ToLowerInvariant() switch
            {
                "/request" => "/api/parent/auth/email/request",
                "/verify" => "/api/parent/auth/email/verify",
                _ => null
            }
            : null;
        if (route is null || !HttpMethods.IsPost(context.Request.Method))
            return next(context);

        var started = Stopwatch.GetTimestamp();
        context.Response.OnCompleted(() =>
        {
            var status = context.Response.StatusCode;
            var outcome = status switch
            {
                200 => route.EndsWith("/request", StringComparison.Ordinal) ? "challenge-issued" : "verified",
                400 => "invalid-input",
                401 => "invalid-or-expired",
                403 => "denied",
                429 => "rate-limited",
                >= 500 => "unavailable",
                _ => "other"
            };
            logger.LogWarning("Parent OTP at {TimeUtc} {Route} {StatusCode} {Outcome} {TraceId} {ElapsedMs}ms",
                DateTimeOffset.UtcNow, route, status, outcome, context.TraceIdentifier,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return Task.CompletedTask;
        });
        return next(context);
    }
}
