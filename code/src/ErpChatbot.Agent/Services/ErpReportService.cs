using System.Text.RegularExpressions;
using ErpChatbot.Agent.Security;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;

namespace ErpChatbot.Agent.Services;

public sealed class ErpReportService(
    AgentPipeline pipeline,
    StructuredOutputGuard guard,
    IInventoryReader inventory,
    IUserContext user) : IErpReportService
{
    private static readonly Regex ProductCodePattern = new(@"^SP-\d{3}$", RegexOptions.Compiled);

    public async Task<StructuredResult<LowStockReport>> GetLowStockReportAsync(int threshold, CancellationToken ct = default)
    {
        if (threshold <= 0)
        {
            return new StructuredResult<LowStockReport>(null, "Ngưỡng phải là số nguyên dương.", 0);
        }

        if (!user.HasPermission(ErpPermissions.InventoryRead))
        {
            return new StructuredResult<LowStockReport>(null, "Tài khoản hiện tại không có quyền xem tồn kho.", 0);
        }

        // Code gọi ERP trước (chức năng này luôn cần đúng một nguồn dữ liệu, không cần model chọn tool),
        // đưa số liệu vào câu hỏi để model chỉ việc trình bày; validator vẫn so lại với ERP.
        ErpPage<StockInfo> page;
        try
        {
            // ERP lọc "nhỏ hơn hoặc bằng", báo cáo là "dưới ngưỡng".
            page = await inventory.ListStockAsync(new StockQuery(MaxQuantity: threshold - 1), ct);
        }
        catch (ErpException ex)
        {
            return new StructuredResult<LowStockReport>(null, ErpFailureGuard.MessageFor(ex.Failure), 0);
        }

        // Không lập báo cáo thiếu dòng.
        if (page.Total > page.Items.Count)
        {
            return new StructuredResult<LowStockReport>(null, $"Có {page.Total} mặt hàng, quá nhiều cho một báo cáo. Hãy hạ ngưỡng.", 0);
        }

        // Một mã có thể nằm ở nhiều kho: khoá gồm cả mã kho.
        var expected = page.Items.ToDictionary(s => (s.ProductCode, s.Warehouse), s => s.Quantity);

        var data = page.Items.Count == 0
            ? "(không có mặt hàng nào)"
            : string.Join("\n", page.Items.Select(s => $"- {s.ProductCode}: {s.Quantity} (kho {s.Warehouse})"));

        return await guard.RunAsync<LowStockReport>(
            pipeline.Build(),
            $"Số liệu ERP, các mặt hàng có tồn kho dưới {threshold}:\n{data}\nLập báo cáo JSON, chép đúng mã, mã kho và số lượng ở trên, không thêm bớt.",
            report => Validate(report, expected),
            ct);
    }

    // ERP là nguồn sự thật: model chỉ được chép đúng mã VÀ đúng số lượng, không trùng, không thiếu, không thừa.
    private static string? Validate(LowStockReport report, IReadOnlyDictionary<(string Code, string Warehouse), int> expected)
    {
        if (report.Items is null)
        {
            return "Thiếu trường items.";
        }

        var seen = new HashSet<(string, string)>();
        foreach (var item in report.Items)
        {
            if (item?.ProductCode is null || !ProductCodePattern.IsMatch(item.ProductCode))
            {
                return $"Mã '{item?.ProductCode}' không đúng dạng SP-xxx.";
            }

            var key = (item.ProductCode, item.Warehouse);
            if (!seen.Add(key))
            {
                return $"Mã {item.ProductCode} bị lặp.";
            }

            if (!expected.TryGetValue(key, out var actual))
            {
                return $"Mã {item.ProductCode} không nằm trong danh sách tồn thấp.";
            }

            if (item.Quantity != actual)
            {
                return $"Mã {item.ProductCode} ghi tồn {item.Quantity} nhưng số liệu ERP là {actual}.";
            }
        }

        var missing = expected.Keys.Where(key => !seen.Contains(key)).Select(key => $"{key.Code} (kho {key.Warehouse})").ToList();
        if (missing.Count > 0)
        {
            return $"Thiếu các mã tồn thấp: {string.Join(", ", missing)}.";
        }

        return null;
    }
}
