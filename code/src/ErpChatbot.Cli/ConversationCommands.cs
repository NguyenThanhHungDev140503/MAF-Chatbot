using ErpChatbot.Core.Interfaces;

namespace ErpChatbot.Cli;

// /load: in danh sách hội thoại đã lưu. /load <số>: mở hội thoại theo số trong danh sách vừa in.
public sealed class LoadConversationCommand(IErpAgentService agentService) : ICliCommand
{
    private IReadOnlyList<ConversationSummary> _listed = [];

    public IReadOnlyList<string> Names => ["/load"];
    public string Usage => "/load [số]";
    public bool AcceptsArguments => true;

    public async Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length == 0 || _listed.Count == 0)
        {
            _listed = await agentService.ListConversationsAsync(cancellationToken);
        }

        if (args.Length == 0)
        {
            PrintList();
        }
        else if (args.Length == 1 && int.TryParse(args[0], out var number) && number >= 1 && number <= _listed.Count
                 && await agentService.OpenConversationAsync(_listed[number - 1].Id, cancellationToken))
        {
            Console.WriteLine($"\n[HỘI THOẠI] Đã mở lại '{_listed[number - 1].Title}'. Gõ /history để xem.\n");
        }
        else
        {
            Console.WriteLine($"\n[HỘI THOẠI] Không có hội thoại số '{string.Join(' ', args)}'. Gõ /load để xem danh sách.\n");
        }

        return CliInputResult.Handled;
    }

    private void PrintList()
    {
        if (_listed.Count == 0)
        {
            Console.WriteLine("\n[HỘI THOẠI] Chưa có hội thoại nào được lưu.\n");
            return;
        }

        Console.WriteLine("\n--- HỘI THOẠI ĐÃ LƯU (mới nhất trước) ---");
        for (var i = 0; i < _listed.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {_listed[i].Title} ({_listed[i].UpdatedAt.ToLocalTime():dd/MM HH:mm})");
        }

        Console.WriteLine("Gõ /load <số> để mở lại.\n");
    }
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
