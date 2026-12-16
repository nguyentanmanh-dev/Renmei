using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Renmei.Domain.Learning;

namespace Renmei.Infrastructure.Persistence;

/// <summary>
/// SQL Server lưu kiểu datetime2 không đính kèm cờ múi giờ khiến ADO.NET trả về DateTimeKind.Unspecified khi đọc ra.
/// Interceptor này gắn chuẩn DateTimeKind.Utc cho mọi thuộc tính DateTime / DateTime? ngay khi EF Core khởi tạo thực thể.
/// </summary>
public sealed class UtcDateTimeMaterializationInterceptor : IMaterializationInterceptor
{
    public static readonly UtcDateTimeMaterializationInterceptor Instance = new();

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> DateTimePropertiesCache = new();

    private UtcDateTimeMaterializationInterceptor() { }

    public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
    {
        NormalizeEntityDateTimesToUtc(entity);
        return entity;
    }

    internal static void NormalizeEntityDateTimesToUtc(object entity)
    {
        var properties = DateTimePropertiesCache.GetOrAdd(entity.GetType(), static type =>
            type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(p => p is { CanRead: true, CanWrite: true }
                            && p.GetIndexParameters().Length == 0
                            && (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?)))
                .ToArray());

        foreach (var prop in properties)
        {
            var current = prop.GetValue(entity);
            if (current is DateTime dt && dt.Kind != DateTimeKind.Utc)
            {
                prop.SetValue(entity, StudyDateResolver.NormalizeToUtc(dt));
            }
        }
    }
}
