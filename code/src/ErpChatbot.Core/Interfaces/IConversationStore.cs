namespace ErpChatbot.Core.Interfaces;

/// <summary>
/// Kho hội thoại đã lưu. Khoá luôn gồm người sở hữu, nên không có cách nào đọc hội thoại của người khác qua đây.
/// <paramref name="owner"/> phải lấy từ hệ thống đăng nhập, không lấy từ lời người dùng.
/// Tên hoặc chủ chứa ký tự ngoài chữ không dấu, số, '-', '_' thì ném <see cref="ArgumentException"/>.
/// </summary>
public interface IConversationStore
{
    Task SaveAsync(string owner, string name, string content, CancellationToken cancellationToken = default);

    /// <returns>null nếu người này không có hội thoại tên đó.</returns>
    Task<string?> LoadAsync(string owner, string name, CancellationToken cancellationToken = default);
}
