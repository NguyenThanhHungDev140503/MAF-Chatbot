using System.Text.Json;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Services;

// Trí nhớ của MỘT hội thoại: session, chủ, tiêu đề, ghi bù và lưu.
// Chủ được chốt lúc tạo, không đọc lại lúc lưu, nên dữ liệu người này không rơi vào thư mục người kia.
internal sealed class Conversation(AIAgent agent, AgentSession session, string owner, string id, string? title = null)
{
    private const int MaxTitleLength = 60;
    private const string UnknownOutcomeMessage =
        "Không rõ kết quả: thao tác đã được duyệt nhưng bị ngắt giữa chừng. Hãy kiểm tra trong ERP trước khi làm lại.";

    private string? _title = title;

    public string Owner => owner;
    public AgentSession Session => session;

    public IReadOnlyList<HistoryEntry> History
    {
        get
        {
            if (!session.TryGetInMemoryChatHistory(out var messages))
            {
                return [];
            }

            // Bỏ tin "tool": kết quả thô có thể chứa dữ liệu hoặc lỗi không dành cho người xem.
            return messages
                .Where(m => m.Role != ChatRole.Tool)
                .Select(m => new HistoryEntry(m.Role.Value, string.Join(" ", m.Contents.Select(Describe).Where(t => t.Length > 0))))
                .Where(entry => entry.Text.Length > 0)
                .ToList();
        }
    }

    // Tiêu đề là câu hỏi đầu tiên.
    public void NameAfter(string prompt) =>
        _title ??= prompt.Trim() is var text && text.Length > MaxTitleLength ? text[..MaxTitleLength] : text;

    // MAF chỉ ghi lịch sử khi cả vòng chạy xong. Vòng duyệt bị ngắt mà không ghi bù thì lượt sau MAF báo model là
    // "bị từ chối", dù ERP có thể đã tạo phiếu, và người dùng sẽ đặt lại lần nữa.
    public void RecordInterruptedApproval(ChatMessage approvalAnswers, IReadOnlyDictionary<string, FunctionResultContent> seenResults)
    {
        if (!session.TryGetInMemoryChatHistory(out var history))
        {
            return;
        }

        // MAF đã kịp ghi vòng này rồi mới lỗi thì không ghi lần hai.
        var recorded = history.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet();
        var answers = approvalAnswers.Contents.OfType<ToolApprovalResponseContent>()
            .Where(a => a.ToolCall is FunctionCallContent && !recorded.Contains(a.ToolCall.CallId))
            .ToList();
        if (answers.Count == 0)
        {
            return;
        }

        history.Add(approvalAnswers);
        history.Add(new ChatMessage(ChatRole.Assistant, [.. answers.Select(a => a.ToolCall)]));
        history.Add(new ChatMessage(ChatRole.Tool, [.. answers.Select(a =>
            seenResults.GetValueOrDefault(a.ToolCall.CallId)
            ?? new FunctionResultContent(a.ToolCall.CallId, a.Approved ? UnknownOutcomeMessage : a.Reason))]));
        session.SetInMemoryChatHistory(history);
    }

    public async Task SaveAsync(IConversationStore store, CancellationToken cancellationToken)
    {
        JsonElement state = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken);
        await store.SaveAsync(owner, new SavedConversation(id, _title ?? "(chưa đặt tên)", DateTimeOffset.Now, state.GetRawText()), cancellationToken);
    }

    private static string Describe(AIContent content) => content switch
    {
        TextContent text => text.Text,
        FunctionCallContent call => $"[gọi {call.Name}]",
        _ => "",
    };
}
