using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Serilog.Core;
using Serilog.Events;

namespace Renmei.WebApi.Logging;

public sealed class SensitiveDataDestructuringPolicy : IDestructuringPolicy
{
    public const string RedactedPlaceholder = "[REDACTED]";

    private static readonly HashSet<string> ExactSensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Password",
        "PasswordHash",
        "NewPassword",
        "OldPassword",
        "CurrentPassword",
        "RefreshToken",
        "AccessToken",
        "Token",
        "TokenHash",
        "ReplacedByTokenHash",
        "SigningKey",
        "Secret",
        "ClientSecret",
        "ApiKey",
        "Authorization",
        "ConnectionString",
        "Email",
        "MessageText",
        "MessageBody",
        "MessageContent"
    };

    private static readonly string[] SensitiveStringSuffixes =
    [
        "Password",
        "PasswordHash",
        "RefreshToken",
        "AccessToken",
        "TokenHash",
        "SigningKey",
        "Secret",
        "ApiKey"
    ];

    private static readonly ConcurrentDictionary<Type, PropertyPlan?> PlanCache = new();

    private sealed record PropertyEntry(PropertyInfo Property, bool IsSensitive);
    private sealed record PropertyPlan(IReadOnlyList<PropertyEntry> Properties);

    public bool TryDestructure(
        object value,
        ILogEventPropertyValueFactory propertyValueFactory,
        [NotNullWhen(true)] out LogEventPropertyValue? result)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(propertyValueFactory);

        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || value is System.Collections.IEnumerable)
        {
            result = null;
            return false;
        }

        var plan = PlanCache.GetOrAdd(type, BuildPlan);
        if (plan is null)
        {
            result = null;
            return false;
        }

        var logProperties = new List<LogEventProperty>(plan.Properties.Count);
        foreach (var entry in plan.Properties)
        {
            if (entry.IsSensitive)
            {
                logProperties.Add(new LogEventProperty(entry.Property.Name, new ScalarValue(RedactedPlaceholder)));
                continue;
            }

            object? propValue;
            try
            {
                propValue = entry.Property.GetValue(value);
            }
            catch (Exception ex) when (ex is TargetInvocationException or MemberAccessException)
            {
                continue;
            }

            logProperties.Add(new LogEventProperty(
                entry.Property.Name,
                propertyValueFactory.CreatePropertyValue(propValue, destructureObjects: true)));
        }

        result = new StructureValue(logProperties, type.Name);
        return true;
    }

    private static PropertyPlan? BuildPlan(Type type)
    {
        var props = type
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Select(p => new PropertyEntry(p, IsSensitiveProperty(p)))
            .ToList();

        return props.Any(p => p.IsSensitive) ? new PropertyPlan(props) : null;
    }

    private static bool IsSensitiveProperty(PropertyInfo property)
    {
        if (ExactSensitiveNames.Contains(property.Name))
        {
            return true;
        }

        if (property.PropertyType == typeof(string))
        {
            foreach (var suffix in SensitiveStringSuffixes)
            {
                if (property.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
