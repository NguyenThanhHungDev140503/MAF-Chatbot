using System.Text.RegularExpressions;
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
        var tool = catalog.Find(ctx.Function.Name);
        foreach (var argName in tool?.GroundedArguments ?? [])
        {
            var value = Value(ctx, argName);
            if (string.IsNullOrEmpty(value) || !AppearsInConversation(value, ctx.Messages))
            {
                return Reject(argName);
            }
        }

        foreach (var argName in tool?.NameOrCodeArguments ?? [])
        {
            var value = Value(ctx, argName);
            if (value is not null && LooksLikeCode.IsMatch(value) && !AppearsInConversation(value, ctx.Messages))
            {
                return Reject(argName);
            }
        }

        return next();
    }

    private static readonly Regex LooksLikeCode = new(@"^[A-Za-z]{2}-\d+$", RegexOptions.Compiled);

    private static string? Value(FunctionInvocationContext ctx, string argName) =>
        ctx.Arguments.TryGetValue(argName, out var raw) ? raw?.ToString()?.Trim() : null;

    // Không chép giá trị model đưa vào: câu này nằm lại trong lịch sử và sẽ bị coi là "mã đã xuất hiện".
    private static ValueTask<object?> Reject(string argName) =>
        ValueTask.FromResult<object?>(new ToolSecurityError(
            "ArgumentNotInRequest",
            $"Giá trị của tham số '{argName}' không có trong câu hỏi của người dùng. Không tự đoán: hãy hỏi lại người dùng mã chính xác, hoặc trả lời thẳng nếu không cần tra cứu."));

    private static bool AppearsInConversation(string value, IList<ChatMessage> messages) =>
        messages.Any(m =>
            (m.Role == ChatRole.User && m.Text.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
            m.Contents.OfType<FunctionResultContent>().Any(r =>
                r.Result?.ToString()?.Contains(value, StringComparison.OrdinalIgnoreCase) == true));
}
