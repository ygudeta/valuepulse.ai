using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services;

/// <summary>
/// The last resort for an unhandled exception, in every environment: a generic problem+json with a trace id. No
/// exception type or message, stack, path or request header goes to the caller; the exception is logged under that id.
/// Register it first: it then sits inside the developer exception page that WebApplication adds in Development, so
/// that page never gets to answer.
/// </summary>
public static class SafeErrorResponses
{
    public static IApplicationBuilder UseSafeErrorResponses(this IApplicationBuilder app) =>
        app.UseExceptionHandler(errors => errors.Run(WriteAsync));

    private static async Task WriteAsync(HttpContext context)
    {
        var failure = context.Features.Get<IExceptionHandlerFeature>();
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(SafeErrorResponses))
            .LogError(failure?.Error, "Unhandled error {TraceId} on {Method} {Route}",
                LogSafe.Clean(traceId), LogSafe.Clean(context.Request.Method),
                // the route template, never the path: a path can hold a secret such as a share link's token
                (failure?.Endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)");

        // a request the server can't read (too large, malformed) keeps its own 4xx status
        var status = failure?.Error is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError;
        var problem = new ProblemDetails { Status = status, Title = "Something went wrong." };
        problem.Extensions["traceId"] = traceId;
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }
}
