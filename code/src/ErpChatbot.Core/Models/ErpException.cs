namespace ErpChatbot.Core.Models;

public enum ErpFailure { SessionExpired, Forbidden, Unavailable }

/// <summary>ERP từ chối hoặc không trả lời được. <see cref="Exception.Message"/> chỉ để ghi log, không đưa cho model.</summary>
public sealed class ErpException(ErpFailure failure, string detail, Exception? inner = null) : Exception(detail, inner)
{
    public ErpFailure Failure { get; } = failure;
}
