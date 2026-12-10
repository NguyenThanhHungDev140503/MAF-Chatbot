using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent.TestSupport;

public static class TestAgentFactory
{
    // Dựng service y như composition root nhưng không có bước middleware nào (steps rỗng).
    public static ErpAgentService Create(IChatClient chat, IErpDataService erp, IUserContext user, IOptions<ErpOptions> opts)
    {
        var catalog = TestToolCatalog.Default(erp);
        var pipeline = TestToolGuards.Pipeline(chat, catalog, user, [], opts);
        return new ErpAgentService(pipeline, new ApprovalGate(catalog, user, opts));
    }
}
