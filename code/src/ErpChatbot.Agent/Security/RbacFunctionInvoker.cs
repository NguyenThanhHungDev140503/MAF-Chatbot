using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ErpChatbot.Agent.Security;

public record ToolSecurityError(string Error, string Message);

public static class RbacFunctionInvoker
{
    // Thông điệp an toàn đưa vào event; chi tiết exception (có thể chứa SQL) chỉ ghi log.
    public const string ToolFailedMessage = "Tool gặp lỗi khi thực thi.";

    private static bool AppearsInConversation(string value, IList<ChatMessage> messages) =>
        messages.Any(m =>
            (m.Role == ChatRole.User && m.Text.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
            m.Contents.OfType<FunctionResultContent>().Any(r =>
                r.Result?.ToString()?.Contains(value, StringComparison.OrdinalIgnoreCase) == true));

    public static Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> CreateInvoker(
        IUserContext userContext,
        ToolCatalog catalog,
        ILogger? logger = null)
    {
        return async (ctx, ct) =>
        {
            string toolName = ctx.Function.Name;

            // Fail-Secure: Từ chối mặc định nếu tool chưa đăng ký quyền hạn trong hệ thống
            var requiredPermission = catalog.PermissionOf(toolName);
            if (requiredPermission is null)
            {
                string errorMsg = $"Tool '{toolName}' chưa được đăng ký quyền hạn trong hệ thống (Default Deny / Fail-Secure).";
                return new ToolSecurityError("PermissionDenied", errorMsg);
            }

            // Kiểm tra phân quyền NIST RBAC
            if (!userContext.HasPermission(requiredPermission))
            {
                string rolesStr = string.Join(", ", userContext.CurrentUser.Roles.Select(r => r.Name));
                string errorMsg = $"Người dùng '{userContext.CurrentUser.Username}' (vai trò: {rolesStr}) không có quyền '{requiredPermission}' để thực thi tool '{toolName}'.";
                return new ToolSecurityError("PermissionDenied", errorMsg);
            }

            // Chống model tự bịa mã: mã phải có trong lời người dùng hoặc kết quả tool trước đó (không phụ thuộc ngôn ngữ).
            // shortcut: so khớp chuỗi con không phân biệt hoa thường, người dùng gõ "SP001" sẽ bị hỏi lại; nâng cấp khi cần chuẩn hóa mã.
            foreach (var argName in catalog.GroundedArgumentsOf(toolName))
            {
                var value = ctx.Arguments.TryGetValue(argName, out var raw) ? raw?.ToString()?.Trim() : null;
                if (string.IsNullOrEmpty(value) || !AppearsInConversation(value, ctx.Messages))
                {
                    return new ToolSecurityError(
                        "ArgumentNotInRequest",
                        $"Giá trị '{value}' của tham số '{argName}' không có trong câu hỏi của người dùng. Không tự đoán: hãy hỏi lại người dùng mã chính xác, hoặc trả lời thẳng nếu không cần tra cứu.");
                }
            }

            try
            {
                return await ctx.Function.InvokeAsync(ctx.Arguments, ct);
            }
            // Hủy (Ctrl+C) không phải lỗi tool: để OperationCanceledException đi thẳng lên, không làm sạch, không log lỗi.
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "Tool {Tool} lỗi khi thực thi", toolName);
                // Ném lại một lỗi đã làm sạch: lỗi gốc (có thể chứa SQL) chỉ nằm trong log. Nếu ném lại nguyên văn,
                // lớp OpenTelemetry sẽ ghi Message vào StatusDescription của span và gửi ra collector.
                throw new InvalidOperationException(ToolFailedMessage);
            }
        };
    }
}
