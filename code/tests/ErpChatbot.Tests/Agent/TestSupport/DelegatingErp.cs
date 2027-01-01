using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Infrastructure.Services;

namespace ErpChatbot.Tests.Agent.TestSupport;

// ERP giả cho test: mặc định đi qua InMemory, test chỉ ghi đè đúng hàm cần giả lập.
public class DelegatingErp : IInventoryReader, IOrderReader, ICustomerReader, IPurchaseRequestService
{
    protected InMemoryErpDataService Inner { get; } = new();

    public virtual Task<ErpPage<ItemInfo>> SearchItemsAsync(string text, int page = 1, CancellationToken ct = default) => Inner.SearchItemsAsync(text, page, ct);
    public virtual Task<ErpPage<StockInfo>> ListStockAsync(StockQuery query, CancellationToken ct = default) => Inner.ListStockAsync(query, ct);
    public virtual Task<ErpPage<OrderInfo>> ListOrdersAsync(OrderQuery query, CancellationToken ct = default) => Inner.ListOrdersAsync(query, ct);
    public virtual Task<OrderDetail?> FindOrderAsync(string orderCode, CancellationToken ct = default) => Inner.FindOrderAsync(orderCode, ct);
    public virtual Task<SalesSummary> GetSalesSummaryAsync(DateRange range, CancellationToken ct = default) => Inner.GetSalesSummaryAsync(range, ct);
    public virtual Task<ErpPage<CustomerInfo>> SearchCustomersAsync(string text, CancellationToken ct = default) => Inner.SearchCustomersAsync(text, ct);
    public virtual Task<CustomerDebtInfo?> FindDebtAsync(string customerCode, CancellationToken ct = default) => Inner.FindDebtAsync(customerCode, ct);
    public virtual Task<PurchaseRequestResult> CreatePurchaseRequestAsync(string productCode, int quantity, CancellationToken ct = default) => Inner.CreatePurchaseRequestAsync(productCode, quantity, ct);
    public virtual Task<PurchaseRequestResult> GetPurchaseRequestAsync(string requestCode, CancellationToken ct = default) => Inner.GetPurchaseRequestAsync(requestCode, ct);
}
