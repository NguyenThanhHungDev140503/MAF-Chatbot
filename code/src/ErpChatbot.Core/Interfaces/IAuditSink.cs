using ErpChatbot.Core.Models;

namespace ErpChatbot.Core.Interfaces;

public interface IAuditSink
{
    void Record(AuditEntry entry);
}
