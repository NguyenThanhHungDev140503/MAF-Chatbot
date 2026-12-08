using ErpChatbot.Core.Models;

namespace ErpChatbot.Core.Interfaces;

public interface IErpReportService
{
    Task<StructuredResult<LowStockReport>> GetLowStockReportAsync(int threshold, CancellationToken ct = default);
}
