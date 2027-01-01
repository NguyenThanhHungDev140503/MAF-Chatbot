using System.Text;
using ErpChatbot.Agent.Context;
using ErpChatbot.Agent.Pipeline;
using ErpChatbot.Agent.Security;
using ErpChatbot.Agent.Services;
using ErpChatbot.Agent.Tools;
using ErpChatbot.Cli;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using ErpChatbot.Core.Models.Rbac;
using ErpChatbot.Infrastructure.Factories;
using ErpChatbot.Infrastructure.Http;
using ErpChatbot.Infrastructure.Services;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var builder = Host.CreateApplicationBuilder(args);

// shortcut: tắt log ra console (nó in stack trace lỗi tool vào cửa sổ chat), Ngày 4 thêm log file/server.
builder.Logging.ClearProviders();

builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection(LlmOptions.SectionName));
builder.Services.Configure<ErpOptions>(builder.Configuration.GetSection(ErpOptions.SectionName));

var envProvider = Environment.GetEnvironmentVariable("LLM_PROVIDER");
var envModel = Environment.GetEnvironmentVariable("LLM_MODEL");
var envEndpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT");
var envUser = Environment.GetEnvironmentVariable("ERP_USER") ?? "sales_user";

builder.Services.PostConfigure<LlmOptions>(opts =>
{
    if (!string.IsNullOrWhiteSpace(envProvider)) opts.Provider = envProvider;
    if (!string.IsNullOrWhiteSpace(envModel)) opts.Model = envModel;
    if (!string.IsNullOrWhiteSpace(envEndpoint)) opts.Ollama.Endpoint = envEndpoint;
});

// COMPOSITION ROOT
builder.Services.AddSingleton<IUserContext>(new UserContext(envUser));
// Dữ liệu ERP: mỗi nghiệp vụ một cổng đọc. Có ErpApi:BaseUrl thì đọc qua HTTP, không thì dùng ERP giả trong RAM.
builder.Services.Configure<ErpApiOptions>(builder.Configuration.GetSection(ErpApiOptions.SectionName));
var erpUrl = builder.Configuration[$"{ErpApiOptions.SectionName}:{nameof(ErpApiOptions.BaseUrl)}"];
builder.Services.AddSingleton<InMemoryErpDataService>();
// Phiếu mua luôn là ERP giả: API mẫu chưa có chỗ tạo phiếu.
builder.Services.AddSingleton<IPurchaseRequestService>(sp => sp.GetRequiredService<InMemoryErpDataService>());
if (string.IsNullOrWhiteSpace(erpUrl))
{
    builder.Services.AddSingleton<IInventoryReader>(sp => sp.GetRequiredService<InMemoryErpDataService>());
    builder.Services.AddSingleton<IOrderReader>(sp => sp.GetRequiredService<InMemoryErpDataService>());
    builder.Services.AddSingleton<ICustomerReader>(sp => sp.GetRequiredService<InMemoryErpDataService>());
}
else
{
    // Một HttpClient sống lâu, tự thay kết nối để nhận DNS mới.
    var erpHttp = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        BaseAddress = new Uri(erpUrl.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(10),
    };
    builder.Services.AddSingleton(sp => new ErpApiClient(erpHttp, sp.GetRequiredService<IUserContext>(), sp.GetRequiredService<IOptions<ErpApiOptions>>()));
    builder.Services.AddSingleton<IInventoryReader, HttpInventoryReader>();
    builder.Services.AddSingleton<IOrderReader, HttpOrderReader>();
    builder.Services.AddSingleton<ICustomerReader, HttpCustomerReader>();
    Console.WriteLine($"Đọc dữ liệu từ ERP: {erpUrl}. Lưu ý: phiếu đề xuất mua vẫn là dữ liệu giả trong bộ nhớ.");
}
builder.Services.AddSingleton(new BusinessClock(TimeProvider.System));

// Mỗi tool là một thứ cắm; thêm tool mới = 1 class IErpTool + 1 dòng ở đây.
builder.Services.AddSingleton<IErpTool, SearchItemsTool>();
builder.Services.AddSingleton<IErpTool, GetStockTool>();
builder.Services.AddSingleton<IErpTool, ListLowStockTool>();
builder.Services.AddSingleton<IErpTool, ListOrdersTool>();
builder.Services.AddSingleton<IErpTool, GetOrderTool>();
builder.Services.AddSingleton<IErpTool, GetCustomerDebtTool>();
builder.Services.AddSingleton<IErpTool, GetSalesSummaryTool>();
builder.Services.AddSingleton<IErpTool, CreatePurchaseRequestTool>();
builder.Services.AddSingleton<IErpTool, GetPurchaseRequestTool>();
builder.Services.AddSingleton<ToolCatalog>();

// Chốt kiểm soát trước khi tool chạy: mỗi chốt là một IToolGuard, Order nhỏ = chạy trước. Thêm luật mới = 1 class + 1 dòng ở đây.
builder.Services.AddScoped<IToolGuard, PermissionGuard>();
builder.Services.AddSingleton<IToolGuard, GroundingGuard>();
builder.Services.AddSingleton<IToolGuard, ErrorSanitizerGuard>();
builder.Services.AddSingleton<IToolGuard, ErpFailureGuard>();
builder.Services.AddSingleton<IChatClientFactory, ChatClientFactory>();
builder.Services.AddSingleton(sp => sp.GetRequiredService<IChatClientFactory>().CreateClient());

// Middleware cấp agent: mỗi bước là một IAgentStep, Order nhỏ = lớp ngoài.
builder.Services.Configure<AuditOptions>(builder.Configuration.GetSection(AuditOptions.SectionName));
builder.Services.AddSingleton<IAuditSink, FileAuditSink>();
builder.Services.AddSingleton<IAgentStep, AuditStep>();
builder.Services.AddSingleton<IAgentStep, TelemetryStep>();
// Thông tin thêm cho model: mỗi nguồn là một AIContextProvider của MAF.
builder.Services.AddScoped<AIContextProvider, ErpUserContextProvider>();
builder.Services.AddScoped<AgentPipeline>();

// Kho hội thoại: tự lưu sau mỗi lượt, /load để mở lại.
builder.Services.Configure<ConversationOptions>(builder.Configuration.GetSection(ConversationOptions.SectionName));
builder.Services.AddSingleton<IConversationStore, FileConversationStore>();

builder.Services.AddScoped<StructuredOutputGuard>();
builder.Services.AddScoped<IErpReportService, ErpReportService>();
builder.Services.AddScoped<ApprovalGate>();
builder.Services.AddScoped<IErpAgentService, ErpAgentService>();
// Lệnh CLI mới = 1 class ICliCommand + 1 dòng AddScoped<ICliCommand, ...>() ở đây; lệnh có sẵn nằm trong CliCommandHandler.
builder.Services.AddScoped<ICliCommand, LoadConversationCommand>();
builder.Services.AddScoped<ICliCommand, HistoryCommand>();
builder.Services.AddScoped<CliCommandHandler>();

// OpenTelemetry SDK ở composition root: Agent chỉ phát span qua ActivitySource, việc thu và xuất nằm ở đây.
// Exporter console mặc định TẮT vì nó in thẳng vào cửa sổ chat; bật bằng OTEL_CONSOLE=1.
var otlpOn = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT"));
var consoleOn = Environment.GetEnvironmentVariable("OTEL_CONSOLE") == "1";
var tracing = Sdk.CreateTracerProviderBuilder().AddSource(ErpTelemetry.SourceName);
var metrics = Sdk.CreateMeterProviderBuilder().AddMeter(ErpTelemetry.SourceName);
if (otlpOn) { tracing.AddOtlpExporter(); metrics.AddOtlpExporter(); }
if (consoleOn) { tracing.AddConsoleExporter(); metrics.AddConsoleExporter(); }
using var tracerProvider = tracing.Build();
using var meterProvider = metrics.Build();

using var host = builder.Build();

using var scope = host.Services.CreateScope();
var factory = scope.ServiceProvider.GetRequiredService<IChatClientFactory>();
var llmOptions = scope.ServiceProvider.GetRequiredService<IOptions<LlmOptions>>().Value;
var erpOptions = scope.ServiceProvider.GetRequiredService<IOptions<ErpOptions>>().Value;
var userContext = scope.ServiceProvider.GetRequiredService<IUserContext>();
var agentService = scope.ServiceProvider.GetRequiredService<IErpAgentService>();
var commandHandler = scope.ServiceProvider.GetRequiredService<CliCommandHandler>();

Console.WriteLine("===============================================================");
Console.WriteLine($"   {erpOptions.AssistantName} — Microsoft Agent Framework (.NET 10)");
Console.WriteLine($"   Người dùng: {userContext.CurrentUser.Username} ({string.Join(", ", userContext.CurrentUser.Roles.Select(r => r.Name))})");
Console.WriteLine($"   Provider: {llmOptions.Provider} | Model: {llmOptions.Model}");
Console.WriteLine($"   Endpoint: {llmOptions.Ollama.Endpoint}");
Console.WriteLine("===============================================================");
Console.WriteLine("Gõ /help để xem lệnh. Hội thoại tự được lưu, /load để mở lại, /exit để thoát.\n");

Console.Write("Đang kiểm tra kết nối LLM (tối đa 30s nếu model đang nạp)... ");
var (isHealthy, healthMessage) = await factory.CheckHealthAsync();
CliChatLoop.PrintHealth(isHealthy, healthMessage);

var chatLoop = new CliChatLoop(agentService, commandHandler);
while (true)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.Write($"[{userContext.CurrentUser.Username}] Bạn: ");
    Console.ResetColor();

    string? rawInput = Console.ReadLine();
    if (rawInput == null) break;

    using var turnCts = new CancellationTokenSource();
    ConsoleCancelEventHandler cancelHandler = (_, e) =>
    {
        e.Cancel = true;
        turnCts.Cancel();
    };
    Console.CancelKeyPress += cancelHandler;

    try
    {
        if (!await chatLoop.ProcessLineAsync(rawInput, turnCts.Token)) break;
    }
    finally
    {
        Console.CancelKeyPress -= cancelHandler;
    }
}
