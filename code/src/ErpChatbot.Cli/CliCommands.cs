using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;

namespace ErpChatbot.Cli;

public interface ICliCommand
{
    IReadOnlyList<string> Names { get; }          // "/user", "/role"
    string Usage { get; }                         // dòng hiện trong /help
    bool AcceptsArguments => false;
    Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken);
}

internal sealed class ExitCommand : ICliCommand
{
    public IReadOnlyList<string> Names => ["/exit", "/quit"];
    public string Usage => "/exit";

    public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
        => Task.FromResult(CliInputResult.Exit);
}

internal sealed class ResetCommand(IErpAgentService agentService) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/reset", "/new"];
    public string Usage => "/reset";

    public async Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        await agentService.ResetSessionAsync();
        Console.WriteLine("\n[HỆ THỐNG] Đã bắt đầu hội thoại mới. Hội thoại cũ vẫn mở lại được bằng /load.\n");
        return CliInputResult.Handled;
    }
}

internal sealed class StatsCommand(IErpAgentService agentService) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/stats"];
    public string Usage => "/stats";

    public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        var stats = agentService.GetStats();
        Console.WriteLine($"\n--- THỐNG KÊ PHIÊN CHAT ---");
        Console.WriteLine($"Số lượt trò chuyện: {stats.TurnCount}");
        Console.WriteLine($"Tổng Token vào (Input):  {stats.TotalInputTokens}");
        Console.WriteLine($"Tổng Token ra (Output): {stats.TotalOutputTokens}");
        Console.WriteLine($"Tổng Token đã dùng:     {stats.TotalTokens}\n");
        return Task.FromResult(CliInputResult.Handled);
    }
}

internal sealed class SwitchUserCommand(IErpAgentService agentService, IUserContext userContext) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/user", "/role"];
    public string Usage => "/user <tên>";
    public bool AcceptsArguments => true;

    public async Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("\n[HƯỚNG DẪN] Cú pháp: /user <tên_user> (ví dụ: /user sales_user, /user accountant_user, /user admin_user)\n");
            return CliInputResult.Handled;
        }

        try
        {
            userContext.SwitchUser(args[0]);
            await agentService.ResetSessionAsync();
            var u = userContext.CurrentUser;
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"\n[NGƯỜI DÙNG] Đã chuyển sang tài khoản: {u.Username} ({u.FullName})");
            Console.WriteLine($"  Vai trò: {string.Join(", ", u.Roles.Select(r => r.Name))}");
            Console.WriteLine($"  Quyền hạn: {string.Join(", ", u.EffectivePermissions)}");
            Console.WriteLine("  (Đã tự động làm mới phiên hội thoại để bảo mật dữ liệu giữa các người dùng)\n");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[LỖI] {ex.Message}\n");
            Console.ResetColor();
        }

        return CliInputResult.Handled;
    }
}

internal sealed class WhoAmICommand(IUserContext userContext) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/whoami"];
    public string Usage => "/whoami";

    public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        var u = userContext.CurrentUser;
        Console.WriteLine($"\n--- THÔNG TIN TÀI KHOẢN ĐANG ĐĂNG NHẬP ---");
        Console.WriteLine($"Mã:       {u.Id}");
        Console.WriteLine($"Tên user: {u.Username}");
        Console.WriteLine($"Họ tên:   {u.FullName}");
        Console.WriteLine($"Vai trò:  {string.Join(", ", u.Roles.Select(r => $"{r.Name} ({r.Description})"))}");
        Console.WriteLine($"Quyền:    {string.Join(", ", u.EffectivePermissions)}\n");
        return Task.FromResult(CliInputResult.Handled);
    }
}

internal sealed class InfoCommand(IUserContext userContext, LlmOptions llmOptions, ErpOptions erpOptions, Func<string> usages) : ICliCommand
{
    public IReadOnlyList<string> Names => ["/info", "/help"];
    public string Usage => "/info";

    public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
    {
        var u = userContext.CurrentUser;
        Console.WriteLine($"\n--- THÔNG TIN HỆ THỐNG ---");
        Console.WriteLine($"Trợ lý:    {erpOptions.AssistantName} ({erpOptions.CompanyName})");
        Console.WriteLine($"Chỉ dẫn:   {erpOptions.Instructions}");
        Console.WriteLine($"Tài khoản: {u.Username} (Vai trò: {string.Join(", ", u.Roles.Select(r => r.Name))})");
        Console.WriteLine($"Provider:  {llmOptions.Provider} | Model: {llmOptions.Model}");
        Console.WriteLine($"Endpoint:  {llmOptions.Ollama.Endpoint}");
        Console.WriteLine($"Lệnh: {usages()}\n");
        return Task.FromResult(CliInputResult.Handled);
    }
}
