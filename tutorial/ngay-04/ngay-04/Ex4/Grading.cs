using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

// Chấm bằng evaluation có sẵn của MAF: LocalEvaluator chạy ngay trên máy, không tốn thêm lời gọi mô hình.
static class Grading
{
    public static async Task<(bool ToolOk, bool? AnswerOk)> GradeAsync(AIAgent agent, BenchCase c, AgentResponse response)
    {
        // ToolCallArgsMatch: mỗi lời gọi mong đợi phải có, đúng tên VÀ đúng tham số. Nó bỏ qua lời gọi thừa nên đếm thêm.
        var tools = await agent.EvaluateAsync([ArgumentsAsText(response)], [c.Question], new LocalEvaluator(EvalChecks.ToolCallArgsMatch()),
            expectedToolCalls: [c.ExpectedTools]);
        int calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Count();
        bool toolOk = tools.AllPassed && calls == c.ExpectedTools.Length;

        if (c.MustContain.Length == 0) return (toolOk, null);

        var answer = await agent.EvaluateAsync([response], [c.Question], new LocalEvaluator(
            FunctionEvaluator.Create("dung_so_lieu", (string text) =>
                c.MustContain.All(p => Regex.IsMatch(text, p, RegexOptions.IgnoreCase)))));
        return (toolOk, answer.AllPassed);
    }

    // ToolCallArgsMatch (MAF 1.29) không coi 10 dạng JSON do mô hình gửi bằng số 10 của C#, nên so tất cả dưới dạng chữ.
    private static AgentResponse ArgumentsAsText(AgentResponse response) => new([
        .. response.Messages.Select(m => new ChatMessage(m.Role, [
            .. m.Contents.Select(content => content is FunctionCallContent f
                ? new FunctionCallContent(f.CallId, f.Name, f.Arguments?.ToDictionary(a => a.Key, a => (object?)a.Value?.ToString()))
                : content),
        ])),
    ]);

    // Đưa câu trả lời dựng sẵn vào bộ chấm để chắc nó chấm đúng cả trường hợp đạt lẫn trường hợp sai.
    public static async Task<int> SelfCheckAsync(AIAgent agent)
    {
        BenchCase two = new("hai mã", "So sánh SP-002 và SP-003",
            [Expect("get_stock", "productCode", "SP-002"), Expect("get_stock", "productCode", "SP-003")], [@"\b8\b"]);
        BenchCase threshold = new("ngưỡng", "Dưới 10?", [Expect("list_low_stock", "threshold", "10")], []);
        BenchCase hello = new("chào", "Chào bạn", [], []);

        Check((await GradeAsync(agent, two, Reply("SP-002 còn 8", ("get_stock", "productCode", "SP-002"), ("get_stock", "productCode", "SP-003")))) == (true, true),
            "gọi đúng hai mã: đạt");
        Check(!(await GradeAsync(agent, two, Reply("8", ("get_stock", "productCode", "SP-002"), ("get_stock", "productCode", "SP-002")))).ToolOk,
            "tra SP-002 hai lần: sai");
        Check((await GradeAsync(agent, two, Reply("không biết", ("get_stock", "productCode", "SP-002")))).AnswerOk == false,
            "câu trả lời thiếu số liệu: sai");
        Check((await GradeAsync(agent, threshold, Reply("ok", ("list_low_stock", "threshold", Json("10"))))).ToolOk,
            "ngưỡng 10 (kiểu JSON như mô hình gửi): đạt");
        Check(!(await GradeAsync(agent, threshold, Reply("ok", ("list_low_stock", "threshold", Json("99"))))).ToolOk,
            "ngưỡng 99 thay vì 10: sai");
        Check(!(await GradeAsync(agent, hello, Reply("chào", ("get_stock", "productCode", "SP-001")))).ToolOk,
            "câu chào mà vẫn gọi tool: sai");

        Console.WriteLine("Self-check: ĐẠT");
        return 0;
    }

    private static ExpectedToolCall Expect(string tool, string argument, string value) =>
        new(tool, new Dictionary<string, object> { [argument] = value });

    private static object Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static AgentResponse Reply(string text, params (string Tool, string Argument, object Value)[] calls) =>
        new([
            .. calls.Select((c, i) => new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent($"c{i}", c.Tool, new Dictionary<string, object?> { [c.Argument] = c.Value })])),
            new ChatMessage(ChatRole.Assistant, text),
        ]);

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException($"Self-check HỎNG: {what}");
        Console.WriteLine($"  ok  {what}");
    }
}
