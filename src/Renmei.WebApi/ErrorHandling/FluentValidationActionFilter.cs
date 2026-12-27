using System.Collections.Concurrent;
using System.Reflection;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Renmei.WebApi.ErrorHandling;

public sealed class FluentValidationActionFilter : IAsyncActionFilter, IOrderedFilter
{
    private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, object, CancellationToken, Task<IReadOnlyList<ValidationFailure>>>> ValidatorInvokers = new();

    // Run ahead of ASP.NET Core's built-in ModelStateInvalidFilter (-2000).
    public int Order => -2005;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (!context.ModelState.IsValid)
        {
            var bindingErrors = ProblemDetailsHelper.ToErrorDictionary(context.ModelState);
            var bindingProblem = ProblemDetailsHelper.CreateValidationProblem(context.HttpContext, bindingErrors);
            context.Result = CreateBadRequestResult(bindingProblem);
            return;
        }

        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (parameter.BindingInfo?.BindingSource == BindingSource.Body
                && parameter.BindingInfo.EmptyBodyBehavior != EmptyBodyBehavior.Allow
                && (!context.ActionArguments.TryGetValue(parameter.Name, out var bodyArg) || bodyArg is null))
            {
                var missingBodyProblem = ProblemDetailsHelper.CreateValidationProblem(
                    context.HttpContext,
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["request"] = ["Request body is required."]
                    });
                context.Result = CreateBadRequestResult(missingBodyProblem);
                return;
            }
        }

        List<ValidationFailure>? failures = null;
        var services = context.HttpContext.RequestServices;
        var cancellationToken = context.HttpContext.RequestAborted;

        foreach (var (_, argument) in context.ActionArguments)
        {
            if (argument is null)
            {
                continue;
            }

            var argumentType = argument.GetType();
            if (IsSkippedSimpleType(argumentType))
            {
                continue;
            }

            var invoker = ValidatorInvokers.GetOrAdd(argumentType, BuildValidatorInvoker);
            var argumentFailures = await invoker(services, argument, cancellationToken);
            if (argumentFailures.Count > 0)
            {
                failures ??= [];
                failures.AddRange(argumentFailures);
            }
        }

        if (failures is { Count: > 0 })
        {
            var problem = ProblemDetailsHelper.CreateValidationProblem(
                context.HttpContext,
                ProblemDetailsHelper.ToErrorDictionary(failures));
            context.Result = CreateBadRequestResult(problem);
            return;
        }

        await next();
    }

    internal static BadRequestObjectResult CreateBadRequestResult(ValidationProblemDetails problemDetails)
    {
        var result = new BadRequestObjectResult(problemDetails);
        result.ContentTypes.Clear();
        result.ContentTypes.Add(ProblemDetailsHelper.ProblemJsonMediaType);
        return result;
    }

    private static bool IsSkippedSimpleType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsPrimitive
               || underlying.IsEnum
               || underlying == typeof(string)
               || underlying == typeof(decimal)
               || underlying == typeof(Guid)
               || underlying == typeof(DateTime)
               || underlying == typeof(DateTimeOffset)
               || underlying == typeof(DateOnly)
               || underlying == typeof(TimeOnly)
               || underlying == typeof(CancellationToken);
    }

    private static Func<IServiceProvider, object, CancellationToken, Task<IReadOnlyList<ValidationFailure>>> BuildValidatorInvoker(Type argumentType)
    {
        var method = typeof(FluentValidationActionFilter)
            .GetMethod(nameof(ValidateTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(argumentType);

        return (sp, instance, ct) =>
            (Task<IReadOnlyList<ValidationFailure>>)method.Invoke(null, [sp, instance, ct])!;
    }

    private static async Task<IReadOnlyList<ValidationFailure>> ValidateTypedAsync<T>(
        IServiceProvider serviceProvider,
        object instance,
        CancellationToken ct)
    {
        var validators = serviceProvider.GetServices<IValidator<T>>().ToArray();
        if (validators.Length == 0)
        {
            return [];
        }

        var validationContext = new ValidationContext<T>((T)instance);
        List<ValidationFailure>? errors = null;

        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(validationContext, ct);
            if (!result.IsValid)
            {
                errors ??= [];
                errors.AddRange(result.Errors);
            }
        }

        return errors is null ? [] : errors;
    }
}
