using ErpChatbot.Agent.Tools;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Security;

// Chống model tự bịa mã: mã phải có trong lời người dùng hoặc kết quả tool trước đó (không phụ thuộc ngôn ngữ).
// shortcut: so khớp chuỗi con không phân biệt hoa thường, người dùng gõ "SP001" sẽ bị hỏi lại; nâng cấp khi cần chuẩn hóa mã.
public sealed class GroundingGuard(ToolCatalog catalog) : IToolGuard
{
    public int Order => 200;

    public ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct)
    {
        foreach (var argName in catalog.Find(ctx.Function.Name)?.GroundedArguments ?? [])
        {
            var value = ctx.Arguments.TryGetValue(argName, out var raw) ? raw?.ToString()?.Trim() : null;
            if (string.IsNullOrEmpty(value) || !AppearsInConversation(value, ctx.Messages))
            {
                return ValueTask.FromResult<object?>(new ToolSecurityError(
                    "ArgumentNotInRequest",
                    $"Giá trị '{value}' của tham số '{argName}' không có trong câu hỏi của người dùng. Không tự đoán: hãy hỏi lại người dùng mã chính xác, hoặc trả lời thẳng nếu không cần tra cứu."));
            }
        }

        return next();
    }

    private static bool AppearsInConversation(string value, IList<ChatMessage> messages) =>
        messages.Any(m =>
            (m.Role == ChatRole.User && m.Text.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
            m.Contents.OfType<FunctionResultContent>().Any(r =>
                r.Result?.ToString()?.Contains(value, StringComparison.OrdinalIgnoreCase) == true));
}
