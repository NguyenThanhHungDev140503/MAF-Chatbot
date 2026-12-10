<style>
  @page {
    size: A4;
    margin: 20mm;
    @bottom-right {
      content: "Trang " counter(page) " / " counter(pages);
      font-size: 9pt;
      color: #666;
    }
  }
  .page-break {
    page-break-after: always;
    break-after: page;
  }
  .page-footer {
    display: flex;
    justify-content: space-between;
    font-size: 8.5pt;
    color: #888;
    border-top: 1px solid #e0e0e0;
    padding-top: 4px;
    margin-top: 24px;
  }
</style>

# Ngày 3 — Luồng thật của chatbot ERP (tool tự đăng ký, middleware, telemetry, audit, structured output)

> Tài liệu này giải thích **code chatbot thật** của Ngày 3 trong `code/src/`, theo trạng thái ngày 2026-12-08 (commit `57d3928`, 182 test đạt, 2 test đo thật bị bỏ qua mặc định).
> Nối tiếp `tutorial/ngay-02/giai-thich-luong-code-ngay-02.md`: Ngày 2 làm chatbot chạy được, Ngày 3 làm cho nó **thêm tính năng mà không phải sửa code cũ** (nguyên tắc OCP: mở để thêm, đóng để sửa).
> Số dòng ghi dạng `file:dòng`. Nếu code đổi, số dòng có thể lệch; hãy tìm theo tên hàm.
> Đặc tả đầy đủ: `docs/superpowers/specs/2026-12-03-day-03-middleware-otel-structured-output-design.md`. Báo cáo kết quả: `docs/superpowers/plans/2026-12-03-day-03-impl-report.md`.

## Mục lục

1. [Bức tranh tổng thể](#1-bức-tranh-tổng-thể) (Trang 1)
2. [Tool tự đăng ký: `IErpTool` và `ToolCatalog`](#2-tool-tự-đăng-ký-ierptool-và-toolcatalog) (Trang 2)
3. [`AgentPipeline`: nơi bọc model bằng các lớp](#3-agentpipeline-nơi-bọc-model-bằng-các-lớp) (Trang 3)
4. [Telemetry: ba loại span](#4-telemetry-ba-loại-span) (Trang 4)
5. [Audit: ghi sổ từng lần gọi agent](#5-audit-ghi-sổ-từng-lần-gọi-agent) (Trang 5)
6. [Rào chắn trước khi tool chạy](#6-rào-chắn-trước-khi-tool-chạy) (Trang 6)
7. [Structured output: báo cáo "tồn dưới ngưỡng"](#7-structured-output-báo-cáo-tồn-dưới-ngưỡng) (Trang 7)
8. [Kết quả đo, quyết định đã chốt và hạn chế](#8-kết-quả-đo-quyết-định-đã-chốt-và-hạn-chế) (Trang 8)
9. [Bảng tổng hợp Source Mapping](#9-bảng-tổng-hợp-source-mapping) (Trang 9)

---

## 1. Bức tranh tổng thể

### Vấn đề là gì?

Cuối Ngày 2, mọi thứ nằm dồn trong vài file lớn: danh sách tool nằm trong `ErpTools.cs`, luật duyệt nằm trong `ErpAgentService`. Muốn thêm một tool, một bước ghi sổ hay một loại theo dõi, bạn phải **mở file cũ ra sửa**. Sửa file cũ là chỗ dễ làm hỏng thứ đang chạy.

Ngày 3 đổi cách làm: mỗi thứ là một "ổ cắm" riêng. Thêm tính năng = viết một file mới + một dòng đăng ký ở `Program.cs`.

**Analogy:** Ngày 2 giống một cái bếp mà muốn thêm máy xay phải đục tường. Ngày 3 giống bếp đã đi sẵn dây điện có ổ cắm: máy mới chỉ cần cắm vào.

### CallGraph: một câu hỏi đi qua những lớp nào

```mermaid
graph TD
    CLI["CLI: CliChatLoop"] --> Svc["ErpAgentService.RunStreamingAsync"]
    Svc --> Audit["AuditStep (Order 100, ngoài cùng)"]
    Audit --> Tele["TelemetryStep (Order 200): span invoke_agent"]
    Tele --> Agent["ChatClientAgent"]
    Agent --> FICC["FunctionInvokingChatClient: vòng lặp gọi tool"]
    FICC --> OTel["OpenTelemetryChatClient: span chat"]
    OTel --> LLM["Ollama llama3.2:3b"]
    FICC --> Inv["ToolGuardChain: PermissionGuard, GroundingGuard, ErrorSanitizerGuard"]
    Inv --> Tool["IErpTool.Function: span execute_tool"]
    Tool --> Erp["IErpDataService (dữ liệu ERP)"]
    Rep["ErpReportService"] --> Erp
    Rep --> Guard["StructuredOutputGuard"]
    Guard --> Agent
```

### Hai đường vào

- **Chat tự do** ("Tồn kho SP-001?"): đi `ErpAgentService` → pipeline → model tự chọn tool.
- **Báo cáo có khuôn** ("tồn dưới 10"): đi `ErpReportService` → code gọi ERP trước → model chỉ trình bày → validator kiểm lại.

### Sơ đồ lắp ráp: tool được cắm vào AIAgent thế nào

Sơ đồ phía trên chỉ cho thấy **đường đi của một câu hỏi lúc chạy**. Sơ đồ dưới đây cho thấy **cách tool được cắm vào agent lúc khởi động**: đây mới là chỗ tháo lắp.

```mermaid
graph LR
    subgraph Cam["Program.cs: nơi cắm, mỗi tool một dòng"]
        R1["AddSingleton IErpTool GetStockTool"]
        R2["AddSingleton IErpTool ListLowStockTool"]
        R3["... mỗi tool một dòng"]
    end
    R1 --> DI["DI gom mọi IErpTool đã đăng ký"]
    R2 --> DI
    R3 --> DI
    DI --> Cat["ToolCatalog: giữ danh sách tool"]
    Cat -->|"catalog.Tools: danh sách đưa cho model"| Pipe["AgentPipeline.Build: AsAIAgent với tools"]
    Pipe --> Agent["AIAgent: chỉ biết các tool đã cắm"]
    Cat -->|"quyền, luật duyệt, tham số mã"| Rules["các IToolGuard và ApprovalGate"]
```

| Việc | Làm gì | Có phải sửa `AgentPipeline`, `ErpAgentService`, các `IToolGuard`? |
|---|---|---|
| **Lắp** tool mới | Viết 1 class `: IErpTool` + thêm 1 dòng `AddSingleton<IErpTool, ...>()` | Không |
| **Tháo** tool | Xóa (hoặc comment) dòng đăng ký đó | Không |
| Sau khi tháo | Model không còn thấy tool; nếu vẫn đòi gọi tên cũ, hệ thống từ chối vì tool chưa đăng ký quyền | Không |

**Lưu ý:** danh sách tool được đọc **một lần lúc khởi động** (`ErpAgentService` gọi `Build()` trong hàm khởi tạo). Tháo lắp xảy ra khi bạn sửa dòng đăng ký rồi chạy lại chương trình, **không** thay đổi được giữa lúc đang chat. Hiện cả 5 tool đều đưa cho mọi vai trò; phân quyền xảy ra lúc tool chạy (mục 6), không phải lúc lắp.

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 1</span></div>
<div class="page-break"></div>

---

## 2. Tool tự đăng ký: `IErpTool` và `ToolCatalog`

### Vấn đề là gì?

Mỗi tool cần 4 thứ đi cùng nhau: **hàm** để chạy, **quyền** cần có, **luật duyệt** (nếu là tool ghi), và **tham số nào là mã định danh**. Ngày 2 rải 4 thứ này ở nhiều nơi. Giờ mỗi tool tự khai báo cả bốn trong **một class**.

**Analogy:** mỗi món trong thực đơn có thẻ ghi sẵn: tên món, ai được gọi, món nào phải hỏi quản lý, món nào cần ghi số bàn. Thêm món mới = thêm một thẻ, không viết lại thực đơn.

### Hợp đồng của một tool

```csharp
// code/src/ErpChatbot.Agent/Tools/IErpTool.cs:5-14
public interface IErpTool
{
    AIFunction Function { get; }
    string Permission { get; }
    Func<ApprovalContext, ApprovalDecision>? Approval { get; }

    // Tên các tham số là mã định danh (SP-001, KH-001...): ...
    IReadOnlyList<string> GroundedArguments => [];
}
```

`GroundedArguments` có giá trị mặc định (rỗng), nên tool cũ không phải sửa khi thêm quy tắc mới. Đây chính là OCP trong thực tế.

### Một tool cụ thể

```csharp
// code/src/ErpChatbot.Agent/Tools/GetStockTool.cs:8-21
public sealed class GetStockTool(IErpDataService erp) : IErpTool
{
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra số lượng tồn kho hiện tại và vị trí kho của một mã sản phẩm trong ERP.")]
        async ([Description("Mã sản phẩm, dạng SP-xxx (ví dụ: SP-001)")] string productCode, CancellationToken ct) =>
            await erp.GetStockAsync(productCode, ct),
        name: "get_stock");

    public string Permission => ErpPermissions.InventoryRead;
    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
    public IReadOnlyList<string> GroundedArguments => ["productCode"];
}
```

### `ToolCatalog`: gom các tool lại

```csharp
// code/src/ErpChatbot.Agent/Tools/ToolCatalog.cs:10-25
public ToolCatalog(IEnumerable<IErpTool> tools)
{
    var list = new List<AITool>();
    foreach (var tool in tools)
    {
        var name = tool.Function.Name;
        if (!_byName.TryAdd(name, tool))
            throw new ArgumentException($"Tên tool bị trùng ...");

        list.Add(tool.Approval is null ? tool.Function : new ApprovalRequiredAIFunction(tool.Function));
    }
    Tools = list;
}
```

- DI (hệ thống tự đưa đồ vào) cấp **tất cả** `IErpTool` đã đăng ký cho `ToolCatalog`.
- Tool có luật `Approval` thì được bọc `ApprovalRequiredAIFunction`: framework sẽ dừng lại hỏi duyệt trước khi chạy.
- Trùng tên tool thì lỗi ngay lúc khởi động, không đợi đến lúc chạy.
- Chỉ **một** hàm tra cứu: `Find(name)` (`ToolCatalog.cs:30-31`) trả về `IErpTool`; lớp nào cần quyền, luật duyệt hay tham số mã thì tự đọc thuộc tính từ tool đó. Thêm thuộc tính mới vào `IErpTool` không phải sửa catalog.

### Đăng ký

```csharp
// code/src/ErpChatbot.Cli/Program.cs:54-60
// Mỗi tool là một thứ cắm; thêm tool mới = 1 class IErpTool + 1 dòng ở đây.
builder.Services.AddSingleton<IErpTool, GetStockTool>();
builder.Services.AddSingleton<IErpTool, ListLowStockTool>();
builder.Services.AddSingleton<IErpTool, GetOrderStatusTool>();
builder.Services.AddSingleton<IErpTool, GetCustomerDebtTool>();
builder.Services.AddSingleton<IErpTool, CreatePurchaseRequestTool>();
builder.Services.AddSingleton<ToolCatalog>();
```

| Thêm tool mới | Phải sửa code cũ không? |
|---|---|
| Viết `GetSupplierTool : IErpTool` | Không |
| Thêm 1 dòng `AddSingleton<IErpTool, GetSupplierTool>()` | Chỉ dòng đăng ký này |
| `ErpAgentService`, `AgentPipeline`, các `IToolGuard` | Không đổi |

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 2</span></div>
<div class="page-break"></div>

---

## 3. `AgentPipeline`: nơi bọc model bằng các lớp

### Vấn đề là gì?

Model (Ollama) chỉ biết nhận chữ và trả chữ. Để nó dùng được tool, bị kiểm quyền, bị theo dõi, bị ghi sổ, ta phải **bọc** nó bằng nhiều lớp. `AgentPipeline` là nơi lắp các lớp đó, mỗi lần gọi `Build()` ra một agent hoàn chỉnh.

**Analogy:** giống đóng gói quà: hộp trong, giấy gói, nơ, thiệp. Thứ tự lắp quan trọng, nhưng ai đóng cũng theo cùng một quy trình.

### Hai tầng bọc

```csharp
// code/src/ErpChatbot.Agent/Services/AgentPipeline.cs:25-50
var clientWithFunctions = new ChatClientBuilder(baseClient)
    .UseFunctionInvocation(configure: f =>
    {
        f.MaximumIterationsPerRequest = 5;          // Chặn vòng lặp vô hạn
        f.MaximumConsecutiveErrorsPerRequest = 2;   // Ngắt nếu lỗi 2 lần liên tiếp
        f.IncludeDetailedErrors = false;            // Không lộ SQL/stack trace cho LLM
        f.AllowConcurrentInvocation = false;        // Thực thi tuần tự
        f.FunctionInvoker = invoker;                // chuỗi IToolGuard (mục 6): quyền, kiểm mã, làm sạch lỗi
    })
    .UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)
    .Build();

var builder = clientWithFunctions.AsAIAgent(
    instructions: options.Value.Instructions,
    name: options.Value.AssistantName,
    tools: catalog.Tools).AsBuilder();

foreach (var step in steps.OrderBy(s => s.Order))
{
    builder = step.Apply(builder);
}
return builder.Build();
```

- **Tầng client** (bọc model): vòng lặp gọi tool + theo dõi từng lần gọi model.
- **Tầng agent** (bọc cả lượt hỏi): các `IAgentStep`, **tự động xếp theo `Order`** (nhỏ = ngoài cùng).

```csharp
// code/src/ErpChatbot.Agent/Pipeline/IAgentStep.cs:5-10
// Order nhỏ hơn = nằm ngoài cùng (AgentPipeline áp theo thứ tự tăng dần).
public interface IAgentStep
{
    int Order { get; }
    AIAgentBuilder Apply(AIAgentBuilder builder);
}
```

```mermaid
flowchart TD
    A["Gọi Build()"] --> B["Tạo invoker RBAC"]
    B --> C["Bọc client: FunctionInvocation, rồi OpenTelemetry (trong)"]
    C --> D["Tạo agent từ client + 5 tool"]
    D --> E{"Còn IAgentStep?"}
    E -->|Còn| F["Áp step nhỏ Order nhất, bọc ra ngoài"]
    F --> E
    E -->|Hết| G["Trả agent hoàn chỉnh"]
```

### Thêm một lớp mới

Viết class `: IAgentStep` + một dòng `AddSingleton<IAgentStep, ...>()`. `AgentPipeline` **không phải sửa**. Hiện có hai step:

| Step | Order | Vai trò |
|---|---|---|
| `AuditStep` | 100 (ngoài) | Ghi sổ mỗi lần gọi agent |
| `TelemetryStep` | 200 (trong) | Span `invoke_agent` |

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 3</span></div>
<div class="page-break"></div>

---

## 4. Telemetry: ba loại span

### Vấn đề là gì?

Khi chatbot chậm hoặc trả lời sai, ta cần biết **thời gian mất ở đâu**: ở model, hay ở tool? Telemetry (theo dõi hoạt động) ghi lại từng đoạn việc dưới dạng **span**: một dòng "việc này bắt đầu lúc nào, kéo dài bao lâu".

**Analogy:** quán có hai camera: một ở cửa (khách vào, khách ra) và một trong bếp (từng món nấu bao lâu). Chỉ có camera cửa thì không biết món nào chậm.

### Ví dụ: "Tồn kho SP-001?"

```
invoke_agent        ← cả lượt hỏi (TelemetryStep)
 ├─ chat            ← lần 1: model quyết định gọi get_stock
 ├─ execute_tool    ← get_stock chạy
 └─ chat            ← lần 2: model viết câu trả lời
```

### Vì sao OpenTelemetry nằm TRONG lớp gọi tool

```csharp
// code/src/ErpChatbot.Agent/Services/AgentPipeline.cs:34-36
// OTel phải nằm TRONG lớp gọi hàm (Microsoft: FunctionInvocation ngoài, OpenTelemetry trong),
// nếu không chỉ có 1 span chat cho cả vòng tool và không có span execute_tool.
.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)
```

Thiết kế ban đầu đặt OTel ở ngoài cùng và **sai**: chỉ ra một span `chat` cho cả vòng. Mình đo thật mới phát hiện, rồi sửa lại. Test `TelemetryTests` đếm span theo `DisplayName` để khóa lại hành vi này.

### Span cấp agent

```csharp
// code/src/ErpChatbot.Agent/Pipeline/TelemetryStep.cs:6-12
public sealed class TelemetryStep : IAgentStep
{
    public int Order => 200;
    public AIAgentBuilder Apply(AIAgentBuilder builder) =>
        builder.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false);
}
```

### Ai thu và gửi đi?

`Agent` chỉ **phát** span qua một `ActivitySource` tên `ErpChatbot`. Việc thu gom và xuất nằm ở `Program.cs` (nơi lắp ráp):

```csharp
// code/src/ErpChatbot.Cli/Program.cs:78-85
var otlpOn = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT"));
var consoleOn = Environment.GetEnvironmentVariable("OTEL_CONSOLE") == "1";
var tracing = Sdk.CreateTracerProviderBuilder().AddSource(ErpTelemetry.SourceName);
var metrics = Sdk.CreateMeterProviderBuilder().AddMeter(ErpTelemetry.SourceName);
if (otlpOn) { tracing.AddOtlpExporter(); metrics.AddOtlpExporter(); }
if (consoleOn) { tracing.AddConsoleExporter(); metrics.AddConsoleExporter(); }
```

| Biến môi trường | Kết quả |
|---|---|
| (không đặt gì) | Span có phát nhưng không ai thu (không in, không gửi) |
| `OTEL_CONSOLE=1` | In span ra màn hình (sẽ chen vào cửa sổ chat, nên mặc định tắt) |
| `OTEL_EXPORTER_OTLP_ENDPOINT=...` | Gửi tới nơi thu (collector) |

`EnableSensitiveData = false` giữ **nội dung câu hỏi và dữ liệu** ra khỏi span. Lỗi tool cũng được làm sạch (mục 6) vì OTel ghi thông điệp lỗi vào span.

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 4</span></div>
<div class="page-break"></div>

---

## 5. Audit: ghi sổ từng lần gọi agent

### Vấn đề là gì?

Cần một cuốn sổ trả lời: **ai** hỏi, **lúc nào**, **mất bao lâu**, **thành công hay lỗi**. Khó ở chỗ chatbot trả lời dạng **luồng** (chữ chảy ra dần). Nếu sổ chặn luồng để đợi ghi, khách thấy chậm. Nếu chỉ ghi lúc bắt đầu thì không biết kết quả.

**Analogy:** bảo vệ tòa nhà ghi sổ khách ra vào: không cản khách đi, nhưng khi khách ra khỏi cửa thì gạch giờ ra và ghi "xong hay có sự cố".

### Bước ghi sổ

```csharp
// code/src/ErpChatbot.Agent/Pipeline/AuditStep.cs:48-70 (rút gọn)
private async IAsyncEnumerable<AgentResponseUpdate> RunStreamingAsync(...)
{
    var sw = Stopwatch.StartNew();
    var success = false;
    try
    {
        await foreach (var update in inner.RunStreamingAsync(msgs, session, opts, ct))
        {
            yield return update;       // trả từng mẩu ngay khi tới
        }
        success = true;
    }
    finally
    {
        Record("stream", sw.ElapsedMilliseconds, success, msgs);   // ghi sổ khi stream kết thúc/bị hủy/lỗi
    }
}
```

- `yield return update` đẩy chữ cho khách **ngay lập tức**; không buffer cả câu.
- `finally` bảo đảm **luôn ghi sổ**, kể cả khi bấm Ctrl+C hoặc lỗi giữa chừng.
- Có hai nhánh riêng cho chế độ thường (`RunAsync`, dòng 25-45) và luồng (dòng 48-70) vì hai kiểu này khác nhau.

### Lỗi ghi sổ không được làm hỏng chat

```csharp
// code/src/ErpChatbot.Agent/Pipeline/AuditStep.cs:87-91
// shortcut: lỗi ghi audit bị nuốt, chưa có cảnh báo cho người vận hành; ...
catch (Exception ex)
{
    logger?.LogWarning(ex, "Không ghi được audit cho lượt '{Operation}'.", operation);
}
```

### Sổ là file JSON từng dòng

```csharp
// code/src/ErpChatbot.Infrastructure/Services/FileAuditSink.cs:18-30 (rút gọn)
public void Record(AuditEntry entry)
{
    var line = JsonSerializer.Serialize(entry, JsonOptions) + "\n";
    lock (_gate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        stream.Write(Encoding.UTF8.GetBytes(line));
    }
}
```

Ví dụ một dòng trong `logs/audit.jsonl` (cấu hình `Audit.FilePath`, đường dẫn tính từ thư mục bạn đang chạy chương trình):

```json
{"at":"2026-12-04T13:21:05+00:00","user":"sales_user","operation":"stream","durationMs":4120,"success":true,"prompt":null}
```

| Trường | Ý nghĩa |
|---|---|
| `user` | Tài khoản đang dùng |
| `operation` | `run` hoặc `stream` |
| `durationMs` / `success` | Mất bao lâu, có lỗi không |
| `prompt` | Luôn `null` trừ khi bật `Audit.IncludePrompt` (để không lưu nội dung nhạy cảm) |

**Lưu ý đã biết:** sổ tính theo **lần gọi agent**. Một lượt cần duyệt tool gồm hai lần gọi (hỏi, rồi sau khi bạn bấm y), nên ra **2 dòng**.

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 5</span></div>
<div class="page-break"></div>

---

## 6. Rào chắn trước khi tool chạy

### Vấn đề là gì?

Model nhỏ có thể gọi tool **sai**: gọi khi không cần, hoặc tự bịa mã. Ngày 3 chia việc kiểm soát thành **ba chốt**, mỗi chốt một class (nguyên tắc SRP: mỗi class một lý do để đổi), chạy ngay **trước** mỗi lần tool chạy:

| Chốt | Order | Việc duy nhất |
|---|---|---|
| `PermissionGuard` | 100 | Người dùng có quyền dùng tool này không? |
| `GroundingGuard` | 200 | Mã model đưa có thật sự do khách nói không? |
| `ErrorSanitizerGuard` | 300 | Tool hỏng thì không để lộ chi tiết |

**Analogy:** ba chốt ở cổng, mỗi chốt một việc: chốt 1 xem thẻ ra vào, chốt 2 lật lại đơn của khách xem có ghi mã này không, chốt 3 đứng sát cửa kho, nếu kho cháy thì chỉ báo "kho gặp sự cố", không đọc nguyên báo cáo kỹ thuật cho cả hành lang nghe.

### Khuôn chung và bộ nối

```csharp
// code/src/ErpChatbot.Agent/Security/IToolGuard.cs
public interface IToolGuard
{
    int Order { get; }   // nhỏ = chạy trước (ngoài cùng)
    ValueTask<object?> InvokeAsync(FunctionInvocationContext ctx, Func<ValueTask<object?>> next, CancellationToken ct);
}
```

Chốt có hai lựa chọn: **trả kết quả ngay** (không gọi `next`, tool không chạy) hoặc **gọi `next()`** để đi tiếp.

Framework chỉ cho gắn **một** hàm vào `FunctionInvoker` (`AgentPipeline.cs:32`), nên `ToolGuardChain` ghép các chốt thành một hàm:

```csharp
// code/src/ErpChatbot.Agent/Security/ToolGuardChain.cs:9-27
var ordered = guards.OrderBy(g => g.Order).ToArray();

// Fail-Secure: quên đăng ký PermissionGuard sẽ làm mọi tool chạy không cần quyền, nên báo lỗi ngay lúc lắp.
if (!ordered.Any(g => g is PermissionGuard))
    throw new InvalidOperationException("Thiếu PermissionGuard trong chuỗi chốt kiểm soát tool.");

return (ctx, ct) =>
{
    ValueTask<object?> Run(int i) => i < ordered.Length
        ? ordered[i].InvokeAsync(ctx, () => Run(i + 1), ct)   // chốt thứ i, "next" là chốt kế tiếp
        : ctx.Function.InvokeAsync(ctx.Arguments, ct);        // hết chốt thì tool thật chạy
    return Run(0);
};
```

```csharp
// code/src/ErpChatbot.Cli/Program.cs (đăng ký)
builder.Services.AddScoped<IToolGuard, PermissionGuard>();
builder.Services.AddSingleton<IToolGuard, GroundingGuard>();
builder.Services.AddSingleton<IToolGuard, ErrorSanitizerGuard>();
```

**Thêm luật mới** (giới hạn số lần gọi, chặn giờ cao điểm...) = viết một class `: IToolGuard` + một dòng đăng ký; ba chốt cũ và `AgentPipeline` không đổi. Test `Chain_NewGuardThatStops_PreventsToolWithoutTouchingOthers` chứng minh điều này.

```mermaid
flowchart TD
    Start(["Model đòi gọi tool"]) --> P{"PermissionGuard: có quyền?"}
    P -->|Không| D1["Trả ToolSecurityError PermissionDenied"]
    P -->|Có| G{"GroundingGuard: mỗi mã có trong lời khách hoặc kết quả tool trước?"}
    G -->|Không| D2["Trả ToolSecurityError ArgumentNotInRequest"]
    G -->|Có| S["ErrorSanitizerGuard bọc lúc tool chạy"]
    S --> Run["Tool thật chạy"]
    Run --> E{"Tool ném lỗi?"}
    E -->|Hủy Ctrl+C| C["Để OperationCanceledException đi thẳng lên"]
    E -->|Lỗi khác| X["Ghi lỗi gốc vào log, ném câu chung"]
    E -->|Không| Ok(["Trả kết quả"])
```

### Chốt 1: quyền

```csharp
// code/src/ErpChatbot.Agent/Security/PermissionGuard.cs:16-29
// Fail-Secure: Từ chối mặc định nếu tool chưa đăng ký quyền hạn trong hệ thống
var requiredPermission = catalog.Find(toolName)?.Permission;
if (requiredPermission is null)
    return ValueTask.FromResult<object?>(new ToolSecurityError("PermissionDenied", "Tool '...' chưa được đăng ký quyền hạn ..."));

if (!userContext.HasPermission(requiredPermission))
    return ValueTask.FromResult<object?>(new ToolSecurityError("PermissionDenied", "Người dùng '...' không có quyền '...' ..."));

return next();
```

Thiếu quyền thì **các chốt sau không bao giờ chạy** (test `Chain_DeniedByPermission_NeverReachesLaterGuards`).

### Chốt 2: kiểm mã (chống model tự bịa)

```csharp
// code/src/ErpChatbot.Agent/Security/GroundingGuard.cs:14-25
foreach (var argName in catalog.Find(ctx.Function.Name)?.GroundedArguments ?? [])
{
    var value = ctx.Arguments.TryGetValue(argName, out var raw) ? raw?.ToString()?.Trim() : null;
    if (string.IsNullOrEmpty(value) || !AppearsInConversation(value, ctx.Messages))
        return ValueTask.FromResult<object?>(new ToolSecurityError("ArgumentNotInRequest",
            $"Giá trị '{value}' của tham số '{argName}' không có trong câu hỏi của người dùng. Không tự đoán: ..."));
}
return next();
```

```csharp
// code/src/ErpChatbot.Agent/Security/GroundingGuard.cs:28-32
private static bool AppearsInConversation(string value, IList<ChatMessage> messages) =>
    messages.Any(m =>
        (m.Role == ChatRole.User && m.Text.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
        m.Contents.OfType<FunctionResultContent>().Any(r =>
            r.Result?.ToString()?.Contains(value, StringComparison.OrdinalIgnoreCase) == true));
```

**Ví dụ:**

| Khách gõ | Model đòi | Kết quả |
|---|---|---|
| "Chào bạn" (hay "Hello", hay chào bằng tiếng khác) | `get_stock(productCode: "SP-001")` | Chặn: SP-001 không có trong lời khách |
| "Tồn kho SP-001?" | `get_stock("SP-001")` | Chạy |
| "Đơn DH-1001 gồm gì?" → tool trả "mua SP-004" | `get_stock("SP-004")` | Chạy: mã có trong kết quả tool trước |
| Lời của chính model nhắc SP-001 | `get_stock("SP-001")` | Chặn: lời model không phải bằng chứng |

Cách này **không phụ thuộc ngôn ngữ**: không cần danh sách từ chào. Giới hạn đã biết: khách gõ "SP001" (thiếu dấu gạch) sẽ bị hỏi lại, và tool không có tham số mã (như `list_low_stock`) thì chốt này không bắt được.

### Chốt 3: làm sạch lỗi (quyết định đã chốt: giữ)

```csharp
// code/src/ErpChatbot.Agent/Security/ErrorSanitizerGuard.cs:14-28
try
{
    return await next();
}
// Hủy (Ctrl+C) không phải lỗi tool: để OperationCanceledException đi thẳng lên ...
catch (Exception ex) when (ex is not OperationCanceledException)
{
    logger?.LogError(ex, "Tool {Tool} lỗi khi thực thi", ctx.Function.Name);
    throw new InvalidOperationException(ToolFailedMessage);   // "Tool gặp lỗi khi thực thi."
}
```

**Luồng:** `get_stock` lỗi database với thông điệp `SELECT * FROM Items WHERE Code='X'`. Ngày 2 ném lại nguyên văn; lớp OpenTelemetry sẽ ghi thông điệp vào span và gửi ra ngoài. Giờ lỗi gốc chỉ nằm trong **log nội bộ**, bên ngoài chỉ thấy câu chung. Chốt này có `Order` lớn nhất nên đứng **sát tool nhất**: nó chỉ bắt lỗi của tool, không bắt kết quả từ chối của hai chốt kia.

### Duyệt tool ghi (nhắc lại từ Ngày 2, nay do tool tự khai báo)

```csharp
// code/src/ErpChatbot.Agent/Tools/PurchaseRequestApproval.cs:13-19
long cumulative = (long)ctx.TurnQuantity + qty;
if (cumulative > ctx.Threshold)
    return new ApprovalDecision.Ask($"Yêu cầu phê duyệt thực thi '{ctx.ToolName}' (Số lượng: {qty}, cộng dồn lượt: {cumulative})");
return new ApprovalDecision.Auto();
```

`ApprovalGate` (`Services/ApprovalGate.cs`) kiểm quyền, hỏi tool "quyết định gì?" rồi xử lý `Auto`/`Ask`/`Deny`; nó **không biết** luật riêng của từng tool. `ErpAgentService` chỉ đọc luồng trả lời và chuyển yêu cầu duyệt cho `ApprovalGate`.

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 6</span></div>
<div class="page-break"></div>

---

## 7. Structured output: báo cáo "tồn dưới ngưỡng"

### Vấn đề là gì?

Có chỗ cần model trả về **dữ liệu đúng khuôn** (danh sách mã + số lượng), không phải văn xuôi. Đo thật với `llama3.2:3b` cho thấy: ép khuôn thì đúng hình dạng (8/8) nhưng **nội dung sai** (0/8). Cụ thể, hỏi "dưới 10" thì model luôn nhét thêm SP-001 (tồn 124).

**Analogy:** nhờ người phiên dịch đọc bảng giá. Đưa bảng giá tận tay thì họ đọc đúng; bắt họ tự nhớ thì họ đọc nhầm.

### Cách làm: code lấy số liệu, model chỉ trình bày, validator chấm

```csharp
// code/src/ErpChatbot.Agent/Services/ErpReportService.cs:28-42
// Code gọi ERP trước (chức năng này luôn cần đúng một nguồn dữ liệu, không cần model chọn tool),
// đưa số liệu vào câu hỏi để model chỉ việc trình bày; validator vẫn so lại với ERP.
var lowStock = (await erp.ListLowStockAsync(threshold, ct)).ToList();
var expected = lowStock.ToDictionary(s => s.ProductCode, s => s.Quantity);

var data = lowStock.Count == 0
    ? "(không có mặt hàng nào)"
    : string.Join("\n", lowStock.Select(s => $"- {s.ProductCode}: {s.Quantity}"));

return await guard.RunAsync<LowStockReport>(
    pipeline.Build(),
    $"Số liệu ERP, các mặt hàng có tồn kho dưới {threshold}:\n{data}\nLập báo cáo JSON, chép đúng mã và số lượng ở trên, không thêm bớt.",
    report => Validate(report, expected),
    ct);
```

Trước khi vào đây, dòng 18-26 chặn ngưỡng `<= 0` và người không có quyền `InventoryRead`, **không gọi model**.

### `StructuredOutputGuard`: gọi, kiểm, (tùy chọn) thử lại

```csharp
// code/src/ErpChatbot.Agent/Services/StructuredOutputGuard.cs:17-38
var session = await agent.CreateSessionAsync(ct);
var maxAttempts = llm.Value.StructuredOutputRetries + 1;
...
for (int attempt = 1; attempt <= maxAttempts; attempt++)
{
    if (attempt > 1)
        message = $"Kết quả trước không hợp lệ: {error}. Trả lại đúng JSON theo khuôn đã cho.";

    (T? value, error) = await TryOnceAsync(agent, session, message, validator, ct);
    if (error is null && value is not null)
        return new StructuredResult<T>(value, null, attempt);
}
return new StructuredResult<T>(default, error, maxAttempts);
```

- `agent.RunAsync<T>` (dòng 50) ép model trả JSON theo schema của `LowStockReport`.
- Mỗi lần gọi dùng **session riêng**; lỗi trả về dạng kết quả (`StructuredResult.Error`), **không ném** ra ngoài.
- Số lần thử lại cấu hình ở `appsettings.json` → `Llm.StructuredOutputRetries`, **mặc định 0** (tắt), vì model 3B được báo lỗi vẫn lặp lại đúng sai lầm. Với model mạnh hơn, đổi thành 1 hoặc 2.
- Lỗi khác không phải JSON: chi tiết chỉ vào log, bên ngoài nhận câu chung "Phản hồi không phải JSON hợp lệ." (dòng 58-64).

### Validator: ERP là nguồn sự thật

```csharp
// code/src/ErpChatbot.Agent/Services/ErpReportService.cs:44-... (các luật chính)
// mã đúng dạng SP-xxx  ·  không lặp mã  ·  mã phải nằm trong danh sách ERP
// số lượng phải đúng bằng ERP  ·  không được thiếu mã nào
```

| Model trả | Kết quả |
|---|---|
| Đúng 2 mã, đúng số lượng | Thành công |
| Thêm SP-001 (tồn 124) | Lỗi: không nằm trong danh sách tồn thấp |
| SP-002 ghi 5 thay vì 8 | Lỗi: ghi tồn 5 nhưng ERP là 8 |
| Lặp một mã | Lỗi: mã bị lặp |
| Danh sách rỗng khi ERP rỗng | Hợp lệ |

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 7</span></div>
<div class="page-break"></div>

---

## 8. Kết quả đo, quyết định đã chốt và hạn chế

### Số đo thật với `llama3.2:3b`

| Phép đo | Trước | Sau | Cách chữa |
|---|---|---|---|
| Báo cáo "tồn dưới 10" thành công (`ReportLiveTests`) | 0/5 | **5/5** | Code gọi ERP trước, model chỉ trình bày |
| Chọn đúng tool trên 10 câu x 3 lần (`ToolSelectionLiveTests`) | 27/30 (lời chào gọi `get_stock` 3/3) | **30/30** | Chặn tool khi mã không có trong lời khách |

Hai test đo thật mặc định **bị bỏ qua**; chạy bằng `ERP_LIVE=1` (kèm `ERP_LIVE_RUNS=3`). Đây là phép **đo**, không phải kiểm tra đúng/sai.

### Điều cần đọc kỹ khi nhìn "30/30"

- Với lời chào, model **vẫn đòi** gọi `get_stock`; điều thay đổi là **code chặn** nên tool không chạy và model trả lời bình thường. Phép đo giờ chỉ đếm tool thật sự chạy.
- Câu hỏi công nợ của `sales_user` bị RBAC từ chối: vẫn tính là model chọn đúng tool.
- Mẫu đo nhỏ: 10 câu tự viết, đều có mã rõ ràng. Câu mơ hồ hoặc viết tắt chưa đo.

### Quyết định đã chốt

| Quyết định | Lý do |
|---|---|
| Thử lại structured output giữ lại nhưng **tắt** (config) | Model 3B không tự sửa được; model mạnh hơn có thể |
| Dùng schema (`ForJsonSchema`) + validator trong code | Schema ép hình dạng, validator ép nội dung |
| Tool và middleware đăng ký qua DI | OCP: thêm không sửa |
| Giữ cách **làm sạch lỗi tool** (3 test Ngày 2 đã đổi) | Không để lộ SQL qua log/telemetry |
| Audit không được làm hỏng streaming | Ghi ở `finally`, lỗi ghi sổ bị nuốt |
| Nâng Microsoft.Agents.AI 1.25 → 1.28; không dùng API thử nghiệm | Giữ ổn định |

### Hạn chế đã biết (chưa làm)

- Audit tính theo lần gọi agent: lượt có duyệt tool ghi 2 dòng. Muốn 1 dòng mỗi lượt cần mã tương quan.
- Model 3B đôi khi in `{"name":"get_stock",...}` thành **chữ** trong câu trả lời (ví dụ khi khách nói "Cảm ơn nhé"). Tool không chạy, nhưng khách thấy chữ lạ. Model lớn hơn ít bị.
- Kiểm mã chưa phủ tool không có tham số mã; chưa chuẩn hóa "SP001".
- Agent báo cáo vẫn mang đủ 5 tool (kể cả tool ghi) trong catalog.
- Ctrl+C ở dòng chờ nhập chưa đóng gọn bộ gửi OpenTelemetry.
- `AuditStep` giữ `IUserContext`: cần xem lại khi lên web (lúc `IUserContext` thành theo từng request).

### Cách tự kiểm tra

```bash
# build + toàn bộ test (182 pass, 2 skip)
dotnet test code/ErpChatbot.sln -nodeReuse:false > /tmp/test.log 2>&1; tail -3 /tmp/test.log

# đo thật với Ollama (cần mạng tới Ollama)
ERP_LIVE=1 ERP_LIVE_RUNS=3 dotnet test code/ErpChatbot.sln --no-build \
  --filter FullyQualifiedName~ToolSelectionLiveTests --logger "console;verbosity=detailed"

# xem sổ audit sau khi chat vài câu (đường dẫn tính từ thư mục đang chạy)
cat logs/audit.jsonl

# xem span trên màn hình (chen vào cửa sổ chat)
OTEL_CONSOLE=1 dotnet run --project code/src/ErpChatbot.Cli
```

> Mẹo: đừng pipe thẳng `dotnet build | grep` — MSBuild giữ tiến trình nền nên lệnh có thể treo; hãy ghi ra file với `-nodeReuse:false`.

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 8</span></div>
<div class="page-break"></div>

---

## 9. Bảng tổng hợp Source Mapping

| File | Layer | Vai trò |
|---|---|---|
| `Agent/Tools/IErpTool.cs` | Agent | Hợp đồng tool: hàm, quyền, luật duyệt, tham số mã |
| `Agent/Tools/ToolCatalog.cs` | Agent | Gom tool, tra quyền/duyệt/mã theo tên |
| `Agent/Tools/{GetStock,ListLowStock,GetOrderStatus,GetCustomerDebt,CreatePurchaseRequest}Tool.cs` | Agent | 5 tool nghiệp vụ |
| `Agent/Tools/ApprovalDecision.cs`, `PurchaseRequestApproval.cs` | Agent | Kiểu quyết định duyệt, luật duyệt số lượng |
| `Agent/Services/AgentPipeline.cs` | Agent | Lắp client + agent + các step |
| `Agent/Pipeline/IAgentStep.cs` | Agent | Hợp đồng một lớp bọc cấp agent |
| `Agent/Pipeline/AuditStep.cs` | Agent | Ghi sổ mỗi lần gọi agent (streaming-safe) |
| `Agent/Pipeline/TelemetryStep.cs` | Agent | Span `invoke_agent` |
| `Agent/Security/IToolGuard.cs`, `ToolGuardChain.cs` | Agent | Khuôn một chốt kiểm soát; ghép các chốt thành một hàm gắn vào framework |
| `Agent/Security/PermissionGuard.cs` (Order 100) | Agent | Chốt quyền (RBAC, mặc định từ chối) |
| `Agent/Security/GroundingGuard.cs` (Order 200) | Agent | Chốt kiểm mã: mã phải có trong lời khách hoặc kết quả tool trước |
| `Agent/Security/ErrorSanitizerGuard.cs` (Order 300) | Agent | Chốt trong cùng: bắt lỗi tool, ghi log, ném câu chung |
| `Agent/Security/ToolSecurityError.cs` | Agent | Kết quả từ chối trả cho model |
| `Agent/Services/ErpAgentService.cs` | Agent | Vòng hỏi đáp theo luồng; dùng pipeline và `ApprovalGate` |
| `Agent/Services/ApprovalGate.cs` | Agent | Xử lý yêu cầu duyệt: kiểm quyền, luật của tool, hỏi người dùng |
| `Agent/Services/ErpReportService.cs` | Agent | Báo cáo tồn thấp: ERP trước, model trình bày, validator |
| `Agent/Services/StructuredOutputGuard.cs` | Agent | Gọi model trả JSON, kiểm, thử lại tùy cấu hình |
| `Core/Interfaces/IAuditSink.cs`, `IErpReportService.cs` | Core | Hợp đồng ghi sổ, báo cáo |
| `Core/Models/AuditEntry.cs`, `AuditOptions.cs` | Core | Dòng sổ và cấu hình sổ |
| `Core/Models/ErpTelemetry.cs` | Core | Tên nguồn span `ErpChatbot` |
| `Core/Models/LowStockReport.cs`, `StructuredResult.cs` | Core | Khuôn báo cáo, kết quả kèm lỗi |
| `Core/Models/LlmOptions.cs` | Core | `StructuredOutputRetries` (mặc định 0) |
| `Infrastructure/Services/FileAuditSink.cs` | Infrastructure | Ghi `audit.jsonl` |
| `Cli/Program.cs` | CLI (composition root) | Đăng ký DI, OpenTelemetry SDK |
| `Cli/appsettings.json` | CLI | `Llm.StructuredOutputRetries`, `Audit` |
| `Tests/Agent/*` | Tests | 182 test; `ReportLiveTests`, `ToolSelectionLiveTests` là phép đo thật |

**Hướng phụ thuộc:** `Core` ← `Infrastructure`, `Agent`; `CLI` lắp ráp tất cả. `Agent` không biết `Infrastructure` (chỉ biết `IAuditSink` ở Core).

<div class="page-footer"><span>Ngày 3 — Luồng thật của chatbot ERP</span><span>Trang 9</span></div>
