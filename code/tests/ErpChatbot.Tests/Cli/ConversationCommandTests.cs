using ErpChatbot.Cli;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Cli;

[Collection("Console")]
public sealed class ConversationCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cli-conv-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<string> Run(params string[] lines)
    {
        var user = new UserContext("sales_user");
        var erp = Options.Create(new ErpOptions());
        var service = TestAgentFactory.Create(new ScriptedChatClient([new TextContent("chào bạn")]), new InMemoryErpDataService(), user, erp,
            new FileConversationStore(Options.Create(new ConversationOptions { Directory = _dir })));
        var handler = new CliCommandHandler(service, user, new LlmOptions(), erp.Value,
            [new SaveConversationCommand(service), new LoadConversationCommand(service), new HistoryCommand(service)]);

        using var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try
        {
            foreach (var line in lines)
            {
                if (await handler.HandleInputAsync(line, CancellationToken.None) == CliInputResult.SendToLlm)
                {
                    await foreach (var _ in service.RunStreamingAsync(line)) { }
                }
            }
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString();
    }

    [Fact]
    public async Task Save_New_Load_BringsHistoryBack()
    {
        var output = await Run("xin chào", "/save ca1", "/new", "/history", "/load ca1", "/history");

        output.Should().ContainEquivalentOf("đã lưu").And.Contain("Chưa có lịch sử").And.ContainEquivalentOf("đã mở");
        output[output.IndexOf("đã mở", StringComparison.OrdinalIgnoreCase)..].Should().Contain("xin chào").And.Contain("chào bạn");
    }

    [Fact]
    public async Task MissingConversationAndUnsafeName_GetClearMessages()
    {
        var output = await Run("/load khong-co", "/save ../x", "/load a b");

        output.Should().Contain("Không có hội thoại 'khong-co'").And.Contain("Tên chỉ gồm");
    }

    [Fact]
    public async Task Help_ListsConversationCommands()
    {
        var output = await Run("/help");

        output.Should().Contain("/save [tên]").And.Contain("/load [tên]").And.Contain("/history");
    }
}
