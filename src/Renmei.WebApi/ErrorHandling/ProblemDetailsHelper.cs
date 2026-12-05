using System.Text.Json;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Renmei.WebApi.Logging;

namespace Renmei.WebApi.ErrorHandling;

public static class ProblemDetailsHelper
{
    public const string ProblemJsonMediaType = "application/problem+json";
    public const string ValidationErrorType = "validation-error";
    public const string ValidationErrorTitle = "One or more validation errors occurred.";

    public static void Enrich(HttpContext httpContext, ProblemDetails problemDetails)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(problemDetails);

        problemDetails.Instance ??= httpContext.Request.Path.HasValue
            ? httpContext.Request.Path.Value
            : "/";

        var correlationId = CorrelationIdMiddleware.GetCorrelationId(httpContext)
                            ?? httpContext.TraceIdentifier;

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            problemDetails.Extensions["correlationId"] = correlationId;
        }
    }

    public static ValidationProblemDetails CreateValidationProblem(
        HttpContext httpContext,
        IDictionary<string, string[]> errors,
        string? detail = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(errors);

        var problem = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Type = ValidationErrorType,
            Title = ValidationErrorTitle,
            Detail = detail
        };

        Enrich(httpContext, problem);
        return problem;
    }

    public static IDictionary<string, string[]> ToErrorDictionary(IEnumerable<ValidationFailure> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        return failures
            .GroupBy(f => ToCamelCasePropertyPath(f.PropertyName), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(f => string.IsNullOrWhiteSpace(f.ErrorMessage) ? "The input was not valid." : f.ErrorMessage)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal);
    }

    public static IDictionary<string, string[]> ToErrorDictionary(ModelStateDictionary modelState)
    {
        ArgumentNullException.ThrowIfNull(modelState);

        var grouped = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var (rawKey, entry) in modelState)
        {
            if (entry.Errors.Count == 0)
            {
                continue;
            }

            var key = ToCamelCasePropertyPath(rawKey);
            if (!grouped.TryGetValue(key, out var messages))
            {
                messages = [];
                grouped[key] = messages;
            }

            foreach (var error in entry.Errors)
            {
                var message = string.IsNullOrWhiteSpace(error.ErrorMessage)
                    ? "The input was not valid."
                    : error.ErrorMessage;

                if (!messages.Contains(message, StringComparer.Ordinal))
                {
                    messages.Add(message);
                }
            }
        }

        return grouped.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToArray(), StringComparer.Ordinal);
    }

    public static string ToCamelCasePropertyPath(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey) || rawKey == "$")
        {
            return "request";
        }

        var trimmed = rawKey.Trim();
        if (trimmed.StartsWith("$.", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
        }

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "request";
        }

        var segments = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return "request";
        }

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var bracketIndex = segment.IndexOf('[');
            if (bracketIndex == 0)
            {
                continue;
            }

            if (bracketIndex > 0)
            {
                var prefix = JsonNamingPolicy.CamelCase.ConvertName(segment[..bracketIndex]);
                segments[i] = string.Concat(prefix, segment.AsSpan(bracketIndex));
            }
            else
            {
                segments[i] = JsonNamingPolicy.CamelCase.ConvertName(segment);
            }
        }

        return string.Join('.', segments);
    }
}
