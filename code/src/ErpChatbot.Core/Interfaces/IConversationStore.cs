namespace ErpChatbot.Core.Interfaces;

public sealed record ConversationSummary(string Id, string Title, DateTimeOffset UpdatedAt);

/// <summary><paramref name="State"/> là chuỗi đóng kín do MAF tạo: kho chỉ cất và trả, không đọc bên trong.</summary>
public sealed record SavedConversation(string Id, string Title, DateTimeOffset UpdatedAt, string State);

/// <summary>
/// Kho hội thoại đã lưu. Khoá luôn gồm người sở hữu, nên không có cách nào đọc hội thoại của người khác qua đây.
/// <paramref name="owner"/> phải lấy từ hệ thống đăng nhập, không lấy từ lời người dùng.
/// Id hoặc chủ chứa ký tự ngoài chữ không dấu, số, '-', '_' thì ném <see cref="ArgumentException"/>.
/// </summary>
public interface IConversationStore
{
    Task SaveAsync(string owner, SavedConversation conversation, CancellationToken cancellationToken = default);

    /// <returns>null nếu người này không có hội thoại đó.</returns>
    Task<SavedConversation?> LoadAsync(string owner, string id, CancellationToken cancellationToken = default);

    /// <returns>Hội thoại của người này, mới nhất trước.</returns>
    Task<IReadOnlyList<ConversationSummary>> ListAsync(string owner, CancellationToken cancellationToken = default);
}
