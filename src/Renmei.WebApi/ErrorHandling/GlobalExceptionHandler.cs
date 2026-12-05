using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Renmei.Domain.Exceptions;
using Renmei.WebApi.Logging;

namespace Renmei.WebApi.ErrorHandling;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (httpContext.Response.HasStarted)
        {
            logger.LogWarning(
                exception,
                "Cannot write ProblemDetails because the HTTP response has already started for {RequestMethod} {RequestPath}.",
                httpContext.Request.Method,
                httpContext.Request.Path.Value);
            return false;
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        if (exception is ValidationException validationException)
        {
            var errors = ProblemDetailsHelper.ToErrorDictionary(validationException.Errors);
            var detail = errors.Count == 0 ? "Validation failed." : null;
            var validationProblem = ProblemDetailsHelper.CreateValidationProblem(httpContext, errors, detail);

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(
                validationProblem,
                options: null,
                contentType: ProblemDetailsHelper.ProblemJsonMediaType,
                cancellationToken: cancellationToken);
            return true;
        }

        var mapped = MapException(exception);
        if (mapped.IsUnhandledServerError)
        {
            var correlationId = CorrelationIdMiddleware.GetCorrelationId(httpContext)
                                ?? httpContext.TraceIdentifier;
            logger.LogError(
                exception,
                "Unhandled exception while processing {RequestMethod} {RequestPath} (CorrelationId: {CorrelationId}).",
                httpContext.Request.Method,
                httpContext.Request.Path.Value,
                correlationId);
        }

        var problem = new ProblemDetails
        {
            Status = mapped.StatusCode,
            Type = mapped.Type,
            Title = mapped.Title,
            Detail = mapped.Detail
        };

        ProblemDetailsHelper.Enrich(httpContext, problem);
        httpContext.Response.StatusCode = mapped.StatusCode;

        await httpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: ProblemDetailsHelper.ProblemJsonMediaType,
            cancellationToken: cancellationToken);

        return true;
    }

    private (int StatusCode, string Type, string Title, string? Detail, bool IsUnhandledServerError) MapException(Exception exception)
    {
        switch (exception)
        {
            case DomainException domainEx:
                return MapDomainException(domainEx);

            case DbUpdateConcurrencyException:
                return (
                    StatusCodes.Status412PreconditionFailed,
                    "precondition-failed",
                    "Concurrency conflict detected.",
                    "The resource was modified by another request.",
                    false);

            case BadHttpRequestException badHttpEx:
            {
                var statusCode = badHttpEx.StatusCode is >= 400 and < 500
                    ? badHttpEx.StatusCode
                    : StatusCodes.Status400BadRequest;
                var isPayloadTooLarge = statusCode == StatusCodes.Status413PayloadTooLarge;
                return (
                    statusCode,
                    isPayloadTooLarge ? "payload-too-large" : "bad-request",
                    isPayloadTooLarge ? "Request payload is too large." : "Invalid HTTP request.",
                    null,
                    false);
            }

            case JsonException:
                return (
                    StatusCodes.Status400BadRequest,
                    "invalid-json",
                    "Malformed JSON payload.",
                    "The request body contains invalid JSON.",
                    false);

            case UnauthorizedAccessException:
                return (
                    StatusCodes.Status401Unauthorized,
                    "unauthorized",
                    "Authentication is required to access this resource.",
                    null,
                    false);

            case KeyNotFoundException:
                return (
                    StatusCodes.Status404NotFound,
                    "resource-not-found",
                    "The requested resource was not found.",
                    null,
                    false);

            default:
                return (
                    StatusCodes.Status500InternalServerError,
                    "internal-server-error",
                    "An unexpected error occurred.",
                    environment.IsDevelopment() ? exception.Message : "An unexpected error occurred on the server.",
                    true);
        }
    }

    private static (int StatusCode, string Type, string Title, string? Detail, bool IsUnhandledServerError) MapDomainException(DomainException domainEx)
    {
        var code = string.IsNullOrWhiteSpace(domainEx.Code) ? "domain-rule-violation" : domainEx.Code;

        if (code is "admin-actor-required" or "user-actor-required")
        {
            return (StatusCodes.Status401Unauthorized, code, "Authentication is required.", domainEx.Message, false);
        }

        if (code.EndsWith("-not-found", StringComparison.Ordinal))
        {
            return (StatusCodes.Status404NotFound, code, "The requested resource was not found.", domainEx.Message, false);
        }

        if (code is "kanji-incomplete-content" or "user-invalid-status" or "user-roles-empty" or "auth-invalid-password-hash")
        {
            return (StatusCodes.Status400BadRequest, code, "Invalid domain operation.", domainEx.Message, false);
        }

        return (StatusCodes.Status409Conflict, code, "Domain rule violation.", domainEx.Message, false);
    }
}
