using ErpChatbot.Core.Interfaces;

namespace ErpChatbot.Cli;

// /save và /load [tên]: phần chung là lấy tên và báo khi tên không hợp lệ.
public abstract class NamedConversationCommand : ICliCommand
{
    public abstract IReadOnlyList<string> Names { get; }
    public abstract string Usage { get; }
    public bool AcceptsArguments => true;

    public async Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        var name = args.Length == 0 ? "default" : string.Join(' ', args);
        try
        {
            Console.WriteLine($"\n[HỘI THOẠI] {await RunAsync(name, cancellationToken)}\n");
        }
        catch (ArgumentException)
        {
            Console.WriteLine("\n[HƯỚNG DẪN] Tên chỉ gồm chữ không dấu, số, '-' và '_' (tối đa 64 ký tự).\n");
        }

        return CliInputResult.Handled;
    }

    protected abstract Task<string> RunAsync(string name, CancellationToken cancellationToken);
}

public sealed class SaveConversationCommand(IErpAgentService agentService) : NamedConversationCommand
{
    public override IReadOnlyList<string> Names => ["/save"];
    public override string Usage => "/save [tên]";

    protected override async Task<string> RunAsync(string name, CancellationToken cancellationToken)
    {
        await agentService.SaveConversationAsync(name, cancellationToken);
        return $"Đã lưu '{name}'.";
    }
}

public sealed class LoadConversationCommand(IErpAgentService agentService) : NamedConversationCommand
{
    public override IReadOnlyList<string> Names => ["/load"];
    public override string Usage => "/load [tên]";

    protected override async Task<string> RunAsync(string name, CancellationToken cancellationToken) =>
        await agentService.LoadConversationAsync(name, cancellationToken)
            ? $"Đã mở lại '{name}'."
            : $"Không có hội thoại '{name}'.";
}

public sealed class HistoryCommand(IErpAgentService agentService) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/history"];
    public string Usage => "/history";

    public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        var history = agentService.GetHistory();
        Console.WriteLine(history.Count == 0 ? "\n(Chưa có lịch sử)\n" : "\n--- LỊCH SỬ HỘI THOẠI ---");
        foreach (var entry in history)
        {
            Console.WriteLine($"  {entry.Role,-9} {entry.Text}");
        }

        if (history.Count > 0) Console.WriteLine();
        return Task.FromResult(CliInputResult.Handled);
    }
}
