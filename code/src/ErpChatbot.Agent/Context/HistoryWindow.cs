using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Context;

// Chỉ gửi N lượt gần nhất cho model. Một lượt bắt đầu ở tin người dùng GÕ CHỮ; câu trả lời duyệt cũng mang role user
// nhưng không mở lượt mới, nên lời gọi tool, yêu cầu duyệt và kết quả của chúng không bao giờ bị tách đôi.
// Không dùng CompactionProvider của MAF (còn thử nghiệm): nó làm mất câu trả lời duyệt khi một lượt phải duyệt hai lần.
internal static class HistoryWindow
{
    public static IEnumerable<ChatMessage> LastTurns(IEnumerable<ChatMessage> history, int maxTurns)
    {
        var messages = history.ToList();
        var turnStarts = Enumerable.Range(0, messages.Count)
            .Where(i => messages[i].Role == ChatRole.User && messages[i].Contents.OfType<TextContent>().Any())
            .ToList();

        return turnStarts.Count <= maxTurns ? messages : messages.Skip(turnStarts[^maxTurns]);
    }
}
