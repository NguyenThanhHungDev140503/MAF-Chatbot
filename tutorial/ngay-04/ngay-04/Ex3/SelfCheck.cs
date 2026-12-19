using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;

// dotnet run -- --self-check : kiểm 4 luật an toàn bằng mô hình giả, không cần Ollama.
static class SelfCheck
{
    public static async Task<int> RunAsync()
    {
        string folder = Directory.CreateTempSubdirectory("ex3-").FullName;
        var hung = new ErpUser("hung", "Hùng", "Thủ kho", "HN");
        var lan = new ErpUser("lan", "Lan", "Kinh doanh", "HCM");
        ErpUser current = hung;

        var model = new FakeClient();
#pragma warning disable MAAI001
        IChatReducer lastTurns = new SlidingWindowCompactionStrategy(CompactionTriggers.TurnsExceed(5)).AsChatReducer();
#pragma warning restore MAAI001
        AIAgent agent = model.AsAIAgent(new ChatClientAgentOptions
        {
            ChatHistoryProvider = new FileChatHistoryProvider(folder, () => current, lastTurns),
        });
        AgentSession session = await agent.CreateSessionAsync();
        await agent.RunAsync("mở đầu", session);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => agent.RunAsync($"câu {i}", session)));
        string file = Directory.GetFiles(folder, "*.json").Single();
        int stored = JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("messages").GetArrayLength();
        Check(stored == 42, $"21 lượt (20 lượt chạy cùng lúc) lưu đủ 42 tin, thực tế {stored}");

        await agent.RunAsync("câu cuối", session);
        Check(model.LastMessageCount <= 12, $"mô hình chỉ nhận vài lượt gần nhất ({model.LastMessageCount} tin), kho vẫn đủ");

        string saved = (await agent.SerializeSessionAsync(session)).GetRawText();
        Check(!saved.Contains("câu cuối") && saved.Length < 200, $"session chỉ giữ conversationId ({saved.Length} byte)");

        current = lan;
        AgentSession stolen = await agent.DeserializeSessionAsync(JsonSerializer.Deserialize<JsonElement>(saved));
        Check(await Throws<UnauthorizedAccessException>(() => agent.RunAsync("xem lại", stolen)),
            "Lan mở session của Hùng thì bị chặn");

        current = hung;
        string tampered = Regex.Replace(saved, "[0-9a-f]{32}", "../../x");
        AgentSession bad = await agent.DeserializeSessionAsync(JsonSerializer.Deserialize<JsonElement>(tampered));
        Check(tampered != saved && await Throws<InvalidDataException>(() => agent.RunAsync("xem lại", bad)),
            "conversationId bị sửa thành ../../x thì bị chặn");

        string otherBranch = JsonSerializer.Serialize(new ErpTools(() => hung).GetStock("SP-003"));
        Check(otherBranch.Contains("error") && !otherBranch.Contains("quantity"), "Hùng (HN) không xem được hàng chỉ có ở HCM");

        Directory.Delete(folder, recursive: true);
        Console.WriteLine("Self-check: ĐẠT");
        return 0;
    }

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException($"Self-check HỎNG: {what}");
        Console.WriteLine($"  ok  {what}");
    }

    private static async Task<bool> Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); return false; }
        catch (T) { return true; }
    }

    private sealed class FakeClient : IChatClient
    {
        public int LastMessageCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastMessageCount = messages.Count();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
