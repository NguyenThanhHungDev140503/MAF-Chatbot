using ErpChatbot.Tests.Agent.TestSupport;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using FluentAssertions;

namespace ErpChatbot.Tests.Agent;

public class RbacFunctionInvokerTests
{
    [Fact]
    public async Task Invoker_WhenSalesCallsCustomerDebt_ReturnsStructuredPermissionDeniedError()
    {
        var userContext = new UserContext("sales_user");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()));

        var func = AIFunctionFactory.Create(() => "debt info", name: "get_customer_debt");
        var ctx = GroundedCtx(func);

        var result = await invoker(ctx, CancellationToken.None);
        result.Should().BeOfType<ToolSecurityError>();
        var err = (ToolSecurityError)result!;
        err.Error.Should().Be("PermissionDenied");
        err.Message.Should().Contain("sales_user").And.Contain("Debt:Read");
    }

    [Fact]
    public async Task Invoker_WhenCallingUnregisteredTool_ReturnsFailSecureError()
    {
        var userContext = new UserContext("admin_user");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()));

        var func = AIFunctionFactory.Create(() => "unregistered", name: "delete_database");
        var ctx = GroundedCtx(func);

        var result = await invoker(ctx, CancellationToken.None);
        result.Should().BeOfType<ToolSecurityError>();
        var err = (ToolSecurityError)result!;
        err.Error.Should().Be("PermissionDenied");
        err.Message.Should().Contain("Default Deny / Fail-Secure");
    }

    [Fact]
    public async Task Invoker_WhenAccountantCallsCustomerDebt_ExecutesSuccessfully()
    {
        var userContext = new UserContext("accountant_user");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()));

        var func = AIFunctionFactory.Create(() => "ok debt", name: "get_customer_debt");
        var ctx = GroundedCtx(func);

        var result = await invoker(ctx, CancellationToken.None);
        result?.ToString().Should().Be("ok debt");
    }

    [Fact]
    public async Task Invoker_WhenSalesCallsGetStock_ExecutesSuccessfully()
    {
        var userContext = new UserContext("sales_user");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()));

        var func = AIFunctionFactory.Create(() => "stock 100", name: "get_stock");
        var ctx = GroundedCtx(func);

        var result = await invoker(ctx, CancellationToken.None);
        result?.ToString().Should().Be("stock 100");
    }

    [Fact]
    public async Task Invoker_WhenToolThrows_ThrowsSanitizedAndLogsOriginalAtError()
    {
        var userContext = new UserContext("sales_user");
        var logger = new CapturingLogger();
        var expected = new InvalidOperationException("SELECT * FROM Items WHERE Code='X'");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()), logger);

        var func = AIFunctionFactory.Create(() => ThrowFor(expected), name: "get_stock");
        var ctx = GroundedCtx(func);

        Func<Task> act = async () => await invoker(ctx, CancellationToken.None);
        // Lỗi ném ra ngoài đã được làm sạch (telemetry sẽ ghi Message của nó); lỗi gốc chỉ nằm trong log.
        var thrown = await act.Should().ThrowAsync<InvalidOperationException>();
        thrown.Which.Message.Should().Be(RbacFunctionInvoker.ToolFailedMessage);
        thrown.Which.InnerException.Should().BeNull();

        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error && ReferenceEquals(e.Exception, expected));
    }

    [Fact]
    public async Task Invoker_WhenToolThrowsAndNoLogger_ThrowsSanitizedException()
    {
        var userContext = new UserContext("sales_user");
        var expected = new InvalidOperationException("SELECT * FROM Items WHERE Code='X'");
        var invoker = RbacFunctionInvoker.CreateInvoker(userContext, TestToolCatalog.Default(new InMemoryErpDataService()));

        var func = AIFunctionFactory.Create(() => ThrowFor(expected), name: "get_stock");
        var ctx = GroundedCtx(func);

        Func<Task> act = async () => await invoker(ctx, CancellationToken.None);
        var thrown = await act.Should().ThrowAsync<InvalidOperationException>();
        thrown.Which.Message.Should().Be(RbacFunctionInvoker.ToolFailedMessage).And.NotContain("SELECT");
    }

    [Theory]
    [InlineData("sales_user", "get_stock", true)]
    [InlineData("sales_user", "list_low_stock", true)]
    [InlineData("sales_user", "get_order_status", true)]
    [InlineData("sales_user", "get_customer_debt", false)]
    [InlineData("sales_user", "create_purchase_request", true)]
    [InlineData("accountant_user", "get_stock", true)]
    [InlineData("accountant_user", "list_low_stock", true)]
    [InlineData("accountant_user", "get_order_status", true)]
    [InlineData("accountant_user", "get_customer_debt", true)]
    [InlineData("accountant_user", "create_purchase_request", false)]
    [InlineData("admin_user", "get_stock", true)]
    [InlineData("admin_user", "list_low_stock", true)]
    [InlineData("admin_user", "get_order_status", true)]
    [InlineData("admin_user", "get_customer_debt", true)]
    [InlineData("admin_user", "create_purchase_request", true)]
    public async Task TC01_Invoker_PermissionMatrix_AllowsOrDeniesPerRole(string username, string toolName, bool allowed)
    {
        var catalog = TestToolCatalog.Default(new InMemoryErpDataService());
        var invoker = RbacFunctionInvoker.CreateInvoker(new UserContext(username), catalog);
        var func = AIFunctionFactory.Create(() => "ok", name: toolName);
        var ctx = GroundedCtx(func);

        var result = await invoker(ctx, CancellationToken.None);

        if (allowed)
        {
            result?.ToString().Should().Be("ok");
        }
        else
        {
            var err = result.Should().BeOfType<ToolSecurityError>().Subject;
            err.Error.Should().Be("PermissionDenied");
            err.Message.Should().Contain(catalog.PermissionOf(toolName)!);
        }
    }

    private static async Task<object?> InvokeGetStock(string? arg, params ChatMessage[] messages)
    {
        var invoker = RbacFunctionInvoker.CreateInvoker(new UserContext("sales_user"), TestToolCatalog.Default(new InMemoryErpDataService()));
        var func = AIFunctionFactory.Create(() => "ok", name: "get_stock");
        var ctx = new FunctionInvocationContext
        {
            Function = func,
            Arguments = new AIFunctionArguments { ["productCode"] = arg },
            Messages = messages,
        };
        return await invoker(ctx, CancellationToken.None);
    }

    [Fact]
    public async Task Grounding_CodeNotInUserText_IsRejected_ToolNeverRuns()
    {
        // Khách chỉ chào (bằng ngôn ngữ nào cũng được), model tự bịa SP-001.
        var result = await InvokeGetStock("SP-001", new ChatMessage(ChatRole.User, "Hello there!"));

        result.Should().BeOfType<ToolSecurityError>().Which.Error.Should().Be("ArgumentNotInRequest");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Grounding_EmptyCode_IsRejected(string? arg)
    {
        var result = await InvokeGetStock(arg, new ChatMessage(ChatRole.User, "Tồn kho SP-001?"));

        result.Should().BeOfType<ToolSecurityError>();
    }

    [Fact]
    public async Task Grounding_CodeInUserTextIgnoringCase_Runs()
    {
        var result = await InvokeGetStock("SP-001", new ChatMessage(ChatRole.User, "còn bao nhiêu sp-001?"));

        result?.ToString().Should().Be("ok");
    }

    [Fact]
    public async Task Grounding_CodeFromEarlierToolResult_Runs()
    {
        // Chuỗi tool: tool trước trả mã, tool sau dùng mã đó dù người dùng chưa gõ.
        var toolResult = new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c1", "đơn DH-1001 mua SP-004")]);

        var result = await InvokeGetStock("SP-004", new ChatMessage(ChatRole.User, "Đơn DH-1001 gồm gì?"), toolResult);

        result?.ToString().Should().Be("ok");
    }

    [Fact]
    public async Task Grounding_CodeOnlyInAssistantText_IsRejected()
    {
        // Lời của chính model không được dùng làm bằng chứng.
        var result = await InvokeGetStock("SP-001",
            new ChatMessage(ChatRole.User, "Chào"),
            new ChatMessage(ChatRole.Assistant, "Bạn muốn xem SP-001 không?"));

        result.Should().BeOfType<ToolSecurityError>();
    }

    // Ngữ cảnh hợp lệ: các tham số mã đều có giá trị và nằm trong lời người dùng.
    private static FunctionInvocationContext GroundedCtx(AIFunction func) => new()
    {
        Function = func,
        Arguments = new AIFunctionArguments { ["productCode"] = "SP-001", ["orderCode"] = "SP-001", ["customerCode"] = "SP-001" },
        Messages = [new ChatMessage(ChatRole.User, "Xem SP-001")],
    };

    private static string ThrowFor(Exception ex) => throw ex;
}

internal sealed class CapturingLogger : ILogger
{
    public List<(LogLevel Level, Exception? Exception)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add((logLevel, exception));
    }
}
