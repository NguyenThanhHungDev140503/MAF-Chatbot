using System.Text.Json;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Infrastructure.Services;

public sealed class FileAuditSink(IOptions<AuditOptions> options) : IAuditSink
{
    // UnsafeRelaxedJsonEscaping: giữ tiếng Việt nguyên dạng cho dễ đọc; xuống dòng và dấu " vẫn được escape nên mỗi entry vẫn đúng một dòng.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly object _gate = new();

    // Mỗi entry là đúng một dòng JSON; lock để các lượt ghi song song không xen dòng nhau.
    public void Record(AuditEntry entry)
    {
        var line = JsonSerializer.Serialize(entry, JsonOptions) + "\n";
        var path = Path.GetFullPath(options.Value.FilePath);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // FileShare.ReadWrite: hai process cùng ghi (hai cửa sổ CLI) không còn đụng IOException do khóa độc quyền.
            // shortcut: dòng nhỏ và O_APPEND của Linux giữ mỗi dòng nguyên vẹn; nếu chạy nhiều process trên Windows thì chuyển sang sink có hàng đợi/DB.
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(line));
        }
    }
}
