// Ex3: Câu hỏi mập mờ. Chạy cùng một câu với hai bộ tool:
//   A) tool "ngây thơ": nhiều khách trùng tên thì lặng lẽ lấy người đầu tiên
//   B) ErpToolset: trả need_clarification kèm danh sách, agent hỏi lại
// Cùng mô hình, cùng instructions. Khác nhau chỉ ở kết quả của tool.
using System.ComponentModel;
using System.Text;
using ErpTools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

Console.OutputEncoding = Encoding.UTF8;

const string Token = "demo-hung";
const string Question = "Cho tôi xem đơn hàng của anh Nam tháng trước";

ErpApiClient erp = ErpApiClient.ForUser(Token);

[Description("Liệt kê đơn bán hàng của một khách trong tháng trước.")]
async Task<object> NaiveListOrders([Description("Tên khách hàng hoặc người liên hệ")] string customer)
{
    var customers = await erp.GetAsync<ErpPage<CustomerDto>>("api/customers", default, ("q", customer.Replace("anh ", "")));
    CustomerDto first = customers!.Items.First(); // LỖI THIẾT KẾ: tự chọn thay người dùng, không báo gì
    var page = await erp.GetAsync<ErpPage<OrderDto>>("api/orders", default,
        ("customerCode", first.CustomerCode), ("from", new DateOnly(2026, 11, 1)), ("to", new DateOnly(2026, 11, 30)));
    return page!.Items;
}

Console.WriteLine("=== A) Tool ngây thơ");
AIAgent naive = ErpAssistant.Create(Token, [AIFunctionFactory.Create(NaiveListOrders, name: "list_orders")]);
await Ask(naive, await naive.CreateSessionAsync(), Question);

Console.WriteLine("\n=== B) Tool biết nói 'chưa rõ'");
AIAgent agent = ErpAssistant.Create(Token);
AgentSession session = await agent.CreateSessionAsync();
await Ask(agent, session, Question);
await Ask(agent, session, "Nam bên Minh Long");   // session giữ câu trước nên agent hiểu đây là câu trả lời

static async Task Ask(AIAgent agent, AgentSession session, string question)
{
    Console.WriteLine($"\nBạn: {question}");
    AgentResponse r = await agent.RunAsync(question, session);
    foreach (FunctionCallContent c in r.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
        Console.WriteLine($"  [gọi {c.Name}: {string.Join(", ", c.Arguments?.Select(a => $"{a.Key}={a.Value}") ?? [])}]");
    Console.WriteLine($"Trợ lý: {r.Text}");
}
