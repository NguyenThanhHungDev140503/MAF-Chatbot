using System.Diagnostics;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Cli;

public enum CliInputResult
{
    Handled,
    Exit,
    Ignored,
    SendToLlm
}

public class CliCommandHandler
{
    private readonly Dictionary<string, ICliCommand> _byName = new(StringComparer.OrdinalIgnoreCase);

    public CliCommandHandler(
        IErpAgentService agentService,
        IOptions<LlmOptions> llmOptions,
        IOptions<ErpOptions> erpOptions)
        : this(agentService, new UserContext(), llmOptions.Value, erpOptions.Value)
    {
    }

    public CliCommandHandler(
        IErpAgentService agentService,
        LlmOptions llmOptions,
        ErpOptions erpOptions)
        : this(agentService, new UserContext(), llmOptions, erpOptions)
    {
    }

    public CliCommandHandler(
        IErpAgentService agentService,
        IUserContext userContext,
        IOptions<LlmOptions> llmOptions,
        IOptions<ErpOptions> erpOptions,
        IEnumerable<ICliCommand> extraCommands)
        : this(agentService, userContext, llmOptions.Value, erpOptions.Value, extraCommands)
    {
    }

    public CliCommandHandler(
        IErpAgentService agentService,
        IUserContext userContext,
        LlmOptions llmOptions,
        ErpOptions erpOptions,
        IEnumerable<ICliCommand>? extraCommands = null)
    {
        List<ICliCommand> commands =
        [
            new SwitchUserCommand(agentService, userContext),
            new WhoAmICommand(userContext),
            new ResetCommand(agentService),
            new StatsCommand(agentService),
            new InfoCommand(userContext, llmOptions, erpOptions, () => string.Join(", ", _byName.Values.Distinct().Select(c => c.Usage))),
            new ExitCommand(),
            .. extraCommands ?? [],
        ];

        foreach (var command in commands)
        {
            foreach (var name in command.Names)
            {
                if (!_byName.TryAdd(name, command))
                {
                    throw new ArgumentException($"Lệnh CLI bị trùng tên: '{name}'.", nameof(extraCommands));
                }
            }
        }
    }

    public async Task<CliInputResult> HandleInputAsync(string input, CancellationToken cancellationToken)
    {
        var trimmed = input.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return CliInputResult.Ignored;
        }

        if (!trimmed.StartsWith('/'))
        {
            return CliInputResult.SendToLlm;
        }

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var args = parts[1..];
        if (_byName.TryGetValue(parts[0], out var found) && (args.Length == 0 || found.AcceptsArguments))
        {
            return await found.ExecuteAsync(args, cancellationToken);
        }

        Console.WriteLine($"\n[CẢNH BÁO] Lệnh '{trimmed}' không hợp lệ. Gõ /info hoặc /help để xem danh sách lệnh.\n");
        return CliInputResult.Handled;
    }
}

public class CliChatLoop
{
    private readonly IErpAgentService _agentService;
    private readonly CliCommandHandler _commandHandler;

    public CliChatLoop(IErpAgentService agentService, CliCommandHandler commandHandler)
    {
        _agentService = agentService;
        _commandHandler = commandHandler;
    }

    public static void PrintHealth(bool isHealthy, string message)
    {
        Console.ForegroundColor = isHealthy ? ConsoleColor.Green : ConsoleColor.Yellow;
        Console.WriteLine(isHealthy ? $"[SẴN SÀNG] {message}\n" : $"\n[CẢNH BÁO KẾT NỐI] {message}\n");
        Console.ResetColor();
    }

    public async Task<bool> ProcessLineAsync(string rawInput, CancellationToken userCancellation)
    {
        try
        {
            var inputResult = await _commandHandler.HandleInputAsync(rawInput, userCancellation);
            if (inputResult == CliInputResult.Exit)
            {
                Console.WriteLine("Tạm biệt!");
                return false;
            }
            if (inputResult != CliInputResult.SendToLlm)
            {
                return true;
            }

            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write("Trợ lý: ");
            Console.ResetColor();

            long turnTokens = 0;
            long elapsedMs = 0;

            await foreach (var evt in _agentService.RunStreamingAsync(rawInput, HandleApprovalRequestAsync, userCancellation))
            {
                switch (evt)
                {
                    case AgentTextChunkEvent chunk:
                        Console.Write(chunk.Text);
                        break;
                    case AgentToolExecutionEvent toolEvt:
                        Console.ForegroundColor = ConsoleColor.DarkGray;
                        Console.WriteLine(toolEvt.Success 
                            ? $"\n   [tool] {toolEvt.ToolName}({toolEvt.ArgumentsSummary}) -> ok ({toolEvt.ElapsedMs}ms)" 
                            : $"\n   [tool] {toolEvt.ToolName} -> LỖI: {toolEvt.Error}");
                        Console.ResetColor();
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.Write("Trợ lý: ");
                        Console.ResetColor();
                        break;
                    case ConversationNotSavedEvent:
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine("\n[CẢNH BÁO] Chưa lưu được hội thoại. Câu trả lời vẫn đúng.");
                        Console.ResetColor();
                        break;
                    case AgentTurnCompletedEvent completed:
                        turnTokens = completed.InputTokens + completed.OutputTokens;
                        elapsedMs = completed.ElapsedMs;
                        break;
                }
            }

            Console.WriteLine();
            var currentStats = _agentService.GetStats();
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"  [Thời gian: {elapsedMs}ms | Token lượt này: {turnTokens} | Token tích luỹ: {currentStats.TotalTokens}]");
            Console.ResetColor();
            Console.WriteLine();
        }
        catch (OperationCanceledException) when (userCancellation.IsCancellationRequested)
        {
            WriteLine(ConsoleColor.Yellow, "\n(đã hủy phản hồi)");
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            // Không in ex.Message: lỗi từ tool/ERP (ví dụ timeout mang SQL) có thể thoát ra theo đường này.
            WriteLine(ConsoleColor.Red, "\n[Mất kết nối tới Ollama hoặc ERP. Thử lại hoặc gõ /reset]");
        }
        catch (Exception)
        {
            // Không in ex.Message: lỗi tool lặp quá giới hạn mang nguyên văn lỗi (có thể chứa SQL).
            WriteLine(ConsoleColor.Red, "\n[Lỗi xử lý yêu cầu. Thử lại hoặc gõ /reset]");
        }

        return true;
    }

    private static Task<bool> HandleApprovalRequestAsync(AgentApprovalRequiredEvent req)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        string argsStr = string.Join(", ", req.Arguments.Select(a => $"{a.Key}={a.Value}"));
        Console.Write($"\n   [cần duyệt] {req.ToolName}({argsStr}). Đồng ý? (y/n): ");
        Console.ResetColor();

        string? response = Console.ReadLine()?.Trim().ToLowerInvariant();
        bool approved = response == "y";

        Console.ForegroundColor = approved ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine(approved ? "   -> Đã duyệt thực thi." : "   -> Đã từ chối thực thi.");
        Console.ResetColor();

        Console.ForegroundColor = ConsoleColor.Green;
        Console.Write("Trợ lý: ");
        Console.ResetColor();

        return Task.FromResult(approved);
    }

    private static void WriteLine(ConsoleColor color, string text)
    {
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ResetColor();
    }
}
