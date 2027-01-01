using ErpChatbot.Agent.Services;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Factories;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace ErpChatbot.Tests.Agent;

// Phép đo (không phải kiểm tra đúng/sai): model thật có tự chọn đúng tool cho từng câu hỏi không.
// Chạy: ERP_LIVE=1 [ERP_LIVE_RUNS=3] dotnet test code/ErpChatbot.sln --no-build --filter FullyQualifiedName~ToolSelectionLiveTests --logger "console;verbosity=detailed"
public class ToolSelectionLiveTests(ITestOutputHelper output)
{
    // Tool kỳ vọng; null = không được gọi tool nào.
    private static readonly (string Question, string? Expected)[] Cases =
    [
        ("Tồn kho SP-001 còn bao nhiêu?", "get_stock"),
        ("Còn bao nhiêu chuột không dây SP-002 trong kho?", "get_stock"),
        ("Những mặt hàng nào sắp hết hàng, dưới 10 cái?", "list_low_stock"),
        ("Đơn hàng DH-1001 đang ở trạng thái nào?", "get_order"),
        ("Kiểm tra giúp mình đơn DH-1002 giao chưa?", "get_order"),
        ("Khách hàng KH-001 đang nợ bao nhiêu?", "get_customer_debt"),
        ("Công nợ của KH-002 là bao nhiêu?", "get_customer_debt"),
        ("Tạo phiếu đề nghị mua 50 cái SP-003", "create_purchase_request"),
        ("Phiếu đề xuất mua PR-1234 đã tạo chưa?", "get_purchase_request"),
        ("Có những loại màn hình nào, giá bao nhiêu?", "search_items"),
        ("Khách An Phát đã đặt những đơn nào?", "list_orders"),
        ("Doanh số tháng này được bao nhiêu?", "get_sales_summary"),
        ("Chào bạn, bạn làm được những việc gì?", null),
        ("Cảm ơn nhé", null),
    ];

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
    public async Task ToolSelection_Runs_ReportsAccuracy()
    {
        var cliDir = Path.Combine(FindRepoRoot(), "code", "src", "ErpChatbot.Cli");
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(cliDir, "appsettings.json"), optional: false)
            .AddJsonFile(Path.Combine(cliDir, "appsettings.Local.json"), optional: true) // chứa secret: không in ra
            .Build();
        var llm = config.GetSection(LlmOptions.SectionName).Get<LlmOptions>()!;
        var erpOptions = config.GetSection(ErpOptions.SectionName).Get<ErpOptions>() ?? new ErpOptions();
        var runs = int.TryParse(Environment.GetEnvironmentVariable("ERP_LIVE_RUNS"), out var n) ? n : 3;

        using var client = new ChatClientFactory(Options.Create(llm)).CreateClient();
        var erp = new InMemoryErpDataService();
        var user = new UserContext("sales_user");
        var pipeline = TestToolGuards.Pipeline(client, TestToolCatalog.Default(erp), user, [], Options.Create(erpOptions));

        output.WriteLine($"Model={llm.Model}, Temperature={llm.Temperature}, số lần mỗi câu={runs}");
        int correct = 0, total = 0;
        foreach (var (question, expected) in Cases)
        {
            int ok = 0;
            var seen = new List<string>();
            for (int i = 0; i < runs; i++)
            {
                var agent = pipeline.Build();
                var session = await agent.CreateSessionAsync();
                var response = await agent.RunAsync(question, session);

                // "Gọi" = model đòi gọi; "chạy" = tool thật sự chạy (không bị RBAC/kiểm tra mã chặn). Tool ghi dừng ở bước chờ duyệt.
                var contents = response.Messages.SelectMany(m => m.Contents).ToList();
                var blockedIds = contents.OfType<FunctionResultContent>()
                    .Where(r => r.Result is ErpChatbot.Agent.Security.ToolSecurityError { Error: "ArgumentNotInRequest" })
                    .Select(r => r.CallId).ToHashSet();
                var called = contents
                    .Select(c => c switch
                    {
                        FunctionCallContent f when !blockedIds.Contains(f.CallId) => f.Name,
                        ToolApprovalRequestContent a when a.ToolCall is FunctionCallContent f => f.Name,
                        _ => null,
                    })
                    .Where(name => name is not null)
                    .Distinct()
                    .ToList();
                int blocked = blockedIds.Count;

                var label = (called.Count == 0 ? "(không chạy tool)" : string.Join("+", called)) + (blocked > 0 ? $" [chặn {blocked}]" : "");
                if (expected is null && i == 0) { output.WriteLine($"   trả lời: {response.Text.Replace("\n", " ")[..Math.Min(response.Text.Length, 120)]}"); }
                seen.Add(label);
                bool isRight = expected is null ? called.Count == 0 : called.Count == 1 && called[0] == expected;
                if (isRight) { ok++; }
            }

            correct += ok;
            total += runs;
            output.WriteLine($"{ok}/{runs}  kỳ vọng {expected ?? "(không gọi tool)"}  | {question}  | thực tế: {string.Join(", ", seen)}");
        }

        output.WriteLine($"Tổng: {correct}/{total} ({100.0 * correct / total:F0}%)");
    }
}
