namespace ErpChatbot.Core.Models;

// Operation là "run" (RunAsync) hoặc "stream" (RunStreamingAsync).
public sealed record AuditEntry(DateTimeOffset At, string User, string Operation, long DurationMs, bool Success, string? Prompt);
