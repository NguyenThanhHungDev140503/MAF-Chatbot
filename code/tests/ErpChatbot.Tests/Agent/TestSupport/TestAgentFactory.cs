using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Infrastructure.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Agent.TestSupport;

public static class TestAgentFactory
{
    // Dựng service y như composition root nhưng không có bước middleware nào (steps rỗng).
    // Không truyền store thì dùng thư mục tạm; thư mục chỉ được tạo khi test thật sự lưu.
    public static ErpAgentService Create<TErp>(IChatClient chat, TErp erp, IUserContext user, IOptions<ErpOptions> opts, IConversationStore? store = null)
        where TErp : IInventoryReader, IOrderReader, ICustomerReader, IPurchaseRequestService
    {
        var catalog = TestToolCatalog.Default(erp);
        var pipeline = TestToolGuards.Pipeline(chat, catalog, user, [], opts);
        store ??= new FileConversationStore(Options.Create(new ConversationOptions
        {
            Directory = Path.Combine(Path.GetTempPath(), "erp-test-conversations", Guid.NewGuid().ToString("N")),
        }));
        return new ErpAgentService(pipeline, new ApprovalGate(catalog, user, opts), store, user);
    }
}
