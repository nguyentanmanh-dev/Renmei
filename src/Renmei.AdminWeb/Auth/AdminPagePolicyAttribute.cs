namespace Renmei.AdminWeb.Auth;

/// <summary>
/// Khai báo chính sách phân quyền Blazor cấp trang (EditorOrAdmin hoặc AdminOnly) được thực thi bên trong
/// circuit tương tác thông qua AdminAuthorizeRouteView và AdminRoleGuard, cho phép trình duyệt F5 tải lại
/// deep-link mượt mà khi JWT được bảo vệ trong ProtectedSessionStorage.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class AdminPagePolicyAttribute : Attribute
{
    public AdminPagePolicyAttribute(string policy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);
        Policy = policy;
    }

    public string Policy { get; }
}
