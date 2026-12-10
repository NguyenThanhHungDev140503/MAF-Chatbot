using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Factories;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace ErpChatbot.Tests.Agent;

// Phép đo (không phải kiểm tra đúng/sai): báo cáo tồn thấp qua model thật, với và không có thử lại.
// Chạy: ERP_LIVE=1 [ERP_LIVE_RUNS=5] dotnet test code/ErpChatbot.sln --no-build --filter FullyQualifiedName~ReportLiveTests --logger "console;verbosity=detailed"
public class ReportLiveTests(ITestOutputHelper output)
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "code", "ErpChatbot.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy thư mục gốc repo (code/ErpChatbot.sln).");
    }

    [LiveFact]
    public async Task Report_Runs_ReportsSuccessRate()
    {
        var cliDir = Path.Combine(FindRepoRoot(), "code", "src", "ErpChatbot.Cli");
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(cliDir, "appsettings.json"), optional: false)
            .AddJsonFile(Path.Combine(cliDir, "appsettings.Local.json"), optional: true) // chứa secret: không in ra
            .Build();
        var llm = config.GetSection(LlmOptions.SectionName).Get<LlmOptions>()!;
        var erpOptions = config.GetSection(ErpOptions.SectionName).Get<ErpOptions>() ?? new ErpOptions();
        var runs = int.TryParse(Environment.GetEnvironmentVariable("ERP_LIVE_RUNS"), out var n) ? n : 5;

        using var client = new ChatClientFactory(Options.Create(llm)).CreateClient();
        var erp = new InMemoryErpDataService();
        var user = new UserContext("sales_user");
        var pipeline = TestToolGuards.Pipeline(client, TestToolCatalog.Default(erp), user, [], Options.Create(erpOptions));
        var service = new ErpReportService(pipeline, new StructuredOutputGuard(Options.Create(llm)), erp, user);

        output.WriteLine($"Model={llm.Model}, Temperature={llm.Temperature}, runs mỗi chế độ={runs}");
        foreach (var retries in new[] { 0, 1 })
        {
            llm.StructuredOutputRetries = retries; // guard đọc giá trị này ở mỗi lần gọi
            int ok = 0;
            var attempts = new List<int>();
            var errors = new Dictionary<string, int>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < runs; i++)
            {
                var r = await service.GetLowStockReportAsync(10);
                attempts.Add(r.Attempts);
                if (r.IsSuccess) { ok++; }
                else { errors[r.Error ?? "(null)"] = errors.GetValueOrDefault(r.Error ?? "(null)") + 1; }
            }

            output.WriteLine($"StructuredOutputRetries={retries}: thành công {ok}/{runs}, số lần gọi agent trung bình {attempts.Average():F1}, tổng {sw.Elapsed.TotalSeconds:F0}s");
            foreach (var (err, count) in errors)
            {
                output.WriteLine($"   lỗi x{count}: {err}");
            }
        }
    }
}
