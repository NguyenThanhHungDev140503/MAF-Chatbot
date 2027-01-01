using ErpChatbot.Agent.Context;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Interfaces;

namespace ErpChatbot.Tests.Agent.TestSupport;

public static class TestToolCatalog
{
    // "Hôm nay" cố định để kỳ "tháng trước" ra tháng 10/2026, khớp đơn mẫu trong ERP giả.
    public static readonly BusinessClock Clock = new(new FixedTime(new DateTimeOffset(2026, 11, 16, 3, 0, 0, TimeSpan.Zero)));

    public static IReadOnlyList<IErpTool> AllTools<TErp>(TErp erp)
        where TErp : IInventoryReader, IOrderReader, ICustomerReader, IPurchaseRequestService =>
    [
        new SearchItemsTool(erp),
        new GetStockTool(erp),
        new ListLowStockTool(erp),
        new ListOrdersTool(erp, erp, Clock),
        new GetOrderTool(erp),
        new GetCustomerDebtTool(erp),
        new GetSalesSummaryTool(erp, Clock),
        new CreatePurchaseRequestTool(erp),
        new GetPurchaseRequestTool(erp),
    ];

    public static ToolCatalog Default<TErp>(TErp erp)
        where TErp : IInventoryReader, IOrderReader, ICustomerReader, IPurchaseRequestService => new(AllTools(erp));
}

public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
