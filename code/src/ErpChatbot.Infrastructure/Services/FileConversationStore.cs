using System.Text.Json;
using System.Text.RegularExpressions;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Infrastructure.Services;

// Mỗi hội thoại là một file <Directory>/<chủ>/<id>.json.
// shortcut: file trên một máy, không mã hoá, hai cửa sổ cùng mở thì ai lưu sau thắng; chạy web thì thay bằng adapter SQL.
public sealed partial class FileConversationStore(IOptions<ConversationOptions> options) : IConversationStore
{
    public async Task SaveAsync(string owner, SavedConversation conversation, CancellationToken cancellationToken = default)
    {
        var path = PathOf(owner, conversation.Id);
        CreateOwnerOnlyDirectory(Path.GetDirectoryName(path)!);

        // Ghi file tạm rồi đổi tên: tắt máy giữa chừng không làm hỏng bản lưu cũ.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(conversation), cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    public async Task<SavedConversation?> LoadAsync(string owner, string id, CancellationToken cancellationToken = default)
    {
        var path = PathOf(owner, id);
        return File.Exists(path) ? await ReadAsync(path, cancellationToken) : null;
    }

    // shortcut: đọc cả file chỉ để lấy tiêu đề; đổi sang SQL khi mỗi người có hàng trăm hội thoại.
    public async Task<IReadOnlyList<ConversationSummary>> ListAsync(string owner, CancellationToken cancellationToken = default)
    {
        var folder = FolderOf(owner);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        List<ConversationSummary> summaries = [];
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            // File hỏng thì bỏ qua, không làm hỏng cả danh sách.
            if (await ReadAsync(path, cancellationToken) is { } saved)
            {
                // Id lấy theo tên file để số chọn trong danh sách luôn mở đúng file đó.
                summaries.Add(new ConversationSummary(Path.GetFileNameWithoutExtension(path), saved.Title, saved.UpdatedAt));
            }
        }

        return summaries.OrderByDescending(s => s.UpdatedAt).ToList();
    }

    private static async Task<SavedConversation?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<SavedConversation>(await File.ReadAllTextAsync(path, cancellationToken));
            return saved is { Id: not null, Title: not null, State: not null } ? saved : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Trên đĩa có cả kết quả công nợ: chỉ tài khoản chạy chương trình được đọc.
    private static void CreateOwnerOnlyDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private string FolderOf(string owner) => Path.Combine(options.Value.Directory, Safe(owner, nameof(owner)));

    private string PathOf(string owner, string id) => Path.Combine(FolderOf(owner), Safe(id, nameof(id)) + ".json");

    // Chặn "../x", "/etc/..." ở một chỗ duy nhất.
    private static string Safe(string value, string parameter) =>
        SafeSegment().IsMatch(value)
            ? value
            : throw new ArgumentException("Chỉ nhận chữ không dấu, số, '-' và '_' (tối đa 64 ký tự).", parameter);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}\z")]
    private static partial Regex SafeSegment();
}
