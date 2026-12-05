namespace Renmei.WebApi.ErrorHandling;

public static class ErrorHandlingExtensions
{
    public static IServiceCollection AddRenmeiErrorHandling(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
                ProblemDetailsHelper.Enrich(ctx.HttpContext, ctx.ProblemDetails);
        });

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.Configure<ExceptionHandlerOptions>(options =>
        {
            options.SuppressDiagnosticsCallback = static _ => true;
        });

        return services;
    }

    public static IMvcBuilder AddRenmeiValidation(this IMvcBuilder mvcBuilder)
    {
        ArgumentNullException.ThrowIfNull(mvcBuilder);

        mvcBuilder.AddMvcOptions(options =>
        {
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;

            for (var i = options.ModelValidatorProviders.Count - 1; i >= 0; i--)
            {
                if (options.ModelValidatorProviders[i].GetType().Name.Contains("DataAnnotations", StringComparison.Ordinal))
                {
                    options.ModelValidatorProviders.RemoveAt(i);
                }
            }

            options.Filters.Add<FluentValidationActionFilter>();
        });

        mvcBuilder.ConfigureApiBehaviorOptions(options =>
        {
            options.InvalidModelStateResponseFactory = actionContext =>
            {
                var errors = ProblemDetailsHelper.ToErrorDictionary(actionContext.ModelState);
                var problem = ProblemDetailsHelper.CreateValidationProblem(actionContext.HttpContext, errors);
                return FluentValidationActionFilter.CreateBadRequestResult(problem);
            };
        });

        return mvcBuilder;
    }
}
