using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace ErpTools;

/// <summary>Bộ tool CHỈ ĐỌC. Tạo một toolset cho mỗi người dùng; token nằm trong ErpApiClient, mô hình không thấy.</summary>
public sealed class ErpToolset(ErpApiClient erp, DateOnly today)
{
    public const int PageSize = 10; // trần số dòng mỗi lần gọi, mô hình không đổi được

    public IList<AITool> All =>
    [
        AIFunctionFactory.Create(SearchItemsAsync, name: "search_items"),
        AIFunctionFactory.Create(GetStockAsync, name: "get_stock"),
        AIFunctionFactory.Create(ListLowStockAsync, name: "list_low_stock"),
        AIFunctionFactory.Create(ListOrdersAsync, name: "list_orders"),
        AIFunctionFactory.Create(GetOrderAsync, name: "get_order"),
        AIFunctionFactory.Create(GetReceivableAsync, name: "get_receivable"),
        AIFunctionFactory.Create(GetSalesSummaryAsync, name: "get_sales_summary"),
    ];

    [Description("Tìm mặt hàng theo tên hoặc một phần tên để xem mã hàng và giá bán. Dùng khi người dùng hỏi giá hoặc hỏi có những loại hàng nào.")]
    public Task<ToolResult<List<ItemDto>>> SearchItemsAsync(
        [Description("Tên hoặc một phần tên hàng, ví dụ 'màn hình'")] string keyword,
        [Description("Số trang, bắt đầu từ 1")] int page = 1,
        CancellationToken ct = default) =>
        RunAsync(async () => ToResult(
            await erp.GetAsync<ErpPage<ItemDto>>("api/items", ct, ("q", keyword), ("page", page), ("pageSize", PageSize)),
            $"Không có mặt hàng nào tên giống '{keyword}'."));

    [Description("Tra tồn kho hiện tại của MỘT mặt hàng, theo từng kho.")]
    public Task<ToolResult<List<StockDto>>> GetStockAsync(
        [Description("Tên hàng hoặc mã hàng (SP-001), đúng như người dùng nói")] string item,
        [Description("Mã kho: HN hoặc HCM. Bỏ trống = tất cả kho.")] string? warehouse = null,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            var (what, stop) = await ResolveItemAsync<List<StockDto>>(item, ct);
            if (stop is not null) return stop;
            return ToResult(
                await erp.GetAsync<ErpPage<StockDto>>("api/stock", ct, ("itemCode", what!.ItemCode), ("warehouse", Blank(warehouse)), ("pageSize", PageSize)),
                $"Không có dữ liệu tồn của {what.ItemCode} ở kho này.");
        });

    [Description("Liệt kê các mặt hàng sắp hết, tức tồn kho nhỏ hơn hoặc bằng một ngưỡng.")]
    public Task<ToolResult<List<StockDto>>> ListLowStockAsync(
        [Description("Ngưỡng số lượng, mặc định 10")] int maxQty = 10,
        [Description("Mã kho: HN hoặc HCM. Bỏ trống = tất cả kho.")] string? warehouse = null,
        [Description("Số trang, bắt đầu từ 1")] int page = 1,
        CancellationToken ct = default) =>
        RunAsync(async () => ToResult(
            await erp.GetAsync<ErpPage<StockDto>>("api/stock", ct, ("maxQty", maxQty), ("warehouse", Blank(warehouse)), ("page", page), ("pageSize", PageSize)),
            "Không có mặt hàng nào dưới ngưỡng này."));

    [Description("Liệt kê đơn bán hàng, mới nhất trước. Lọc được theo khách hàng, trạng thái và khoảng thời gian.")]
    public Task<ToolResult<List<OrderDto>>> ListOrdersAsync(
        [Description("Tên công ty, tên người liên hệ hoặc mã khách (KH-001), đúng như người dùng nói. Bỏ trống = mọi khách.")] string? customer = null,
        [Description("Khoảng ngày đặt hàng")] Period period = Period.All,
        [Description("Trạng thái đơn. Bỏ trống = mọi trạng thái.")] OrderStatus? status = null,
        [Description("Số trang, bắt đầu từ 1")] int page = 1,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            CustomerDto? who = null;
            if (Blank(customer) is { } text)
            {
                (who, ToolResult<List<OrderDto>>? stop) = await ResolveCustomerAsync<List<OrderDto>>(text, ct);
                if (stop is not null) return stop;
            }
            var (from, to) = ToRange(period);
            var result = ToResult(
                await erp.GetAsync<ErpPage<OrderDto>>("api/orders", ct, ("customerCode", who?.CustomerCode), ("status", status),
                    ("from", from), ("to", to), ("page", page), ("pageSize", PageSize)),
                "Không có đơn hàng nào khớp điều kiện.");
            return result with { Message = Join(result.Message, Describe(who, from, to)) };
        });

    [Description("Xem chi tiết MỘT đơn bán hàng: trạng thái, ngày giao, các dòng hàng.")]
    public Task<ToolResult<OrderDetailDto>> GetOrderAsync(
        [Description("Mã đơn dạng DH-1001")] string orderCode,
        CancellationToken ct = default) =>
        RunAsync(async () => await erp.GetAsync<OrderDetailDto>($"api/orders/{Uri.EscapeDataString(orderCode.Trim())}", ct) is { } o
            ? new ToolResult<OrderDetailDto>("ok", o)
            : new("not_found", Message: $"Không thấy đơn '{orderCode}', hoặc người dùng không có quyền xem đơn này."));

    [Description("Xem khách hàng hoặc công ty đang nợ bao nhiêu: tổng nợ và nợ quá hạn.")]
    public Task<ToolResult<ReceivableDto>> GetReceivableAsync(
        [Description("Tên công ty, tên người liên hệ hoặc mã khách (KH-001), đúng như người dùng nói")] string customer,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            var (who, stop) = await ResolveCustomerAsync<ReceivableDto>(customer, ct);
            if (stop is not null) return stop;
            return await erp.GetAsync<ReceivableDto>($"api/receivables/{who!.CustomerCode}", ct) is { } r
                ? new ToolResult<ReceivableDto>("ok", r)
                : new("not_found", Message: "Khách này chưa có dữ liệu công nợ.");
        });

    [Description("Tổng doanh số và số đơn trong một khoảng thời gian, không tính đơn đã huỷ.")]
    public Task<ToolResult<SalesSummaryDto>> GetSalesSummaryAsync(
        [Description("Khoảng ngày đặt hàng")] Period period,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            var (from, to) = ToRange(period);
            var s = await erp.GetAsync<SalesSummaryDto>("api/sales/summary", ct, ("from", from ?? new DateOnly(2000, 1, 1)), ("to", to ?? today));
            return new ToolResult<SalesSummaryDto>("ok", s);
        });

    // ---- Phần dùng chung ----

    private Task<(CustomerDto?, ToolResult<T>?)> ResolveCustomerAsync<T>(string text, CancellationToken ct) =>
        ResolveAsync<CustomerDto, T>("api/customers", "khách hàng", StripTitle(text), c => $"{c.CustomerCode} {c.CustomerName} (liên hệ: {c.ContactName})", ct);

    private Task<(ItemDto?, ToolResult<T>?)> ResolveItemAsync<T>(string text, CancellationToken ct) =>
        ResolveAsync<ItemDto, T>("api/items", "mặt hàng", text, i => $"{i.ItemCode} {i.ItemName}", ct);

    /// <summary>Đổi cách gọi của người dùng ra ĐÚNG MỘT bản ghi. Nhiều bản ghi khớp thì dừng lại và yêu cầu hỏi, không tự chọn.</summary>
    private async Task<(TRow? Row, ToolResult<T>? Stop)> ResolveAsync<TRow, T>(
        string path, string label, string text, Func<TRow, string> describe, CancellationToken ct) where TRow : class
    {
        var found = await erp.GetAsync<ErpPage<TRow>>(path, ct, ("q", text.Trim()), ("pageSize", PageSize));
        return found!.Total switch
        {
            0 => (null, new("not_found", Message: $"Không có {label} nào khớp '{text}'.")),
            1 => (found.Items[0], null),
            _ => (null, new("need_clarification", Message:
                $"Có {found.Total} {label} khớp '{text}'{(found.Total > PageSize ? $", {PageSize} kết quả đầu" : "")}: " +
                string.Join("; ", found.Items.Select(describe)) +
                $". Không tự chọn. Liệt kê các lựa chọn này và hỏi: \"Bạn muốn xem {label} nào?\"")),
        };
    }

    private (DateOnly? From, DateOnly? To) ToRange(Period period)
    {
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        return period switch
        {
            Period.Today => (today, today),
            Period.ThisMonth => (firstOfMonth, today),
            Period.LastMonth => (firstOfMonth.AddMonths(-1), firstOfMonth.AddDays(-1)),
            Period.ThisYear => (new DateOnly(today.Year, 1, 1), today),
            _ => (null, null),
        };
    }

    private static ToolResult<List<T>> ToResult<T>(ErpPage<T>? page, string emptyMessage)
    {
        if (page is null || page.Total == 0) return new("not_found", Message: emptyMessage);
        bool more = page.Page * page.PageSize < page.Total;
        return new("ok", page.Items, Total: page.Total, NextPage: more ? page.Page + 1 : null,
            Message: more ? $"Mới có {page.Items.Count} trên tổng {page.Total} dòng. Nói rõ điều này với người dùng, gợi ý lọc hẹp hơn hoặc xem trang sau." : null);
    }

    /// <summary>Đổi lỗi HTTP thành kết quả mà mô hình đọc hiểu được. Chi tiết kỹ thuật chỉ ghi log.</summary>
    private static async Task<ToolResult<T>> RunAsync<T>(Func<Task<ToolResult<T>>> action)
    {
        try { return await action(); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            return new("forbidden", Message: "Người dùng không có quyền xem dữ liệu này trong ERP. Hãy nói đúng như vậy, không đoán số liệu.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { InnerException: TimeoutException })
        {
            Console.Error.WriteLine($"[ERP lỗi] {ex.GetType().Name}: {ex.Message}");
            return new("error", Message: "ERP đang không phản hồi. Báo người dùng thử lại sau, không đoán số liệu.");
        }
    }

    // Mô hình có lúc truyền "Nam", có lúc truyền "anh Nam". ERP lưu tên không kèm danh xưng nên bỏ đi trước khi tìm.
    private static string StripTitle(string name) =>
        Regex.Replace(name.Trim(), @"^(anh|chị|cô|chú|ông|bà|em)\s+", "", RegexOptions.IgnoreCase);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Join(string? a, string? b) => a is null ? b : b is null ? a : $"{a} {b}";
    private static string? Describe(CustomerDto? c, DateOnly? from, DateOnly? to)
    {
        string? who = c is null ? null : $"Khách: {c.CustomerName}.";
        string? when = from is null ? null : $"Khoảng ngày: {from:dd/MM/yyyy} đến {to:dd/MM/yyyy}.";
        return Join(who, when);
    }
}
