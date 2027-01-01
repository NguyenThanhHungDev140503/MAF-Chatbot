using System.Collections.Concurrent;
using System.Globalization;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;

namespace ErpChatbot.Infrastructure.Services;

public class InMemoryErpDataService : IInventoryReader, IOrderReader, ICustomerReader, IPurchaseRequestService
{
    private static readonly Dictionary<string, (string Name, int Qty, string Unit, string Location)> Stock = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SP-001"] = ("Bàn phím cơ K87", 124, "cái", "Kho Hà Nội"),
        ["SP-002"] = ("Chuột không dây M3", 8, "cái", "Kho Hà Nội"),
        ["SP-003"] = ("Màn hình 27 inch Q27", 3, "chiếc", "Kho Hà Nội"),
        ["SP-004"] = ("Cáp HDMI 2m", 560, "sợi", "Kho Hà Nội")
    };

    private static readonly Dictionary<string, decimal> Prices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SP-001"] = 890000m, ["SP-002"] = 290000m, ["SP-003"] = 5490000m, ["SP-004"] = 79000m
    };

    private static readonly CustomerInfo[] Customers =
    [
        new("KH-001", "Công ty TNHH Ánh Dương", "Nguyễn Văn Nam"),
        new("KH-002", "Đại lý Hoàng Gia", "Lê Thị Hoa"),
        new("KH-003", "Doanh nghiệp Song Toàn", "Phạm Quốc Bảo"),
        new("KH-004", "Công ty An Phát", "Đỗ Thu Hà"),
        new("KH-005", "Cửa hàng Minh Long", "Trần Hoài Nam")
    ];

    private static readonly (string CustomerCode, OrderDetail Detail)[] Orders =
    [
        ("KH-004", new(new("DH-1001", "Công ty An Phát", new(2026, 10, 20), new(2026, 10, 23), OrderStatus.Shipping, 8900000m),
            [new("SP-001", "Bàn phím cơ K87", 10, 890000m)])),
        ("KH-005", new(new("DH-1002", "Cửa hàng Minh Long", new(2026, 10, 22), new(2026, 10, 25), OrderStatus.Pending, 10980000m),
            [new("SP-003", "Màn hình 27 inch Q27", 2, 5490000m)]))
    ];

    private static readonly Dictionary<string, (string Name, decimal Debt, decimal Overdue, string DueDate)> Debts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KH-001"] = ("Công ty TNHH Ánh Dương", 45000000m, 0m, "2026-11-15"),
        ["KH-002"] = ("Đại lý Hoàng Gia", 120500000m, 20000000m, "2026-10-30"),
        ["KH-003"] = ("Doanh nghiệp Song Toàn", 0m, 0m, "")
    };

    private readonly ConcurrentBag<PurchaseRequestResult> _purchaseRequests = [];

    public Task<ErpPage<ItemInfo>> SearchItemsAsync(string text, int page = 1, CancellationToken ct = default) =>
        Task.FromResult(Paged(Stock
            .Where(kv => Matches(text, kv.Key, kv.Value.Name))
            .OrderBy(kv => kv.Key)
            .Select(kv => new ItemInfo(kv.Key, kv.Value.Name, kv.Value.Unit, Prices[kv.Key])), page));

    public Task<ErpPage<StockInfo>> ListStockAsync(StockQuery query, CancellationToken ct = default) =>
        Task.FromResult(Paged(Stock
            .Where(kv => query.ItemCode is null || kv.Key.Equals(query.ItemCode, StringComparison.OrdinalIgnoreCase))
            .Where(kv => query.Warehouse is null || query.Warehouse.Equals("HN", StringComparison.OrdinalIgnoreCase))
            .Where(kv => query.MaxQuantity is null || kv.Value.Qty <= query.MaxQuantity)
            .OrderBy(kv => kv.Value.Qty)
            .Select(kv => new StockInfo(kv.Key, kv.Value.Name, kv.Value.Qty, kv.Value.Unit, kv.Value.Location)), query.Page));

    public Task<ErpPage<OrderInfo>> ListOrdersAsync(OrderQuery query, CancellationToken ct = default) =>
        Task.FromResult(Paged(Orders
            .Where(o => query.CustomerCode is null || o.CustomerCode.Equals(query.CustomerCode, StringComparison.OrdinalIgnoreCase))
            .Select(o => o.Detail.Order)
            .Where(o => query.Status is null || o.Status == query.Status)
            .Where(o => InRange(o.OrderDate, query.Range))
            .OrderByDescending(o => o.OrderDate), query.Page));

    public Task<OrderDetail?> FindOrderAsync(string orderCode, CancellationToken ct = default) =>
        Task.FromResult(Orders.Select(o => o.Detail)
            .FirstOrDefault(d => d.Order.OrderCode.Equals(orderCode.Trim(), StringComparison.OrdinalIgnoreCase)));

    public Task<SalesSummary> GetSalesSummaryAsync(DateRange range, CancellationToken ct = default)
    {
        var sold = Orders.Select(o => o.Detail.Order)
            .Where(o => o.Status != OrderStatus.Cancelled && InRange(o.OrderDate, range))
            .ToList();
        return Task.FromResult(new SalesSummary(sold.Count, sold.Sum(o => o.TotalAmount)));
    }

    public Task<ErpPage<CustomerInfo>> SearchCustomersAsync(string text, CancellationToken ct = default) =>
        Task.FromResult(Paged(Customers.Where(c => Matches(text, c.CustomerCode, c.CustomerName, c.ContactName)), 1));

    public Task<CustomerDebtInfo?> FindDebtAsync(string customerCode, CancellationToken ct = default)
    {
        string code = customerCode.Trim().ToUpperInvariant();
        return Task.FromResult(Debts.TryGetValue(code, out var d)
            ? new CustomerDebtInfo(code, d.Name, d.Debt, "VND", d.DueDate, d.Overdue)
            : null);
    }

    private static ErpPage<T> Paged<T>(IEnumerable<T> source, int page)
    {
        var all = source.ToList();
        page = Math.Max(1, page);
        return new([.. all.Skip((page - 1) * ErpPage<T>.MaxRows).Take(ErpPage<T>.MaxRows)], all.Count, page);
    }

    private static bool InRange(DateOnly date, DateRange range) =>
        (range.From is null || date >= range.From) && (range.To is null || date <= range.To);

    // Giống API ERP: không phân biệt hoa thường và dấu ("man hinh" khớp "Màn hình").
    private static bool Matches(string text, params string[] fields) =>
        fields.Any(f => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            Fold(f), Fold(text.Trim()), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    private static string Fold(string s) => s.Replace('đ', 'd').Replace('Đ', 'D');

    // shortcut: ERP giả chỉ giữ phiếu trong bộ nhớ, tắt chương trình là mất; ERP thật sẽ tra database.
    public Task<PurchaseRequestResult> GetPurchaseRequestAsync(string requestCode, CancellationToken ct = default)
    {
        string code = requestCode.Trim().ToUpperInvariant();
        return Task.FromResult(_purchaseRequests.FirstOrDefault(r => r.RequestId == code)
            ?? new PurchaseRequestResult(code, "", 0, "Không tìm thấy"));
    }

    public Task<PurchaseRequestResult> CreatePurchaseRequestAsync(string productCode, int quantity, CancellationToken ct = default)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Số lượng đề xuất mua hàng phải là số nguyên dương (> 0).");
        }

        string id = $"PR-{Random.Shared.Next(1000, 9999)}";
        var result = new PurchaseRequestResult(id, productCode.Trim().ToUpperInvariant(), quantity, "Chờ phê duyệt của trưởng phòng mua hàng (phiếu đã tạo thành công)");
        _purchaseRequests.Add(result);
        return Task.FromResult(result);
    }
}
