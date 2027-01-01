using System.Globalization;
using System.Text.RegularExpressions;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;

namespace ErpChatbot.Agent.Tools;

public sealed record Candidate(string Code, string Name, string? Detail = null);

// Khuôn chung của tool đọc. Message luôn là câu cố định trong code; dữ liệu ERP chỉ nằm ở Data và Candidates,
// để tên khách hay tên hàng không bị model đọc như một chỉ dẫn.
public sealed record ToolResult(
    string Status,
    object? Data = null,
    int? Total = null,
    int? NextPage = null,
    string? Message = null,
    IReadOnlyList<Candidate>? Candidates = null)
{
    public static ToolResult Ok(object data) => new("ok", data);

    public static ToolResult NotFound(string message) => new("not_found", Message: message);

    public static ToolResult Page<T>(ErpPage<T> page, Func<IReadOnlyList<T>, object> data, string emptyMessage)
    {
        if (page.Total == 0) return NotFound(emptyMessage);
        if (page.Items.Count == 0) return new("not_found", Total: page.Total, Message: "Trang này không có dữ liệu.");

        return new("ok", data(page.Items), page.Total, page.NextPage, page.NextPage is null
            ? null
            : "Đây mới là một phần. Nói rõ tổng số dòng cho người dùng, gợi ý lọc hẹp hơn hoặc xem trang sau.");
    }
}

public static class NameMatch
{
    /// <summary>Đổi lời người dùng ra ĐÚNG MỘT bản ghi. Không chắc thì trả kết quả để model hỏi lại, không tự chọn.</summary>
    public static (T? Row, ToolResult? Stop) PickOne<T>(ErpPage<T> found, string text, Func<T, Candidate> describe) where T : class
    {
        var wanted = text.Trim();
        if (wanted.Length == 0)
        {
            return (null, new("need_clarification", Message: "Chưa có tên hoặc mã. Hỏi người dùng muốn xem cái nào."));
        }

        var exact = found.Items.Where(row => describe(row) is var c
            && (c.Code.Equals(wanted, StringComparison.OrdinalIgnoreCase) || c.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))).ToList();
        if (exact.Count == 1) return (exact[0], null);
        if (found.Total == 0) return (null, ToolResult.NotFound("Không tìm thấy bản ghi nào khớp."));
        if (found.Total == 1 && found.Items.Count == 1) return (found.Items[0], null);

        return (null, new("need_clarification",
            Total: found.Total,
            Message: "Có nhiều kết quả khớp. Liệt kê các lựa chọn trong candidates và hỏi: \"Bạn muốn xem cái nào?\"",
            Candidates: [.. found.Items.Select(describe)]));
    }
}

public static class CustomerResolver
{
    // Người dùng nói "anh Nam" nhưng ERP lưu "Nam".
    private static readonly Regex Title = new(@"^(anh|chị|cô|chú|ông|bà|em)\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static async Task<(CustomerInfo? Row, ToolResult? Stop)> ResolveAsync(ICustomerReader customers, string text, CancellationToken ct)
    {
        var name = Title.Replace(text.Trim(), "");
        var found = await customers.SearchCustomersAsync(name, ct);
        return NameMatch.PickOne(found, name, c => new Candidate(c.CustomerCode, c.CustomerName, $"Liên hệ: {c.ContactName}"));
    }
}

public static class ErpFormat
{
    // Model nhỏ đọc số thô 45000000 thành "45 tỷ": chỉ đưa chuỗi đã định dạng để model chép lại.
    public static string Money(decimal amount, string currency = "VND") =>
        $"{amount.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN"))} {currency}";

    public static string Status(OrderStatus status) => status switch
    {
        OrderStatus.Pending => "Chờ xuất kho",
        OrderStatus.Shipping => "Đang giao",
        OrderStatus.Delivered => "Đã giao",
        _ => "Đã huỷ",
    };

    public static object Order(OrderInfo o) => new
    {
        o.OrderCode,
        o.Customer,
        o.OrderDate,
        o.DeliveryDate,
        Status = Status(o.Status),
        Total = Money(o.TotalAmount),
    };
}
