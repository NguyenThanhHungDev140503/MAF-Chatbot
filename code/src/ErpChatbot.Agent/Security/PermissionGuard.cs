using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Security;

// Chốt quyền (NIST RBAC): không có quyền hoặc tool chưa đăng ký quyền thì từ chối, tool không chạy.
public sealed class PermissionGuard(IUserContext userContext, ToolCatalog catalog) : IToolGuard
{
    public int Order => 100;

    public ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct)
    {
        string toolName = ctx.Function.Name;

        // Fail-Secure: Từ chối mặc định nếu tool chưa đăng ký quyền hạn trong hệ thống
        var requiredPermission = catalog.Find(toolName)?.Permission;
        if (requiredPermission is null)
        {
            string errorMsg = $"Tool '{toolName}' chưa được đăng ký quyền hạn trong hệ thống (Default Deny / Fail-Secure).";
            return ValueTask.FromResult<object?>(new ToolSecurityError("PermissionDenied", errorMsg));
        }

        if (!userContext.HasPermission(requiredPermission))
        {
            string rolesStr = string.Join(", ", userContext.CurrentUser.Roles.Select(r => r.Name));
            string errorMsg = $"Người dùng '{userContext.CurrentUser.Username}' (vai trò: {rolesStr}) không có quyền '{requiredPermission}' để thực thi tool '{toolName}'.";
            return ValueTask.FromResult<object?>(new ToolSecurityError("PermissionDenied", errorMsg));
        }

        return next();
    }
}
