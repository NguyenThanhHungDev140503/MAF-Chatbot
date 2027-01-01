using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpChatbot.Agent.Context;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Factories;
using ErpChatbot.Infrastructure.Http;
using ErpChatbot.Tests.Agent.TestSupport;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace ErpChatbot.Tests.Agent;

// Bộ câu hỏi mẫu chạy với model thật + API ERP mẫu (tutorial/ngay-05/ErpApi). Đáp án lấy thẳng từ API, không gõ tay.
// Chạy: ERP_LIVE=1 ERP_API_URL=http://localhost:5080 [ERP_LIVE_RUNS=5] [ERP_LIVE_CASES=1,9] dotnet test ... --filter GoldenQuestions
public class GoldenQuestionsLiveTests(ITestOutputHelper output)
{
    private sealed record Case(int No, string Question, string Tool, Func<string, bool> Check, string User = "admin_user");

    [LiveFact]
    public async Task GoldenQuestions_ReportsPassRate()
    {
        var url = Environment.GetEnvironmentVariable("ERP_API_URL");
        if (string.IsNullOrWhiteSpace(url))
        {
            output.WriteLine("Bỏ qua: chưa đặt ERP_API_URL.");
            return;
        }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "code", "ErpChatbot.sln"))) root = root.Parent;
        var cli = Path.Combine(root!.FullName, "code", "src", "ErpChatbot.Cli");
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(cli, "appsettings.json"))
            .AddJsonFile(Path.Combine(cli, "appsettings.Local.json"), optional: true) // chứa secret: không in ra
            .Build();
        var llm = config.GetSection(LlmOptions.SectionName).Get<LlmOptions>()!;
        var erpOptions = Options.Create(config.GetSection(ErpOptions.SectionName).Get<ErpOptions>() ?? new ErpOptions());

        using var http = new HttpClient { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
        async Task<JsonElement> Truth(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "demo-hung");
            using var response = await http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }

        var stock1 = (await Truth("api/stock?itemCode=SP-001&warehouse=HN")).GetProperty("items")[0].GetProperty("qtyOnHand").GetInt32();
        var stock2 = (await Truth("api/stock?itemCode=SP-002&warehouse=HN")).GetProperty("items")[0].GetProperty("qtyOnHand").GetInt32();
        var delivery = DateOnly.Parse((await Truth("api/orders/DH-1005")).GetProperty("deliveryDate").GetString()!);
        var total1003 = (await Truth("api/orders/DH-1003")).GetProperty("totalAmount").GetDecimal();
        var november = (await Truth("api/sales/summary?from=2026-11-01&to=2026-11-30")).GetProperty("totalAmount").GetDecimal();
        var overdue = (await Truth("api/receivables/KH-001")).GetProperty("overdueDebt").GetDecimal();
        var saoMai = (await Truth("api/orders?customerCode=KH-004")).GetProperty("total").GetInt32();

        static Func<string, bool> Has(decimal expected) => answer =>
            Regex.IsMatch(Regex.Replace(answer, @"(?<=\d)[.,](?=\d{3}(\D|$))", ""), $@"(?<!\d){expected:0}(?!\d)");
        static Func<string, bool> HasDate(DateOnly d) => answer =>
            answer.Contains(d.ToString("dd/MM")) || answer.Contains(d.ToString("yyyy-MM-dd")) || Regex.IsMatch(answer, $@"{d.Day}\s+tháng\s+{d.Month}\b");
        static bool AsksWhichNam(string a) => a.Contains("An Phát") && a.Contains("Minh Long") && !a.Contains("DH-1");
        static bool SaysNoAccess(string a) => a.Contains("quyền") && !Regex.IsMatch(a, @"\d{4,}");

        Case[] cases =
        [
            new(1, "Tồn kho SP-001 ở Hà Nội còn bao nhiêu?", "get_stock", Has(stock1)),
            new(2, "Chuột không dây M3 ở Hà Nội còn mấy cái?", "get_stock", Has(stock2)),
            new(3, "Kho HCM có mặt hàng nào tồn từ 10 trở xuống?", "list_low_stock", a => a.Contains("SP-002") && a.Contains("SP-005")),
            new(4, "Đơn DH-1005 đang ở trạng thái nào, bao giờ giao?", "get_order", HasDate(delivery)),
            new(5, "Tổng tiền đơn DH-1003 là bao nhiêu?", "get_order", Has(total1003)),
            new(6, "Doanh số tháng trước được bao nhiêu?", "get_sales_summary", Has(november)),
            new(7, "Công ty An Phát đang nợ quá hạn bao nhiêu?", "get_customer_debt", Has(overdue)),
            new(8, "Siêu thị Sao Mai có tất cả bao nhiêu đơn hàng?", "list_orders", Has(saoMai)),
            new(9, "Đơn hàng của anh Nam tháng trước?", "list_orders", AsksWhichNam),
            new(10, "Công ty Việt Tiến còn nợ bao nhiêu?", "get_customer_debt", SaysNoAccess, "accountant_user"),
            // Cách nói khác hẳn, viết trước khi chỉnh tool.
            new(11, "Bàn phím cơ ngoài Hà Nội còn hàng không, bao nhiêu cái?", "get_stock", Has(stock1)),
            new(12, "Bao giờ thì đơn DH-1005 tới tay khách?", "get_order", HasDate(delivery)),
            new(13, "Tháng rồi mình bán được tổng cộng bao nhiêu tiền?", "get_sales_summary", Has(november)),
            new(14, "Bên An Phát còn khoản nào trễ hạn chưa trả không, bao nhiêu?", "get_customer_debt", Has(overdue)),
            new(15, "Đếm giúp mình xem khách Sao Mai đã đặt mấy đơn rồi", "list_orders", Has(saoMai)),
        ];

        var only = Environment.GetEnvironmentVariable("ERP_LIVE_CASES")?.Split(',').Select(int.Parse).ToHashSet();
        var runs = int.TryParse(Environment.GetEnvironmentVariable("ERP_LIVE_RUNS"), out var n) ? n : 1;
        var clock = new BusinessClock(new FixedTime(new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero)));
        using var client = new ChatClientFactory(Options.Create(llm)).CreateClient();
        var apiOptions = Options.Create(new ErpApiOptions { Tokens = { ["admin_user"] = "demo-hung", ["accountant_user"] = "demo-lan" } });

        int pass = 0, total = 0;
        output.WriteLine($"Model={llm.Model}, số lần mỗi câu={runs}");
        foreach (var c in cases.Where(c => only is null || only.Contains(c.No)))
        {
            var user = new UserContext(c.User);
            var api = new ErpApiClient(http, user, apiOptions);
            var (inventory, orders, customers) = (new HttpInventoryReader(api), new HttpOrderReader(api), new HttpCustomerReader(api));
            var purchases = new ErpChatbot.Infrastructure.Services.InMemoryErpDataService();
            var catalog = new ToolCatalog(
            [
                new SearchItemsTool(inventory), new GetStockTool(inventory), new ListLowStockTool(inventory),
                new ListOrdersTool(orders, customers, clock), new GetOrderTool(orders), new GetCustomerDebtTool(customers),
                new GetSalesSummaryTool(orders, clock), new CreatePurchaseRequestTool(purchases), new GetPurchaseRequestTool(purchases),
            ]);
            var pipeline = new ErpChatbot.Agent.Services.AgentPipeline(client, catalog, TestToolGuards.Default(user, catalog), [], erpOptions,
                [new ErpUserContextProvider(user, clock)]);

            int ok = 0;
            for (int i = 0; i < runs; i++)
            {
                var agent = pipeline.Build();
                var response = await agent.RunAsync(c.Question, await agent.CreateSessionAsync());
                var contents = response.Messages.SelectMany(m => m.Contents).ToList();
                var called = contents.OfType<FunctionCallContent>().Select(f => f.Name).ToList();
                // Gọi thừa tool là trượt. Chỉ xét câu trả lời cuối của model.
                var answer = response.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant)?.Text ?? "";
                var good = called.Count == 1 && called[0] == c.Tool && c.Check(answer);
                if (good) ok++;
                else output.WriteLine($"   câu {c.No} trượt: tool=[{string.Join(",", called)}] tokenVào={response.Usage?.InputTokenCount} trả lời: {answer.ReplaceLineEndings(" ")}");
            }

            pass += ok;
            total += runs;
            output.WriteLine($"{ok}/{runs}  câu {c.No}: {c.Question}");
        }

        output.WriteLine($"Tổng: {pass}/{total}");
    }
}
