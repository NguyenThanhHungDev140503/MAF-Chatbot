using System.Text.Json.Serialization;

namespace ErpTools;

// DTO gọn: chỉ khai báo cột mô hình cần. Cột ERP không có ở đây (giá vốn, số tài khoản, ghi chú nội bộ, RowId)
// bị bỏ ngay lúc đọc JSON, nên không bao giờ rời khỏi dịch vụ này.
public sealed record ItemDto(string ItemCode, string ItemName, string Unit, decimal SalePrice);
public sealed record StockDto(string ItemCode, string ItemName, string WarehouseCode, int QtyOnHand, int QtyReserved, string Unit);
public sealed record CustomerDto(string CustomerCode, string CustomerName, string ContactName);
public sealed record OrderDto(string OrderCode, string CustomerName, DateOnly OrderDate, DateOnly? DeliveryDate, string Status, decimal TotalAmount);
public sealed record OrderLineDto(string ItemCode, string ItemName, int Qty, decimal UnitPrice);
public sealed record OrderDetailDto(string OrderCode, string CustomerName, DateOnly OrderDate, DateOnly? DeliveryDate, string Status, decimal TotalAmount, List<OrderLineDto> Lines);
public sealed record ReceivableDto(string CustomerName, decimal TotalDebt, decimal OverdueDebt, DateOnly? OldestDueDate);
public sealed record SalesSummaryDto(DateOnly From, DateOnly To, int OrderCount, decimal TotalAmount);

/// <summary>Mọi tool trả về cùng một khuôn, để mô hình luôn biết phải làm gì tiếp theo.</summary>
/// <param name="Status">ok | not_found | need_clarification | forbidden | error</param>
/// <param name="Message">Hướng dẫn cho mô hình khi không phải trường hợp "ok" đơn giản.</param>
public sealed record ToolResult<T>(
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] T? Data = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Total = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NextPage = null);

/// <summary>Khoảng thời gian có tên. Code đổi ra ngày, không bắt mô hình tự tính "tháng trước".</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Period>))]
public enum Period { All, Today, ThisMonth, LastMonth, ThisYear }

[JsonConverter(typeof(JsonStringEnumConverter<OrderStatus>))]
public enum OrderStatus { Pending, Shipping, Delivered, Cancelled }
