using System.Diagnostics;
using Serilog.Context;

namespace Renmei.WebApi.Logging;

public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "CorrelationId";
    private const int MaxHeaderLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var correlationId = ResolveCorrelationId(context);
        context.TraceIdentifier = correlationId;
        context.Items[ItemKey] = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty(ItemKey, correlationId))
        {
            await next(context);
        }
    }

    public static string? GetCorrelationId(HttpContext? context)
        => context?.Items.TryGetValue(ItemKey, out var value) == true ? value as string : null;

    private static string ResolveCorrelationId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(HeaderName, out var values) && values.Count == 1)
        {
            var candidate = values[0]?.Trim();
            if (IsValidCorrelationId(candidate))
            {
                return candidate!;
            }
        }

        var activityId = Activity.Current?.TraceId.ToString();
        if (!string.IsNullOrWhiteSpace(activityId))
        {
            return activityId;
        }

        return !string.IsNullOrWhiteSpace(context.TraceIdentifier)
            ? context.TraceIdentifier
            : Guid.NewGuid().ToString("N");
    }

    public static bool IsValidCorrelationId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxHeaderLength)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }
}
