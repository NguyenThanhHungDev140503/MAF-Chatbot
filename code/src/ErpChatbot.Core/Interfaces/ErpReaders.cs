using ErpChatbot.Core.Models;

namespace ErpChatbot.Core.Interfaces;

// Hợp đồng chung cho mọi bản cài:
//  - Không có dữ liệu: null hoặc trang rỗng, KHÔNG ném lỗi.
//  - Bị từ chối, hết hạn đăng nhập, ERP không trả lời: ném ErpException.
//  - Người dùng hủy: OperationCanceledException đi thẳng lên.

public interface IInventoryReader
{
    Task<ErpPage<ItemInfo>> SearchItemsAsync(string text, int page = 1, CancellationToken ct = default);

    /// <summary><see cref="StockQuery.MaxQuantity"/> là "nhỏ hơn hoặc bằng".</summary>
    Task<ErpPage<StockInfo>> ListStockAsync(StockQuery query, CancellationToken ct = default);
}

public interface IOrderReader
{
    Task<ErpPage<OrderInfo>> ListOrdersAsync(OrderQuery query, CancellationToken ct = default);
    Task<OrderDetail?> FindOrderAsync(string orderCode, CancellationToken ct = default);
    Task<SalesSummary> GetSalesSummaryAsync(DateRange range, CancellationToken ct = default);
}

public interface ICustomerReader
{
    Task<ErpPage<CustomerInfo>> SearchCustomersAsync(string text, CancellationToken ct = default);
    Task<CustomerDebtInfo?> FindDebtAsync(string customerCode, CancellationToken ct = default);
}

public interface IPurchaseRequestService
{
    Task<PurchaseRequestResult> CreatePurchaseRequestAsync(string productCode, int quantity, CancellationToken ct = default);
    Task<PurchaseRequestResult> GetPurchaseRequestAsync(string requestCode, CancellationToken ct = default);
}
