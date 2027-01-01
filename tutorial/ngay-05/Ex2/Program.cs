// Ex2: ErpChat với bộ tool ERP đầy đủ. Đăng nhập là Hùng hoặc Lan để thấy ERP tự phân quyền.
// Chạy: dotnet run --project Ex2 -- demo-hung    (hoặc demo-lan)
// Lệnh: /new  /user <token>  /exit
using System.Text;
using ErpTools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

string token = args.FirstOrDefault() ?? "demo-hung";
AIAgent agent = ErpAssistant.Create(token);
AgentSession session = await agent.CreateSessionAsync();
Console.WriteLine($"ErpChat, đăng nhập bằng {token}. Lệnh: /new /user <token> /exit");

while (true)
{
    Console.Write("\nBạn: ");
    string? input = Console.ReadLine()?.Trim();
    if (input is null or "/exit") break;
    if (input.Length == 0) continue;
    if (input == "/new" || input.StartsWith("/user "))
    {
        // Đổi người dùng = agent mới (tool mang token mới) VÀ session mới, để không lẫn dữ liệu của người trước
        if (input.StartsWith("/user ")) token = input[6..].Trim();
        agent = ErpAssistant.Create(token);
        session = await agent.CreateSessionAsync();
        Console.WriteLine($"(hội thoại mới, đăng nhập bằng {token})");
        continue;
    }

    Console.Write("Trợ lý: ");
    await foreach (AgentResponseUpdate update in agent.RunStreamingAsync(input, session))
    {
        // In lời gọi tool để thấy mô hình chọn tool nào, tham số gì
        foreach (FunctionCallContent call in update.Contents.OfType<FunctionCallContent>())
            Console.Write($"\n  [gọi {call.Name}: {string.Join(", ", call.Arguments?.Select(a => $"{a.Key}={a.Value}") ?? [])}]\n  ");
        Console.Write(update.Text);
    }
    Console.WriteLine();
}
