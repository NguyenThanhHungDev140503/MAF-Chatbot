using System.Text.RegularExpressions;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;

namespace ErpChatbot.Infrastructure.Http;

// Mỗi class chỉ lo địa chỉ và tên cột của một nghiệp vụ. Kiểu đọc JSON là private: cột không khai báo
// (giá vốn, tài khoản ngân hàng, ghi chú nội bộ) không có đường ra ngoài.

internal sealed record ApiPage<T>(int Page, int Total, List<T> Items)
{
    public ErpPage<TOut> To<TOut>(Func<T, TOut> map) => new([.. Items.Select(map)], Total, Page);
}

internal static class ErpCode
{
    private static readonly Regex Safe = new(@"^[A-Za-z0-9-]+$", RegexOptions.Compiled);

    // Mã đi vào đường dẫn: rỗng hay ".." sẽ gọi nhầm địa chỉ khác.
    public static bool IsSafe(string code) => Safe.IsMatch(code);
}

public sealed class HttpInventoryReader(ErpApiClient api) : IInventoryReader
{
    public async Task<ErpPage<ItemInfo>> SearchItemsAsync(string text, int page = 1, CancellationToken ct = default) =>
        (await api.GetAsync<ApiPage<ItemInfo>>("api/items", ct, ("q", text), ("page", page), ("pageSize", ErpPage<ItemInfo>.MaxRows)))
        .To(i => i);

    public async Task<ErpPage<StockInfo>> ListStockAsync(StockQuery query, CancellationToken ct = default) =>
        (await api.GetAsync<ApiPage<Stock>>("api/stock", ct, ("itemCode", query.ItemCode), ("warehouse", query.Warehouse),
            ("maxQty", query.MaxQuantity), ("page", query.Page), ("pageSize", ErpPage<StockInfo>.MaxRows)))
        .To(s => new StockInfo(s.ItemCode, s.ItemName, s.QtyOnHand, s.Unit, s.WarehouseName, s.WarehouseCode));

    private sealed record Stock(string ItemCode, string ItemName, string WarehouseCode, string WarehouseName, int QtyOnHand, string Unit);
}

public sealed class HttpOrderReader(ErpApiClient api) : IOrderReader
{
    public async Task<ErpPage<OrderInfo>> ListOrdersAsync(OrderQuery query, CancellationToken ct = default) =>
        (await api.GetAsync<ApiPage<Order>>("api/orders", ct, ("customerCode", query.CustomerCode), ("status", query.Status),
            ("from", query.Range.From), ("to", query.Range.To), ("page", query.Page), ("pageSize", ErpPage<OrderInfo>.MaxRows)))
        .To(o => new OrderInfo(o.OrderCode, o.CustomerName, o.OrderDate, o.DeliveryDate, o.Status, o.TotalAmount));

    public async Task<OrderDetail?> FindOrderAsync(string orderCode, CancellationToken ct = default)
    {
        if (!ErpCode.IsSafe(orderCode)) return null;
        var o = await api.FindAsync<Detail>($"api/orders/{orderCode}", ct);
        return o is null ? null : new OrderDetail(
            new OrderInfo(o.OrderCode, o.CustomerName, o.OrderDate, o.DeliveryDate, o.Status, o.TotalAmount),
            [.. o.Lines.Select(l => new OrderLine(l.ItemCode, l.ItemName, l.Qty, l.UnitPrice))]);
    }

    public Task<SalesSummary> GetSalesSummaryAsync(DateRange range, CancellationToken ct = default) =>
        // API bắt buộc có from/to: "tất cả" là khoảng rộng nhất.
        api.GetAsync<SalesSummary>("api/sales/summary", ct,
            ("from", range.From ?? new DateOnly(2000, 1, 1)), ("to", range.To ?? DateOnly.MaxValue));

    private sealed record Order(string OrderCode, string CustomerName, DateOnly OrderDate, DateOnly? DeliveryDate, OrderStatus Status, decimal TotalAmount);

    private sealed record Line(string ItemCode, string ItemName, int Qty, decimal UnitPrice);

    private sealed record Detail(string OrderCode, string CustomerName, DateOnly OrderDate, DateOnly? DeliveryDate, OrderStatus Status, decimal TotalAmount, List<Line> Lines);
}

public sealed class HttpCustomerReader(ErpApiClient api) : ICustomerReader
{
    public async Task<ErpPage<CustomerInfo>> SearchCustomersAsync(string text, CancellationToken ct = default) =>
        (await api.GetAsync<ApiPage<CustomerInfo>>("api/customers", ct, ("q", text), ("pageSize", ErpPage<CustomerInfo>.MaxRows)))
        .To(c => c);

    public async Task<CustomerDebtInfo?> FindDebtAsync(string customerCode, CancellationToken ct = default)
    {
        if (!ErpCode.IsSafe(customerCode)) return null;
        var r = await api.FindAsync<Receivable>($"api/receivables/{customerCode}", ct);
        return r is null ? null : new CustomerDebtInfo(customerCode, r.CustomerName, r.TotalDebt, "VND",
            r.OldestDueDate?.ToString("yyyy-MM-dd") ?? "", r.OverdueDebt);
    }

    private sealed record Receivable(string CustomerName, decimal TotalDebt, decimal OverdueDebt, DateOnly? OldestDueDate);
}
