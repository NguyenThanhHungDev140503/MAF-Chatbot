using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;

namespace ErpChatbot.Tests.Agent.TestSupport;

public sealed class InMemoryAuditSink : IAuditSink
{
    private readonly object _gate = new();
    private readonly List<AuditEntry> _entries = new();

    public List<AuditEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToList();
            }
        }
    }

    public void Record(AuditEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }
}
