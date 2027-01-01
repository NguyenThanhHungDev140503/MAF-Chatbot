namespace ErpChatbot.Core.Models;

/// <summary>Một trang dữ liệu ERP. Trần dòng là luật của hệ thống, model không đổi được.</summary>
public sealed record ErpPage<T>(IReadOnlyList<T> Items, int Total, int Page)
{
    public const int MaxRows = 10;
    public int? NextPage => Page * MaxRows < Total ? Page + 1 : null;
}

public record StockInfo(
    string ProductCode,
    string ProductName,
    int Quantity,
    string Unit,
    string Location = "Kho Hà Nội",
    string Warehouse = "HN");

public sealed record ItemInfo(string ItemCode, string ItemName, string Unit, decimal SalePrice);

public sealed record CustomerInfo(string CustomerCode, string CustomerName, string ContactName);

public record CustomerDebtInfo(
    string CustomerCode,
    string CustomerName,
    decimal DebtAmount,
    string Currency = "VND",
    string DueDate = "",
    decimal OverdueAmount = 0);

public enum OrderStatus { Pending, Shipping, Delivered, Cancelled }

public sealed record OrderInfo(
    string OrderCode,
    string Customer,
    DateOnly OrderDate,
    DateOnly? DeliveryDate,
    OrderStatus Status,
    decimal TotalAmount);

public sealed record OrderLine(string ItemCode, string ItemName, int Quantity, decimal UnitPrice);

public sealed record OrderDetail(OrderInfo Order, IReadOnlyList<OrderLine> Lines);

public sealed record SalesSummary(int OrderCount, decimal TotalAmount);

public record PurchaseRequestResult(
    string RequestId,
    string ProductCode,
    int Quantity,
    string Status);

// Bộ lọc là record: thêm điều kiện lọc = thêm một thuộc tính, chữ ký hàm không đổi.
public sealed record StockQuery(string? ItemCode = null, string? Warehouse = null, int? MaxQuantity = null, int Page = 1);

public readonly record struct DateRange(DateOnly? From, DateOnly? To);

public sealed record OrderQuery(string? CustomerCode = null, OrderStatus? Status = null, DateRange Range = default, int Page = 1);
