using System.ComponentModel;

namespace ErpChatbot.Core.Models;

public sealed record LowStockItem(
    [property: Description("Mã sản phẩm dạng SP-xxx")] string ProductCode,
    [property: Description("Mã kho, ví dụ HN")] string Warehouse,
    [property: Description("Số lượng tồn hiện tại")] int Quantity);

public sealed record LowStockReport(
    [property: Description("Các mặt hàng có tồn kho dưới ngưỡng")] IReadOnlyList<LowStockItem> Items);
