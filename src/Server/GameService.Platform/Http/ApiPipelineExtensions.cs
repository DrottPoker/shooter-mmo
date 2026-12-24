using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Mmorpg.GameService.Platform.Http;

public static class ApiPipelineExtensions
{
    public const string CorrelationIdHeaderName = "X-Correlation-ID";

    public static IServiceCollection AddApiProblemDetails(this IServiceCollection services)
    {
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions.TryAdd(
                    "correlationId",
                    context.HttpContext.TraceIdentifier);
            };
        });

        return services;
    }

    // Runs after the forwarded headers, so the log scope and everything after it see the
    // client's address.
    public static IApplicationBuilder UseApiPipeline(this IApplicationBuilder app)
    {
        app.UseMiddleware<ApiResponseHeadersMiddleware>();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages(async statusCodeContext =>
        {
            var httpContext = statusCodeContext.HttpContext;
            await Results.Problem(
                    statusCode: httpContext.Response.StatusCode,
                    title: ReasonPhrases.GetReasonPhrase(httpContext.Response.StatusCode),
                    detail: "The request could not be completed.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "http_error"
                    })
                .ExecuteAsync(httpContext);
        });
        app.UseMiddleware<SensitiveResponseCacheMiddleware>();

        return app;
    }
}

internal sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException
            && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug(
                "Client aborted {Method} {Path} with correlation id {CorrelationId}.",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        if (exception is ServiceUnavailableException unavailable)
        {
            logger.LogWarning(
                "Service unavailable for {Method} {Path} with correlation id {CorrelationId}: {Code}.",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier,
                unavailable.Code);
            httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = ReasonPhrases.GetReasonPhrase(StatusCodes.Status503ServiceUnavailable),
                    Detail = unavailable.Message,
                    Extensions = { ["code"] = unavailable.Code }
                }
            });
        }

        var isBadRequest = exception is BadHttpRequestException;
        var isDatabaseUnavailable = IsDatabaseUnavailable(exception);
        var statusCode = isBadRequest
            ? StatusCodes.Status400BadRequest
            : isDatabaseUnavailable
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status500InternalServerError;

        if (isBadRequest)
        {
            logger.LogWarning(
                "Rejected malformed request {Method} {Path} with correlation id {CorrelationId}.",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
        }
        else if (isDatabaseUnavailable)
        {
            logger.LogWarning(
                exception,
                "Database unavailable for {Method} {Path} with correlation id {CorrelationId}.",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
        }
        else
        {
            logger.LogError(
                exception,
                "Unhandled API failure for {Method} {Path} with correlation id {CorrelationId}.",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
        }

        httpContext.Response.StatusCode = statusCode;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = statusCode,
                Title = ReasonPhrases.GetReasonPhrase(statusCode),
                Detail = isBadRequest
                    ? "The request body or parameters are invalid."
                    : isDatabaseUnavailable
                        ? "The database is temporarily unavailable."
                        : "An unexpected server error occurred.",
                Extensions =
                {
                    ["code"] = isBadRequest
                        ? "invalid_request"
                        : isDatabaseUnavailable
                            ? "database_unavailable"
                            : "internal_server_error"
                }
            }
        });
    }

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        return exception is NpgsqlException and not PostgresException
            || exception is PostgresException { IsTransient: true };
    }
}

// Headers that every API response carries. The client is a native program and TLS ends at
// the proxy, so there is no CORS, HTTPS redirection, or HSTS here; nosniff keeps a browser that
// opens a URL from treating an error body as something else.
internal sealed class ApiResponseHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        // The exception handler clears headers, so the header is added when the response starts.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Task.CompletedTask;
        });
        return next(context);
    }
}

// Gives every request one correlation id: the caller's X-Correlation-ID when it is
// valid, otherwise the W3C trace id of the request, so the response header, the logs,
// and the trace share one value.
internal sealed class CorrelationIdMiddleware(
    RequestDelegate next,
    ILogger<CorrelationIdMiddleware> logger)
{
    public const string ActivityTagName = "mmorpg.correlation_id";

    public async Task InvokeAsync(HttpContext context)
    {
        var suppliedId = context.Request.Headers[ApiPipelineExtensions.CorrelationIdHeaderName].ToString();
        var correlationId = IsValid(suppliedId)
            ? suppliedId
            : CreateCorrelationId();

        context.TraceIdentifier = correlationId;
        Activity.Current?.SetTag(ActivityTagName, correlationId);
        // The exception handler clears headers, so the header is added when the response starts.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[ApiPipelineExtensions.CorrelationIdHeaderName] = correlationId;
            return Task.CompletedTask;
        });

        // Every log entry of the request, from any module, carries the id and the client's
        // address.
        using (logger.BeginScope(
                   "CorrelationId:{CorrelationId} ClientAddress:{ClientAddress}",
                   correlationId,
                   ClientAddress.Of(context)?.ToString() ?? ClientAddress.UnknownPartition))
        {
            await next(context);
        }
    }

    private static string CreateCorrelationId()
    {
        var activity = Activity.Current;
        return activity is not null && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : Guid.NewGuid().ToString("N");
    }

    private static bool IsValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
        {
            return false;
        }

        return value.All(character => char.IsAsciiLetterOrDigit(character)
            || character is '-' or '_' or '.' or ':');
    }
}

internal sealed class SensitiveResponseCacheMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<SensitiveResponseAttribute>() is not null)
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.Pragma = "no-cache";
                return Task.CompletedTask;
            });
        }

        await next(context);
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class SensitiveResponseAttribute : Attribute;
