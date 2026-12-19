namespace ErpChatbot.Core.Models;

/// <summary>Một dòng lịch sử để hiển thị. Không bao giờ chứa kết quả thô của tool.</summary>
public sealed record HistoryEntry(string Role, string Text);
