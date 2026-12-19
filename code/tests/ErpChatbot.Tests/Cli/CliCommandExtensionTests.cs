using ErpChatbot.Cli;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Tests.Agent.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Tests.Cli;

// OCP: thêm lệnh CLI mới = 1 class ICliCommand, không sửa CliCommandHandler.
[Collection("Console")]
public class CliCommandExtensionTests
{
    private sealed class PingCommand : ICliCommand
    {
        public int Runs { get; private set; }
        public IReadOnlyList<string> Names => ["/ping"];
        public string Usage => "/ping";

        public Task<CliInputResult> ExecuteAsync(string[] args, CancellationToken cancellationToken)
        {
            Runs++;
            return Task.FromResult(CliInputResult.Handled);
        }
    }

    private static CliCommandHandler Handler(params ICliCommand[] extra)
    {
        var userContext = new UserContext("sales_user");
        var erpOptions = Options.Create(new ErpOptions());
        var service = TestAgentFactory.Create(new ScriptedChatClient(), new ErpChatbot.Infrastructure.Services.InMemoryErpDataService(), userContext, erpOptions);
        return new CliCommandHandler(service, userContext, new LlmOptions(), erpOptions.Value, extra);
    }

    private static async Task<string> Capture(Func<Task> action)
    {
        using var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try { await action(); }
        finally { Console.SetOut(original); }
        return writer.ToString();
    }

    [Fact]
    public async Task ExtraCommand_Runs_AndShowsInHelp()
    {
        var ping = new PingCommand();
        var handler = Handler(ping);

        (await handler.HandleInputAsync("/PING", CancellationToken.None)).Should().Be(CliInputResult.Handled);
        var help = await Capture(() => handler.HandleInputAsync("/help", CancellationToken.None));

        ping.Runs.Should().Be(1);
        help.Should().Contain("/ping").And.Contain("/user <tên>").And.Contain("/exit");
    }

    [Theory]
    [InlineData("/reset bây giờ")]
    [InlineData("/exit now")]
    [InlineData("/userx sales_user")]
    public async Task UnknownOrUnexpectedArguments_AreRejected(string input)
    {
        var output = await Capture(async () =>
            (await Handler().HandleInputAsync(input, CancellationToken.None)).Should().Be(CliInputResult.Handled));

        output.Should().Contain("không hợp lệ");
    }

    [Fact]
    public void DuplicateCommandName_Throws()
    {
        var build = () => Handler(new PingCommand(), new PingCommand());

        build.Should().Throw<ArgumentException>();
    }
}
