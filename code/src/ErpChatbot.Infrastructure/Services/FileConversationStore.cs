using System.Text.RegularExpressions;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Infrastructure.Services;

// Mỗi hội thoại là một file <Directory>/<chủ>/<tên>.json.
// shortcut: file trên một máy, không mã hoá; chạy web nhiều server thì thay bằng adapter SQL hoặc AgentSessionStore của MAF Hosting.
public sealed partial class FileConversationStore(IOptions<ConversationOptions> options) : IConversationStore
{
    public async Task SaveAsync(string owner, string name, string content, CancellationToken cancellationToken = default)
    {
        var path = PathOf(owner, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Ghi file tạm rồi đổi tên: tắt máy giữa chừng không làm hỏng bản lưu cũ.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, content, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    public async Task<string?> LoadAsync(string owner, string name, CancellationToken cancellationToken = default)
    {
        var path = PathOf(owner, name);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
    }

    private string PathOf(string owner, string name) =>
        Path.Combine(options.Value.Directory, Safe(owner, nameof(owner)), Safe(name, nameof(name)) + ".json");

    // Chặn "../x", "/etc/..." ở một chỗ duy nhất.
    private static string Safe(string value, string parameter) =>
        SafeSegment().IsMatch(value)
            ? value
            : throw new ArgumentException("Chỉ nhận chữ không dấu, số, '-' và '_' (tối đa 64 ký tự).", parameter);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}\z")]
    private static partial Regex SafeSegment();
}
