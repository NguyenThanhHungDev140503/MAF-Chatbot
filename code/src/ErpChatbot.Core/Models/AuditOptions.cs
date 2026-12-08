namespace ErpChatbot.Core.Models;

public sealed class AuditOptions
{
    public const string SectionName = "Audit";

    public string FilePath { get; set; } = "logs/audit.jsonl";

    // Mặc định không ghi nội dung câu hỏi vào audit.
    public bool IncludePrompt { get; set; }
}
