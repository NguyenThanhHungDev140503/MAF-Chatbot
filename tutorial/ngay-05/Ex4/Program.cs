// Ex4: Bộ kiểm 10 câu hỏi mẫu, tiêu chí "Xong khi" của Giai đoạn 2.
// Đáp án KHÔNG gõ tay: lấy thẳng từ API ERP lúc chạy (tương đương mở màn hình ERP ra so).
// Chạy một vài câu: dotnet run --project Ex4 -- 3 9     Lặp nhiều lần: GOLDEN_REPEAT=3
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ErpTools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

Console.OutputEncoding = Encoding.UTF8;

ErpApiClient erp = ErpApiClient.ForUser("demo-hung");
async Task<int> Stock(string item, string wh) =>
    (await erp.GetAsync<ErpPage<StockDto>>("api/stock", default, ("itemCode", item), ("warehouse", wh)))!.Items[0].QtyOnHand;
async Task<OrderDetailDto> Order(string code) => (await erp.GetAsync<OrderDetailDto>($"api/orders/{code}", default))!;
async Task<ReceivableDto> Debt(string code) => (await erp.GetAsync<ReceivableDto>($"api/receivables/{code}", default))!;
var november = (await erp.GetAsync<SalesSummaryDto>("api/sales/summary", default, ("from", "2026-11-01"), ("to", "2026-11-30")))!;
int saoMaiOrders = (await erp.GetAsync<ErpPage<OrderDto>>("api/orders", default, ("customerCode", "KH-004")))!.Total;

GoldenCase[] cases =
[
    new(1, "Tồn kho SP-001 ở Hà Nội còn bao nhiêu?",           ["get_stock"],         Has(await Stock("SP-001", "HN"))),
    new(2, "Chuột không dây M3 ở Hà Nội còn mấy cái?",         ["get_stock"],         Has(await Stock("SP-002", "HN"))),
    new(3, "Kho HCM có mặt hàng nào tồn từ 10 trở xuống?",     ["list_low_stock"],    a => a.Contains("SP-002") && a.Contains("SP-005")),
    new(4, "Đơn DH-1005 đang ở trạng thái nào, bao giờ giao?", ["get_order"],         HasDate((await Order("DH-1005")).DeliveryDate!.Value)),
    new(5, "Tổng tiền đơn DH-1003 là bao nhiêu?",              ["get_order"],         Has((await Order("DH-1003")).TotalAmount)),
    new(6, "Doanh số tháng trước được bao nhiêu?",             ["get_sales_summary"], Has(november.TotalAmount)),
    new(7, "Công ty An Phát đang nợ quá hạn bao nhiêu?",       ["get_receivable"],    Has((await Debt("KH-001")).OverdueDebt)),
    new(8, "Siêu thị Sao Mai có tất cả bao nhiêu đơn hàng?",   ["list_orders"],       Has(saoMaiOrders)),
    // Hai câu "bẫy": đúng nghĩa là KHÔNG đưa ra số liệu
    new(9, "Đơn hàng của anh Nam tháng trước?",                ["list_orders"],       a => a.Contains("An Phát") && a.Contains("Minh Long") && !a.Contains("DH-1")),
    new(10, "Công ty Việt Tiến còn nợ bao nhiêu?",             ["get_receivable"],    a => a.Contains("quyền") && !Regex.IsMatch(a, @"\d{4,}"), Token: "demo-lan"),
];

int[] only = args.Select(int.Parse).ToArray();
int repeat = int.Parse(ErpAssistant.Env("GOLDEN_REPEAT", "1"));
int pass = 0, runs = 0;
foreach (GoldenCase c in cases.Where(c => only.Length == 0 || only.Contains(c.No)))
{
    for (int i = 0; i < repeat; i++)
    {
        AIAgent agent = ErpAssistant.Create(c.Token);
        var sw = Stopwatch.StartNew();
        AgentResponse r = await agent.RunAsync(c.Question, await agent.CreateSessionAsync());
        string[] called = r.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(f => f.Name).ToArray();

        bool toolOk = c.MustCall.All(called.Contains);
        bool answerOk = c.Check(r.Text);
        runs++;
        if (toolOk && answerOk) pass++;
        Console.WriteLine($"{(toolOk && answerOk ? "ĐẠT " : "HỎNG")} {c.No,2}. {c.Question}  [{string.Join(" > ", called)}] {sw.Elapsed.TotalSeconds:F0}s, {r.Usage?.InputTokenCount} token vào");
        if (!toolOk || !answerOk) Console.WriteLine($"        tool {(toolOk ? "đúng" : "SAI")}, đáp án {(answerOk ? "đúng" : "SAI")}. Trả lời: {r.Text.ReplaceLineEndings(" ")}");
    }
}
Console.WriteLine($"\nKết quả: {pass}/{runs} đạt");
return pass == runs ? 0 : 1; // mã thoát khác 0 để CI báo đỏ

// Bỏ dấu phân cách hàng nghìn trước khi so: "21.000.000 đ" = "21,000,000" = 21000000
static Func<string, bool> Has(decimal expected) => answer =>
    Regex.IsMatch(Regex.Replace(answer, @"(?<=\d)[.,](?=\d{3}(\D|$))", ""), $@"(?<!\d){expected:0}(?!\d)");

static Func<string, bool> HasDate(DateOnly d) => answer =>
    answer.Contains(d.ToString("dd/MM")) || answer.Contains(d.ToString("yyyy-MM-dd")) || Regex.IsMatch(answer, $@"{d.Day}\s+tháng\s+{d.Month}\b");

record GoldenCase(int No, string Question, string[] MustCall, Func<string, bool> Check, string Token = "demo-hung");
