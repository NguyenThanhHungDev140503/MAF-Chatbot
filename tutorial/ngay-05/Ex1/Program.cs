// Ex1: Từ API ERP tới tool. Nhìn đúng những gì mô hình nhìn thấy: schema của tool và JSON kết quả.
// So sánh kết quả thô của ERP với DTO gọn. Bài này KHÔNG cần mô hình, chỉ cần ErpApi đang chạy.
using System.Text;
using System.Text.Json;
using ErpTools;
using Microsoft.Extensions.AI;

Console.OutputEncoding = Encoding.UTF8;

const string Token = "demo-hung";
var toolset = new ErpToolset(ErpApiClient.ForUser(Token), ErpAssistant.Today);
var pretty = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

// 1) Schema: đây là TẤT CẢ những gì mô hình biết về tool. Không có token, không có CancellationToken.
var listOrders = (AIFunction)toolset.All.Single(t => t.Name == "list_orders");
Console.WriteLine($"== Tool {listOrders.Name}\n{listOrders.Description}");
Console.WriteLine(JsonSerializer.Serialize(listOrders.JsonSchema, pretty));

// 2) Cùng câu hỏi "đơn của Siêu thị Sao Mai": ERP trả thô so với tool trả gọn
using var http = new HttpClient { BaseAddress = new Uri(ErpAssistant.Env("ERP_URL", "http://localhost:5080")) };
http.DefaultRequestHeaders.Authorization = new("Bearer", Token);
string rawAll = await http.GetStringAsync("api/orders?customerCode=KH-004&pageSize=200");
string raw = await http.GetStringAsync("api/orders?customerCode=KH-004&pageSize=10");

object? result = await listOrders.InvokeAsync(new AIFunctionArguments { ["customer"] = "Sao Mai" });
string slim = JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions);

Console.WriteLine($"\n== Kích thước kết quả\nERP thô, cả 61 đơn  : {Encoding.UTF8.GetByteCount(rawAll),7:N0} byte");
Console.WriteLine($"ERP thô, 10 đơn     : {Encoding.UTF8.GetByteCount(raw),7:N0} byte");
Console.WriteLine($"Tool gọn, 10 đơn    : {Encoding.UTF8.GetByteCount(slim),7:N0} byte");
Console.WriteLine($"Có lộ costAmount không?  thô: {raw.Contains("costAmount")}, gọn: {slim.Contains("costAmount")}");

// 3) Gọi thử từng tình huống, xem status và message mà mô hình sẽ đọc
await Show("Trang đầu của 61 đơn", "list_orders", new() { ["customer"] = "Sao Mai" }, hideData: true);
await Show("Trang cuối", "list_orders", new() { ["customer"] = "Sao Mai", ["page"] = 7 });
await Show("Tên trùng", "list_orders", new() { ["customer"] = "anh Nam", ["period"] = "LastMonth" });
await Show("Tên hàng mập mờ", "get_stock", new() { ["item"] = "màn hình" });
await Show("Mã không tồn tại", "get_stock", new() { ["item"] = "SP-999" });

async Task Show(string title, string tool, AIFunctionArguments args, bool hideData = false)
{
    var fn = (AIFunction)toolset.All.Single(t => t.Name == tool);
    var json = JsonSerializer.SerializeToNode(await fn.InvokeAsync(args), AIJsonUtilities.DefaultOptions)!.AsObject();
    if (hideData) json["data"] = $"({json["data"]!.AsArray().Count} dòng)";
    Console.WriteLine($"\n== {title}: {tool}\n{json.ToJsonString(pretty)}");
}
