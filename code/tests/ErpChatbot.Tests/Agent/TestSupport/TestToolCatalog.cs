using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;

namespace ErpChatbot.Tests.Agent.TestSupport;

public static class TestToolCatalog
{
    public static IReadOnlyList<IErpTool> AllTools(IErpDataService erp) =>
    [
        new GetStockTool(erp),
        new ListLowStockTool(erp),
        new GetOrderStatusTool(erp),
        new GetCustomerDebtTool(erp),
        new CreatePurchaseRequestTool(erp),
        new GetPurchaseRequestTool(erp),
    ];

    public static ToolCatalog Default(IErpDataService erp) => new(AllTools(erp));
}
