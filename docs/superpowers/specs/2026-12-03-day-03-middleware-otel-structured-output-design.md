# Design Document: Ngày 3 — Middleware, OpenTelemetry, Structured Output theo OCP (MAF Chatbot ERP)

- **Ngày tạo**: 2026-12-03
- **Tác giả**: Nguyen Thanh Hung & Claude
- **Dự án**: MAF-Chatbot ERP
- **Trạng thái**: BẢN NHÁP, chờ người dùng duyệt. **Chưa build, chưa chạy test** cho bất kỳ thiết kế nào dưới đây. Chỉ có §7.4 (đo model) là kết quả chạy thật.
- **Tài liệu căn cứ**:
  - PDF `Ngay-03-Middleware-OpenTelemetry-Structured-output.pdf` (14 trang, đính kèm phiên làm việc 2026-12-03).
  - Spec Ngày 2: `docs/superpowers/specs/2026-10-28-day-02-function-calling-design.md`.
  - Nghiên cứu tài liệu Microsoft (agent `researcher`, 2026-12-03), nguồn ở §13.
- **Mục tiêu một câu**: thêm tool, middleware, audit, telemetry hay structured output bằng **file mới + một dòng đăng ký ở CLI**, không sửa code đang chạy tốt (nguyên tắc Open/Closed của SOLID).

---

## 0. Từ vựng (đọc trước nếu mới học)

| Từ | Nghĩa dễ hiểu | Ví dụ trong dự án |
|---|---|---|
| **OCP** (Open/Closed) | Mở để thêm, đóng để sửa: thêm tính năng bằng code mới, không mở code cũ ra sửa | Thêm tool `get_invoice` mà không sửa `ErpAgentService` |
| **Khối** (module) | Một phần code có "mặt tiền" (interface) và "ruột" (implementation) | `ToolCatalog`, `AgentPipeline` |
| **Chỗ cắm** (seam) | Nơi đổi được hành vi mà không sửa tại chỗ đó | `IErpTool`, `IAgentStep`, `IAuditSink` |
| **Thứ cắm** (adapter) | Thứ cụ thể nằm vào chỗ cắm | `FileAuditSink` cắm vào `IAuditSink` |
| **Middleware** | Lớp bọc quanh một lần gọi, chạy trước/sau, xếp lồng nhau như củ hành | Audit, telemetry, kiểm tra quyền |
| **DI** (Dependency Injection) | Hệ thống tự đưa đồ cần thiết vào class thay vì class tự `new` | `services.AddSingleton<IErpTool, GetStockTool>()` |
| **Span / trace** | Một "đoạn" thời gian được ghi lại (span) và cả chuỗi đoạn của một câu hỏi (trace) | span `chat`, `execute_tool`, `invoke_agent` |
| **Structured output** | Bắt model trả dữ liệu đúng "khuôn" (JSON theo schema) rồi đổi thành object C# | `LowStockReport` |

**Quy tắc chọn chỗ cắm** (từ skill `codebase-design`): một thứ cắm thì chỉ là chỗ cắm *giả định*; hai thứ cắm (tính cả bản giả dùng trong test) mới là chỗ cắm *thật*. Tài liệu này chỉ tạo chỗ cắm thật.

---

## 1. Bối cảnh & Mục tiêu

### 1.1. Ngày 3 trong PDF dạy gì
1. Pipeline middleware của `ChatClientBuilder`, thứ tự `Use(...)`: lớp viết trước là lớp ngoài cùng.
2. Ba cách viết middleware: delegate dùng chung, hai delegate riêng, class kế thừa `DelegatingChatClient`.
3. OpenTelemetry bằng `UseOpenTelemetry`: span `chat`, `execute_tool`, `invoke_agent`.
4. Structured output: `GetResponseAsync<T>` (IChatClient) và `RunAsync<T>` (agent).
5. Ba loại middleware của MAF: agent run, function calling, IChatClient.

### 1.2. Mục tiêu của tài liệu này
PDF dạy **cách viết từng middleware**. Tài liệu này thiết kế **cách ghép chúng để mở rộng theo OCP**, và chỉnh những chỗ PDF chưa khớp tài liệu Microsoft (§2).

### 1.3. Phạm vi
- **Trong phạm vi**: các khối ở §4, cấu hình ở §8, test ở §10, kế hoạch ở §11.
- **Ngoài phạm vi (cố ý chưa làm, §12)**: tách provider LLM, `IApprovalPolicy` thành interface riêng, middleware cấp chat client, gói Hosting (đang preview), workflow nhiều agent, lưu hội thoại.

---

## 2. Đối chiếu PDF Ngày 3 với tài liệu Microsoft

Kết quả nghiên cứu ngày 2026-12-03 (agent đọc Microsoft Learn, mã nguồn MAF, XML docs của NuGet). Cột "Kết luận" chỉ dùng: **Đúng**, **Sửa** (PDF cần chỉnh), **Thiếu** (PDF bỏ sót), **Chưa xác minh**.

| # | Nội dung PDF | Nguồn Microsoft nói | Kết luận | Hành động trong thiết kế |
|---|---|---|---|---|
| 1 | `Use(...)` viết trước là lớp ngoài cùng; `UseFunctionInvocation` ngoài, `UseOpenTelemetry` trong | Mã nguồn `ChatClientBuilder.Build`, Learn IChatClient, sample AgentOpenTelemetry, PR #6667 | Đúng | Giữ nguyên thứ tự |
| 2 | Chữ ký middleware agent run và function calling; `runFunc` đơn lẻ khiến streaming thành non-streaming; function middleware chỉ chạy với agent dùng `FunctionInvokingChatClient`; `Terminate` làm lịch sử thiếu `FunctionResultContent` | Learn Middleware (22/10/2026), XML 1.28.0 | Đúng | §4.5, §6: audit dùng cách không phá streaming; RBAC vẫn ở `FunctionInvoker` |
| 3 | Đừng gắn telemetry ở cả chat client lẫn agent vì nội dung bị ghi trùng; Ex4 gắn cả hai | Learn nói trùng. Mã nguồn: `UseOpenTelemetry` của agent tự gắn OTel chat client (`DeferredOpenTelemetryChatClient`) nhưng ở **ngoài** `UseFunctionInvocation` mà ta dựng trước `AsAIAgent` | **Sửa** (đo thật 2026-12-04: chỉ ra 1 span `chat` cho cả vòng tool và không có `execute_tool`) | Gắn `UseOpenTelemetry` ở chat client **sau** (nghĩa là trong) `UseFunctionInvocation` (§4.4), còn `TelemetryStep` ở agent chỉ để có span `invoke_agent`. Cả hai `EnableSensitiveData = false`; đo thật không bị đôi (TC-T1) |
| 4 | Lỗi `response_format` thì dùng `useJsonSchemaResponseFormat: false` | Tham số này chỉ có ở `IChatClient.GetResponseAsync<T>`, **không có** ở `AIAgent.RunAsync<T>` | **Sửa** | Với agent dùng `ResponseFormat` (§4.8). Đo thực tế thì khuôn chặt chạy được trên Ollama của dự án (§7.4) |
| 5 | Không nhắc DI | Learn: `services.AddChatClient(...).UseX()`, `Use((inner, services) => ...)`, keyed client; sample MAF `AddSingleton(agent)`; gói Hosting (preview) lấy tool theo khóa | **Thiếu** | Toàn bộ §4 và §9 |
| 6 | Không có metric | Learn Observability: `gen_ai.client.token.usage`, `gen_ai.client.operation.duration` qua `AddMeter` | **Thiếu** | §4.6 thêm `AddMeter` để Ngày 4 đo token |
| 7 | Span `orchestrate_tools` | Có trong DLL MEAI 10.11, **không có** trong Learn | Chưa xác minh | Không dựa vào tên span này trong dashboard |
| 8 | "Span `execute_tool` vẫn xuất hiện khi middleware chặn tool" | Không tìm thấy trong tài liệu | **Đúng** (đo thật 2026-12-04, TC-T4) | Khi RBAC chặn tool, span `execute_tool <tên tool>` vẫn có trong trace nên thấy được ai đã thử gọi |
| 9 | `UseChatReducer` không ghi chú | Learn ghi "experimental"; mã nguồn không gắn `[Experimental]` (hai nguồn mâu thuẫn) | **Thiếu** cảnh báo | Không dùng cho phần lõi |
| 10 | Ex4 dùng `Microsoft.Agents.AI 1.26.0` | Mới nhất 1.28.0 (06/11/2026), phụ thuộc MEAI **10.11.0**. MEAI 11.0.1 đã có nhưng MAF chưa dùng | **Sửa** | Nâng MAF lên 1.28.0, giữ MEAI 10.11.0 (§11 bước 1) |
| 11 | Structured output: `RunAsync<T>`, giới hạn kiểu nguyên thủy/mảng phải bọc record, enum bị bọc thuộc tính `data`, streaming dùng `ToAgentResponseAsync()` | Learn Structured outputs (03/11/2026), mã nguồn `ChatClientStructuredOutputExtensions` | Đúng | `LowStockReport` là record bọc danh sách (§4.8) |

**API còn thử nghiệm (experimental/preview), không dùng cho phần lõi**: `UseChatReducer`, chat routing/failover, ctor `OpenTelemetryAgent(agent, source, autoWireChatClient)` và `DefaultSourceName` (nhãn `MAAI001`), một phần API approval (`MEAI001`), gói `Microsoft.Agents.AI.Hosting` (preview), và chuẩn tên thuộc tính GenAI của OpenTelemetry (còn experimental, có thể đổi). Vì vậy **đừng cứng hóa tên thuộc tính `gen_ai.*` vào dashboard hay test**.

---

## 3. Hiện trạng code & chỗ vi phạm OCP

### 3.1. Luồng hiện tại
1. `Program.cs` đăng ký `ErpAgentService` (Scoped) cùng `IChatClient` từ `IChatClientFactory`.
2. `ErpAgentService.BuildAgent()` (`ErpAgentService.cs:43-64`) tự làm tất cả: lấy tool từ `ErpTools.GetTools(...)` (`ErpTools.cs:13`), dựng `ChatClientBuilder` với `UseFunctionInvocation` và `RbacFunctionInvoker`, rồi `AsAIAgent(...)`.
3. Mỗi lượt hỏi: `RunStreamingAsync` (`:82`) gọi `_agent.RunStreamingAsync`, đọc `FunctionCallContent`/`FunctionResultContent`/`ToolApprovalRequestContent` từ stream, xử lý duyệt trong vòng lặp `:163-243`.
4. `ResetSessionAsync` (`:256`) dựng lại cả agent bằng `BuildAgent()`.

### 3.2. Bốn chỗ vi phạm OCP
| # | Chỗ | Vì sao vi phạm | Xử lý trong tài liệu này |
|---|---|---|---|
| V1 | `BuildAgent` (`ErpAgentService.cs:43`) | Thêm audit/telemetry/PII-mask là sửa hàm này | `AgentPipeline` + `IAgentStep` (§4.4, 4.5) |
| V2 | `ToolPermissions` (`RbacFunctionInvoker.cs:15`) | Thêm tool phải sửa bảng chuỗi; quên thì tool bị chặn im lặng (`:33-37`); gõ sai tên không báo lỗi lúc build; tên lặp ở `ErpTools.cs` | Quyền nằm trong `IErpTool` (§4.1, 4.2) |
| V3 | `EvaluateRequiresApproval` (`ErpAgentService.cs:66`) và vòng duyệt (`:163-243`) | Chỉ biết `create_purchase_request` và tham số `quantity`; kiểm tra quyền `PurchaseRequestCreate` viết cứng ở `:182`, lặp lại việc của invoker | Luật duyệt đi theo tool (§4.1, 4.3) |
| V4 | `switch` provider (`ChatClientFactory.cs:38`) | Thêm provider phải sửa `switch` | **Cố ý chưa sửa** (§12): AGENTS.md ghi v0.1 chỉ có Ollama, tách bây giờ là thừa |

### 3.3. Phạm vi ảnh hưởng (đếm bằng grep ngày 2026-12-03)
| Thứ đổi | Nơi đang dùng | Cách xử lý |
|---|---|---|
| `new ErpAgentService(...)` | 16 chỗ trong test | Thêm hàm dựng dùng chung `TestAgentFactory.Create(...)` trong project test, sửa 16 chỗ máy móc |
| `RbacFunctionInvoker.CreateInvoker(userContext, logger)` | 8 chỗ trong test (7 trong `RbacFunctionInvokerTests.cs`, 1 trong `ToolEventsFromStreamSpikeTests.cs`) + 1 chỗ trong code chính `ErpAgentService.cs:46` | Chữ ký mới nhận thêm `ToolCatalog` |
| `RbacFunctionInvoker.ToolPermissions` | `RbacFunctionInvokerTests.cs:136,141-145` (TC03 kiểm khóa khớp tên tool) | TC03 đổi thành kiểm tra `ToolCatalog` (trùng tên báo lỗi, mọi tool đều có quyền) |
| `ErpTools.GetTools(erp)` | `ErpToolsTests.cs:16,36`, `ToolEventsFromStreamSpikeTests.cs:135`, `RbacFunctionInvokerTests.cs:143` | Thay bằng `TestToolCatalog.Default(erp)` trong project test |
| `ErpAgentService.EvaluateRequiresApproval` (public static) | `ConditionalApprovalTests.cs` (6 lần gọi) | Chuyển sang `PurchaseRequestApproval.Evaluate(...)`, sửa 6 lần gọi |

Giao diện `IErpAgentService` (3 hàm) **giữ nguyên** nên `CliChatLoop`, `CliCommandHandler` và các test của CLI không đổi.

---

## 4. Kiến trúc đích

### 4.0. Phân tầng (không đổi hướng phụ thuộc)

```mermaid
graph TD
    subgraph CLI["ErpChatbot.Cli (Composition Root)"]
        PROG[Program.cs: đăng ký DI, OpenTelemetry SDK]
    end
    subgraph AGENT["ErpChatbot.Agent"]
        SVC[ErpAgentService]
        PIPE[AgentPipeline]
        CAT[ToolCatalog]
        STEPS["IAgentStep: AuditStep, TelemetryStep"]
        TOOLS["IErpTool: 5 tool"]
        RUN[StructuredOutputGuard]
        RPT[ErpReportService]
        RBAC[RbacFunctionInvoker]
    end
    subgraph INFRA["ErpChatbot.Infrastructure"]
        FACT[ChatClientFactory]
        FSINK[FileAuditSink]
        DATA[InMemoryErpDataService]
    end
    subgraph CORE["ErpChatbot.Core (không phụ thuộc MAF)"]
        IAS[IErpAgentService]
        IREP[IErpReportService]
        ISINK[IAuditSink]
        OPT[LlmOptions, ErpOptions, AuditOptions]
        TEL[ErpTelemetry.SourceName]
        RES["StructuredResult&lt;T&gt;, LowStockReport"]
    end
    PROG --> SVC
    PROG --> INFRA
    SVC --> PIPE
    SVC --> CAT
    PIPE --> STEPS
    PIPE --> CAT
    PIPE --> RBAC
    RPT --> RUN
    RPT --> PIPE
    AGENT --> CORE
    INFRA --> CORE
```

Quy tắc giữ nguyên: **Core ← Infrastructure, Agent; Agent không phụ thuộc Infrastructure; CLI là composition root.** `IAgentStep` và `IErpTool` nằm trong **Agent** (không nằm Core) vì `IAgentStep` cần `AIAgentBuilder` của MAF mà Core không được tham chiếu.

### 4.1. Khối `IErpTool` (chỗ cắm cho tool)

Mỗi tool là một class tự khai báo mọi thứ của nó. Có **5 thứ cắm thật** ngay từ đầu (`get_stock`, `list_low_stock`, `get_order_status`, `get_customer_debt`, `create_purchase_request`).

```csharp
// ErpChatbot.Agent/Tools/IErpTool.cs  (thiết kế, chưa build)
public interface IErpTool
{
    AIFunction Function { get; }      // tên + mô tả + tham số cho model
    string Permission { get; }        // quyền cần có, ví dụ ErpPermissions.InventoryRead
    // null = tool đọc, không cần duyệt. Có giá trị = tool ghi, luôn bọc ApprovalRequiredAIFunction
    // và dùng delegate này để quyết định Auto / Ask / Deny.
    Func<ApprovalContext, ApprovalDecision>? Approval { get; }
}

// Dữ liệu luật duyệt cần; chỉ chứa thứ luật hiện tại dùng.
// shortcut: TurnQuantity chỉ đúng cho tool tính theo số lượng; tổng quát hóa khi có tool ghi thứ hai khác kiểu.
public sealed record ApprovalContext(
    string ToolName,
    IReadOnlyDictionary<string, object?> Arguments,
    int TurnQuantity,      // tổng số lượng đã duyệt trong lượt này
    int Threshold);        // ErpOptions.AutoApproveQuantityThreshold

public abstract record ApprovalDecision
{
    public sealed record Auto : ApprovalDecision;                       // tự duyệt
    public sealed record Ask(string Message) : ApprovalDecision;        // hỏi người dùng y/n
    public sealed record Deny(string Reason) : ApprovalDecision;        // từ chối ngay
}
```

Ví dụ một thứ cắm (ruột lấy từ `ErpTools.cs:15-19` hiện có):

```csharp
public sealed class GetStockTool(IErpDataService erp) : IErpTool
{
    public string Permission => ErpPermissions.InventoryRead;
    public Func<ApprovalContext, ApprovalDecision>? Approval => null;
    public AIFunction Function { get; } = AIFunctionFactory.Create(
        [Description("Tra số lượng tồn kho hiện tại và vị trí kho của một mã sản phẩm trong ERP.")]
        async ([Description("Mã sản phẩm, dạng SP-xxx (ví dụ: SP-001)")] string productCode, CancellationToken ct)
            => await erp.GetStockAsync(productCode, ct),
        name: "get_stock");
}
```

`CreatePurchaseRequestTool.Approval` trỏ tới `PurchaseRequestApproval.Evaluate`, chứa **đúng** luật hiện tại ở `ErpAgentService.cs:66-80,182-210`:

| Điều kiện | Quyết định |
|---|---|
| `quantity <= 0` hoặc không đọc được | `Deny("Số lượng không hợp lệ (phải là số nguyên dương).")` |
| `TurnQuantity + quantity > Threshold` (mặc định `Threshold = 0` nên luôn rơi vào đây) | `Ask("Yêu cầu phê duyệt ...")` |
| Còn lại | `Auto` |

Kiểm tra quyền `Permission` vẫn xảy ra **trước** bước duyệt và do `ErpAgentService` tra từ `ToolCatalog` (không còn viết cứng `PurchaseRequestCreate`).

### 4.2. Khối `ToolCatalog`

```csharp
// ErpChatbot.Agent/Tools/ToolCatalog.cs
public sealed class ToolCatalog
{
    public ToolCatalog(IEnumerable<IErpTool> tools);        // báo lỗi ngay khi trùng tên (không phân biệt hoa thường)
    public IList<AITool> Tools { get; }                     // tool có Approval != null đã bọc ApprovalRequiredAIFunction
    public string? PermissionOf(string toolName);           // null nếu không có tool này
    public Func<ApprovalContext, ApprovalDecision>? ApprovalOf(string toolName);
}
```

- **Mặt tiền nhỏ (3 thành viên)**, ruột giấu: kiểm trùng tên, bọc `ApprovalRequiredAIFunction` (hiện đang bọc tay ở `ErpTools.cs:53`), tra cứu không phân biệt hoa thường.
- **Deletion test**: xóa `ToolCatalog` thì logic bọc approval, kiểm trùng và tra quyền lan ra `AgentPipeline`, `RbacFunctionInvoker` và `ErpAgentService`. Nên khối này đáng giữ.

### 4.3. `RbacFunctionInvoker` đổi gì

```csharp
// Chữ ký mới
public static Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> CreateInvoker(
    IUserContext userContext, ToolCatalog catalog, ILogger? logger = null);
```

- Bỏ bảng `ToolPermissions`; quyền lấy từ `catalog.PermissionOf(toolName)`.
- **Giữ nguyên** hành vi fail-secure: tên tool không có trong catalog (ví dụ model bịa tên tool) vẫn trả `ToolSecurityError("PermissionDenied", ...)` như `RbacFunctionInvoker.cs:33-37`.
- **Giữ nguyên** các hành vi khác: thiếu quyền trả `ToolSecurityError` (không ném exception, để lịch sử có đủ cặp "gọi" và "kết quả"); `IncludeDetailedErrors = false`.
- **Đổi so với Ngày 2 (2026-12-04, theo review)**: tool ném lỗi thì invoker ghi lỗi gốc vào `ILogger` rồi ném lại một `InvalidOperationException(ToolFailedMessage)` đã làm sạch, thay vì `throw;` lỗi gốc. Lý do: lớp OpenTelemetry ghi `Message` của exception vào `StatusDescription` của span, nên lỗi gốc (có thể chứa SQL) sẽ bị gửi ra collector dù `EnableSensitiveData = false`. `OperationCanceledException` (Ctrl+C) được giữ nguyên, không làm sạch (test `RunStreamingAsync_AfterCancelledTurn_DoesNotReplayStaleToolEvents` bắt lỗi này).
- **Không dùng `context.Terminate`**: Learn cảnh báo `Terminate` làm lịch sử có `FunctionCallContent` mà thiếu `FunctionResultContent`.

### 4.4. Khối `AgentPipeline`

```csharp
// ErpChatbot.Agent/Services/AgentPipeline.cs
public sealed class AgentPipeline(
    IChatClient baseClient, ToolCatalog catalog, IUserContext user,
    IEnumerable<IAgentStep> steps, IOptions<ErpOptions> options, ILogger<AgentPipeline>? logger = null)
{
    public AIAgent Build();   // dựng agent mới mỗi lần gọi (dùng cho ResetSessionAsync và cho báo cáo)
}
```

`Build()` làm đúng những việc `BuildAgent` làm hôm nay (`ErpAgentService.cs:43-64`), rồi xếp các bước:
1. `new ChatClientBuilder(baseClient).UseFunctionInvocation(f => { MaximumIterationsPerRequest = 5; MaximumConsecutiveErrorsPerRequest = 2; IncludeDetailedErrors = false; AllowConcurrentInvocation = false; FunctionInvoker = RbacFunctionInvoker.CreateInvoker(user, catalog, logger); }).Build()`.
2. `AsAIAgent(instructions, name, tools: catalog.Tools)` rồi `.AsBuilder()`.
3. Áp từng `IAgentStep` theo `Order` tăng dần (số nhỏ = lớp ngoài), rồi `Build()`.

Mặt tiền chỉ có **một hàm**. Đây là khối "sâu": toàn bộ chuyện dựng dây chuyền nằm sau một lời gọi.

### 4.5. Chỗ cắm `IAgentStep` (middleware cấp agent)

```csharp
// ErpChatbot.Agent/Pipeline/IAgentStep.cs
public interface IAgentStep
{
    int Order { get; }                              // nhỏ hơn = ngoài hơn
    AIAgentBuilder Apply(AIAgentBuilder builder);   // gọi builder.Use(...) hoặc builder.UseOpenTelemetry(...)
}
```

Có **hai thứ cắm thật** ngày 3:

| Thứ cắm | Order | Việc |
|---|---|---|
| `AuditStep` | 100 | Ghi sổ ai gọi, lúc nào, bao lâu (§4.7) |
| `TelemetryStep` | 200 | Gắn `UseOpenTelemetry` (§4.6) |

Thêm bước thứ ba (ví dụ che dữ liệu cá nhân, giới hạn tần suất) = một class + một dòng `AddSingleton<IAgentStep, ...>`.

### 4.6. `TelemetryStep` và thiết lập OpenTelemetry

```csharp
// ErpChatbot.Core/Models/ErpTelemetry.cs: một tên dùng chung, tránh lỗi "không thấy span" vì lệch tên (PDF trang 12, lỗi #1)
public static class ErpTelemetry { public const string SourceName = "ErpChatbot"; }

// ErpChatbot.Agent/Pipeline/TelemetryStep.cs
public sealed class TelemetryStep : IAgentStep
{
    public int Order => 200;
    public AIAgentBuilder Apply(AIAgentBuilder b) =>
        b.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName,
                           configure: o => o.EnableSensitiveData = false); // cố định false: không ghi tên khách, công nợ, SĐT
}
```

- **Hai tầng telemetry, mỗi tầng một việc**: `AgentPipeline` gắn `UseOpenTelemetry` ở chat client, đặt **sau** `UseFunctionInvocation` (nằm trong, để mỗi lần gọi model có span `chat` riêng và mỗi lần chạy tool có span `execute_tool`); `TelemetryStep` gắn `UseOpenTelemetry` ở agent chỉ để có span `invoke_agent`. Đo thật 2026-12-04: một lượt có tool ra đúng `invoke_agent`, `chat`, `execute_tool`, `chat`, không bị đôi (TC-T1). Nếu chỉ có `TelemetryStep` thì lớp OTel chat do agent tự gắn nằm ngoài lớp gọi hàm: chỉ 1 span `chat` cho cả vòng tool và không có `execute_tool`.
- `EnableSensitiveData` **cố định `false`** và không có cấu hình (chưa cần). Không đặt biến `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT` ở môi trường thật.
- **SDK nằm ở CLI** (Agent chỉ dùng `ActivitySource` có sẵn của .NET, không tham chiếu gói OpenTelemetry):

```csharp
// Program.cs (CLI). Gói thêm vào Cli.csproj: OpenTelemetry, OpenTelemetry.Exporter.Console,
// OpenTelemetry.Exporter.OpenTelemetryProtocol (PDF dùng 1.20.1)
var tracing = Sdk.CreateTracerProviderBuilder().AddSource(ErpTelemetry.SourceName);
if (otlpEndpointSet) tracing.AddOtlpExporter();          // chỉ khi có OTEL_EXPORTER_OTLP_ENDPOINT
if (Env("OTEL_CONSOLE") == "1") tracing.AddConsoleExporter();
using var tracerProvider = tracing.Build();              // sống suốt chương trình, dispose cuối
using var meterProvider = Sdk.CreateMeterProviderBuilder().AddMeter(ErpTelemetry.SourceName).Build(); // metric token cho Ngày 4
```

- **Exporter console mặc định TẮT** (bật bằng `OTEL_CONSOLE=1`), vì nó in thẳng vào cửa sổ chat. `Program.cs` đang có chú thích tương tự cho log (`ClearProviders`).

### 4.7. `AuditStep`, `IAuditSink`, `FileAuditSink`

```csharp
// ErpChatbot.Core/Interfaces/IAuditSink.cs
public interface IAuditSink { void Record(AuditEntry entry); }

public sealed record AuditEntry(
    DateTimeOffset At, string User, string Operation /* "run" | "stream" */,
    long DurationMs, bool Success, string? Prompt /* null trừ khi Audit:IncludePrompt = true */);
```

- **Hai thứ cắm thật**: `FileAuditSink` (Infrastructure, ghi JSON Lines vào `Audit:FilePath`, mặc định `logs/audit.jsonl`) và `InMemoryAuditSink` (project test).
- Lý do dùng file thay vì `ILogger`: `Program.cs` đang gọi `ClearProviders()` nên audit ghi qua log sẽ **không hiện ở đâu cả**.
- `logs/` phải thêm vào `.gitignore` (hiện `.gitignore` chỉ có `appsettings.Local.json`).
- **Mặc định không ghi nội dung câu hỏi** (`IncludePrompt = false`) vì nội dung có thể chứa tên khách, công nợ.

**Cách bọc (đã làm)**: dùng cặp `Use(runFunc, runStreamingFunc)` của `AIAgentBuilder` (không dùng `sharedFunc` vì nó không phân biệt được lượt chạy thường và streaming, mà `AuditEntry.Operation` cần biết). Bản streaming `yield return` từng update ngay khi tới (không gom) và ghi sổ trong `finally`, nên hủy giữa stream hay lỗi vẫn ghi đúng một dòng. **Audit tính theo mỗi lần gọi agent, không theo lượt hỏi**: lượt có duyệt tool ghi gọi agent hai lần (lần chạy và lần tiếp tục sau khi duyệt) nên ghi hai dòng, và dòng thứ hai có `Prompt` rỗng. Chấp nhận được vì lần thứ hai là lúc tool ghi thật sự chạy; nếu cần một dòng mỗi lượt phải bọc ở cấp lượt hỏi (đụng `ErpAgentService`) hoặc thêm mã tương quan vào `AuditEntry` (việc sau này).

### 4.8. Structured output: `StructuredOutputGuard` và `IErpReportService`

```csharp
// ErpChatbot.Core/Models/StructuredResult.cs
public sealed record StructuredResult<T>(T? Value, string? Error, int Attempts)
{
    public bool IsSuccess => Error is null && Value is not null;
}

// ErpChatbot.Core/Models/LowStockReport.cs (record bọc danh sách, vì ResponseFormat không nhận mảng ở gốc)
public sealed record LowStockReport(
    [property: Description("Các mặt hàng có tồn kho dưới ngưỡng")] IReadOnlyList<LowStockItem> Items);
public sealed record LowStockItem(
    [property: Description("Mã sản phẩm dạng SP-xxx")] string ProductCode,
    [property: Description("Số lượng tồn hiện tại")] int Quantity);

// ErpChatbot.Core/Interfaces/IErpReportService.cs
public interface IErpReportService
{
    Task<StructuredResult<LowStockReport>> GetLowStockReportAsync(int threshold, CancellationToken ct = default);
}
```

`StructuredOutputGuard` (Agent, nội bộ, không public interface) giấu: schema, đọc JSON, thử lại, kiểm tra. Luồng:

1. Tạo **session riêng** (`CreateSessionAsync`) cho mỗi báo cáo, không dùng session của hội thoại chat để lịch sử chat không bị lẫn.
2. Gọi `agent.RunAsync<T>(prompt, session, ...)` (thư viện tự sinh schema `ForJsonSchema<T>` và đọc kết quả).
3. Đọc kết quả bằng `TryGetResult`; bắt cả `JsonException`. Sai hình dạng thì tính là một lần lỗi.
4. Chạy `validator(T) → string?` do người gọi đưa vào (trả `null` nếu ổn, trả câu lỗi nếu sai).
5. Nếu lỗi và còn lượt thử (`Llm.StructuredOutputRetries`, mặc định **0 = tắt**): gửi **cùng session** một tin phản hồi nêu rõ lỗi, trả lại JSON đúng, rồi quay lại bước 3. Tối đa `StructuredOutputRetries` lần.
6. Hết lượt: trả `StructuredResult` với `Error` (không ném exception). Mọi exception khác ngoài hủy (`OperationCanceledException`) cũng thành `Error` chung "Phản hồi không phải JSON hợp lệ." với chi tiết chỉ nằm trong log; riêng `JsonException` thì lời nhắn có kèm `Message` của nó (chỉ nói đường dẫn/vị trí trong JSON, không chứa dữ liệu nghiệp vụ).

**Chỉ gửi vào phản hồi lỗi về hình dạng JSON và lỗi do validator của mình viết.** Không bao giờ chèn lỗi thô từ ERP/database (tránh lộ SQL, nhất quán với `IncludeDetailedErrors = false`).

`ErpReportService.GetLowStockReportAsync` (Agent):
1. **Kiểm tra quyền trước** bằng `IUserContext.HasPermission(ErpPermissions.InventoryRead)`; thiếu quyền thì trả `Error` ngay, không gọi model (không để model quyết định quyền).
2. Gọi guard với prompt "Mặt hàng nào có tồn dưới {threshold}?". Agent gọi tool `list_low_stock` (tool lọc, model chỉ chép).
3. `validator`: mọi `ProductCode` khớp `^SP-\d{3}$`; **không lặp mã**; mỗi mã phải có trong `IErpDataService.ListLowStockAsync(threshold)` và **số lượng phải bằng đúng số lượng ERP** (không chỉ nằm trong khoảng); không thiếu mã (nguồn sự thật là ERP, không phải model). Theo dõi sau này: agent báo cáo hiện dùng chung danh mục tool, gồm cả tool ghi `create_purchase_request`; nếu model gọi nhầm tool này thì guard trả `Error`, nhưng tốt hơn là dựng agent báo cáo chỉ với tool đọc.

### 4.9. Cấu hình

```jsonc
// appsettings.json (thêm; các khóa khác giữ nguyên)
"Llm": {
  "Model": "llama3.2:3b",
  "Temperature": 0.1,
  "StructuredOutputRetries": 0     // 0 = tắt thử lại. Model mạnh hơn thì thử 1-2 (§7.4: model 3B không sửa được)
},
"Audit": {
  "FilePath": "logs/audit.jsonl",
  "IncludePrompt": false
}
```

- `StructuredOutputRetries` là thuộc tính mới của `LlmOptions` (`ErpChatbot.Core/Models/LlmOptions.cs`), cạnh `Temperature`, nên đổi model hay provider là đổi đúng một chỗ. **Chưa** làm cấu hình riêng theo từng model (khi cần mới tách).
- `AuditOptions` (`FilePath`, `IncludePrompt`) là lớp mới trong Core, bind từ mục `Audit`.

---

## 5. Thứ tự lớp (từ ngoài vào trong)

```mermaid
flowchart TB
    U[Người dùng] --> S[ErpAgentService]
    S --> A["AuditStep (Order 100)"]
    A --> T["TelemetryStep (Order 200): span invoke_agent"]
    T --> C[ChatClientAgent]
    C --> F["FunctionInvokingChatClient<br/>FunctionInvoker = RbacFunctionInvoker<br/>giới hạn 5 vòng, 2 lỗi liên tiếp"]
    F --> O["OpenTelemetryChatClient (AgentPipeline gắn, nằm trong lớp gọi hàm): span chat, execute_tool"]
    O --> B["IChatClient gốc (Ollama) + ConfigureOptions"]
    F -. gọi tool .-> TL["IErpTool.Function"]
    TL --> D[IErpDataService]
```

Hai điều chưa xác minh bằng chạy thật (§10, TC-T1, TC-T2): thứ tự lớp trong `AIAgentBuilder` (lớp `Use` đầu tiên có thật sự ngoài cùng không) và việc `ChatClientAgent` có gắn thêm `FunctionInvokingChatClient` lần nữa hay không (dự án đã gắn `UseFunctionInvocation` trước khi `AsAIAgent`).

---

## 6. Luồng chạy

### 6.1. Một lượt hỏi (streaming, có tool)
1. CLI gọi `IErpAgentService.RunStreamingAsync(prompt, approvalHandler)`.
2. `ErpAgentService` gọi `_agent.RunStreamingAsync(...)` trên agent do `AgentPipeline.Build()` dựng. Lời gọi đi qua Audit, rồi Telemetry, rồi `ChatClientAgent`.
3. Model muốn gọi tool: `FunctionInvokingChatClient` gọi `RbacFunctionInvoker`, tra quyền từ `ToolCatalog`. Thiếu quyền thì trả `ToolSecurityError` làm kết quả tool; đủ quyền thì chạy `IErpTool.Function`.
4. Tool ghi (`create_purchase_request`): framework phát `ToolApprovalRequestContent`. `ErpAgentService` tra `catalog.PermissionOf(...)` (thiếu quyền: từ chối, không hỏi), rồi `catalog.ApprovalOf(...)` để nhận `Auto`/`Ask`/`Deny`.
5. Chữ chảy ra từng đoạn tới CLI nhờ audit không chặn stream.
6. Hết lượt: `AuditStep` ghi một dòng; span `invoke_agent` đóng.

### 6.2. Vì sao audit không được "chỉ viết đường thường"
Middleware agent có hai đường: `RunAsync` (thường) và `RunStreamingAsync` (chữ chảy dần). Nếu chỉ viết `runFunc`, Microsoft cảnh báo: *streaming chỉ chạy ở chế độ non-streaming*, nghĩa là bước audit chờ model trả xong cả câu rồi mới đưa ra một lần. Dự án dùng streaming (`ErpAgentService.cs:112-113`) nên PDF Ex4 (`runStreamingFunc: null`) **không được chép nguyên**.

### 6.3. Một báo cáo structured output
`IErpReportService` kiểm quyền, tạo agent mới bằng `AgentPipeline.Build()` (cùng RBAC, audit, telemetry với chat), tạo session riêng, chạy guard theo §4.8, trả `StructuredResult<LowStockReport>`.

---

## 7. Structured output: quyết định & bằng chứng

### 7.1. Quyết định (chốt 2026-12-03)
1. Dùng **khuôn chặt** (`ForJsonSchema<T>` qua `RunAsync<T>`), không chỉ dặn trong prompt.
2. **Tool lọc dữ liệu**, model chỉ chép kết quả. **Code kiểm tra** giá trị bằng nguồn sự thật là ERP.
3. **Thử lại có phản hồi lỗi: giữ code nhưng tắt mặc định** bằng cấu hình `Llm.StructuredOutputRetries = 0`; bật khi dùng model mạnh hơn.

### 7.2. Vì sao không dùng `useJsonSchemaResponseFormat: false`
Tham số đó chỉ có ở `IChatClient.GetResponseAsync<T>`, không có ở `AIAgent.RunAsync<T>` (xem §2 dòng 4). Với agent, phương án dự phòng là `AgentRunOptions.ResponseFormat = ChatResponseFormat.Json` rồi tự đọc bằng `JsonSerializer.Deserialize<T>`. **Chưa kiểm chứng** `RunAsync<T>` có ghi đè `ResponseFormat` do mình đặt hay không, nên phương án dự phòng dùng `RunAsync` thường.

### 7.3. Việc khuôn chặt KHÔNG đảm bảo
Hình dạng JSON đúng không có nghĩa nội dung đúng. Câu trả lời cũng có thể bị cắt giữa chừng khi chạm `MaxOutputTokens` (cấu hình hiện tại 600) nên luôn phải bắt lỗi đọc JSON. Phần này **chưa đo**.

### 7.4. Kết quả đo thật (2026-12-03, model `llama3.2:3b`, Ollama qua Cloudflare, gọi trực tiếp `/api/chat`)
Mỗi cách chạy 8 lần, `temperature = 0.1`, cùng một câu: danh sách tồn SP-001=8, SP-002=3, SP-003=25, hỏi "dưới 10" (đáp án đúng: SP-001, SP-002).

| Cách | Đúng hình dạng JSON | Đúng cả nội dung |
|---|---|---|
| A. Khuôn chặt (schema trong `format`) | 8/8 | 0/8 |
| B. JSON thường (`format: "json"`) | 8/8 | 0/8 |
| C. Chỉ dặn trong prompt | 0/8 | 0/8 |
| D. B + gửi phản hồi lỗi rồi hỏi lại | 8/8 | sửa được 0/8 lần sai |

Cách đọc kết quả:
- Ollama trên server của dự án **chấp nhận khuôn chặt** với model này (A cho 8/8 hình dạng đúng).
- Không ép khuôn thì hỏng hẳn (C: 0/8 JSON hợp lệ).
- Lỗi nằm ở **nội dung**: model đưa nhầm SP-003 (tồn 25) hoặc bỏ sót SP-001. Phản hồi lỗi của lần đo này sơ sài (chỉ liệt kê mã, chưa nói "SP-003 có tồn 25 nên không dưới 10") và không sửa được.
- **Giới hạn của phép đo**: chỉ đo model qua `/api/chat`, chưa chạy qua MAF; mỗi cách 8 lần ở nhiệt độ thấp nên số mẫu khác nhau thật ra ít; chưa thử phản hồi lỗi chi tiết hơn; chưa đo model khác. Script đo nằm trong thư mục tạm của phiên làm việc, **không lưu trong repo**.
- Ghi chú vận hành: Cloudflare chặn nhãn `User-Agent` mặc định của Python (`Python-urllib`) bằng lỗi 403; khóa dịch vụ vẫn hợp lệ, chỉ cần đặt nhãn riêng. Client .NET (`HttpClient`) không bị ảnh hưởng.

### 7.5. Câu hỏi thiết kế còn mở: báo cáo "dưới 10" có cần model không?
Deletion test: bỏ model khỏi báo cáo này thì ta gọi thẳng `ListLowStockAsync` và không còn rủi ro nội dung. Giá trị thật của structured output là **trích dữ liệu từ câu chữ tự do** (ví dụ phiếu đề xuất mua `PurchaseDraft` trong PDF Ex3). Mặc định hiện tại: vẫn đi qua model cho `LowStockReport` để học kỹ thuật (§13, quyết định D-B). Nếu bạn muốn, đổi sang `PurchaseDraft` ở lần lặp sau.

---

### 7.6. Đo thật qua `ErpReportService` (TC-L2, 2026-12-04)
`ReportLiveTests` (chỉ chạy khi `ERP_LIVE=1`), model `llama3.2:3b`, ngưỡng 10, 5 lần mỗi chế độ, pipeline đầy đủ (agent gọi tool `list_low_stock` rồi trả JSON theo khuôn):

| `StructuredOutputRetries` | Thành công | Lỗi |
|---|---|---|
| 0 | 0/5 | 5 lần: `Mã SP-001 không nằm trong danh sách tồn thấp.` |
| 1 | 0/5 | 5 lần: lỗi y hệt (model lặp lại sau khi được báo lỗi) |

Kết luận: validator chặn đúng dữ liệu sai nhưng model 3B không làm được việc này, thử lại không giúp; giữ mặc định 0. Điều này củng cố câu hỏi ở §7.5: với báo cáo "dưới ngưỡng" nên gọi thẳng `ListLowStockAsync`. Chưa kiểm tra model có gọi tool hay tự bịa danh sách.

**Cập nhật 2026-12-08:** `ErpReportService` đổi sang gọi `ListLowStockAsync` trước, đưa số liệu vào câu hỏi (model chỉ trình bày, validator vẫn kiểm lại). Đo lại cùng điều kiện: retries=0 thành công 5/5 (42s), retries=1 thành công 5/5 (26s), số lần gọi agent trung bình 1.0. Hai bảng trên là kết quả của cách cũ (model tự gọi tool).

## 8. Đăng ký DI (Composition Root, `Program.cs`)

```csharp
// Mỗi dòng là một thứ cắm; thêm tính năng = thêm một dòng, không sửa chỗ khác
services.AddSingleton<IErpTool, GetStockTool>();
services.AddSingleton<IErpTool, ListLowStockTool>();
services.AddSingleton<IErpTool, GetOrderStatusTool>();
services.AddSingleton<IErpTool, GetCustomerDebtTool>();
services.AddSingleton<IErpTool, CreatePurchaseRequestTool>();

services.AddSingleton<IAgentStep, AuditStep>();
services.AddSingleton<IAgentStep, TelemetryStep>();

services.AddSingleton<ToolCatalog>();                 // nhận IEnumerable<IErpTool>
services.AddSingleton<IAuditSink, FileAuditSink>();   // Infrastructure
services.Configure<AuditOptions>(config.GetSection("Audit"));

services.AddScoped<AgentPipeline>();                  // 1 phiên = 1 pipeline (giữ quy ước "1 instance = 1 hội thoại")
services.AddScoped<IErpAgentService, ErpAgentService>();
services.AddScoped<IErpReportService, ErpReportService>();
```

Lưu ý: `IErpAgentService` và `AgentPipeline` vẫn **Scoped**, không đổi sang Singleton (ràng buộc sở hữu phiên ở `IErpAgentService` XML doc và `.planning/PROJECT.md`).

---

## 9. Quy ước khi thêm tính năng sau này (cách dùng OCP)

| Muốn thêm | Làm gì | Có sửa code cũ không |
|---|---|---|
| Tool đọc mới (ví dụ `get_invoice`) | 1 class `IErpTool` (khai báo quyền) + 1 dòng đăng ký + 1 hằng quyền trong `ErpPermissions` + gán quyền cho vai trò | Không sửa `ErpAgentService`, `RbacFunctionInvoker`, `AgentPipeline` |
| Tool ghi mới có luật duyệt riêng | Như trên, thêm `Approval` delegate | Không |
| Middleware agent mới (giới hạn tần suất, che PII) | 1 class `IAgentStep` (chọn `Order`) + 1 dòng đăng ký | Không |
| Nơi ghi audit khác (database) | 1 class `IAuditSink` + đổi 1 dòng đăng ký | Không |
| Báo cáo structured mới | Record kết quả trong Core + 1 hàm trong `IErpReportService` + validator | Mở rộng interface báo cáo |

---

## 10. Chiến lược test

Nguyên tắc: **mặt tiền của khối là bề mặt test**. Test dùng fake `IChatClient` và in-memory, không cần Ollama (nhất quán Ngày 2). Mã bắt đầu bằng TC-.

| Mã | Khối | Kiểm tra | Ưu tiên |
|---|---|---|---|
| TC-C1 | `ToolCatalog` | Hai tool trùng tên (khác hoa thường) thì ném lỗi lúc tạo | P0 |
| TC-C2 | `ToolCatalog` | Tool có `Approval != null` được bọc `ApprovalRequiredAIFunction`, tool đọc thì không | P0 |
| TC-C3 | `ToolCatalog` | `PermissionOf` tên lạ trả `null` | P0 |
| TC-R1 | `RbacFunctionInvoker` | Tên tool không có trong catalog thì `ToolSecurityError` (giữ hành vi fail-secure cũ) | P0 |
| TC-R2 | `RbacFunctionInvoker` | Thiếu quyền thì `ToolSecurityError`, đủ quyền thì chạy tool; mọi mục cũ trong `RbacFunctionInvokerTests` vẫn xanh | P0 |
| TC-R3 | Catalog thật | Mọi `IErpTool` đăng ký đều có `Permission` không rỗng và quyền đó tồn tại trong `ErpPermissions` | P0 |
| TC-P1 | `AgentPipeline` | Bước giả ghi thứ tự vào/ra: `Order` nhỏ ở ngoài (kiểm tra giả định ở §5) | P0 |
| TC-P2 | `AgentPipeline` | Cấu hình `MaximumIterationsPerRequest = 5` v.v. vẫn được áp dụng | P1 |
| TC-A1 | `AuditStep` | Mỗi lượt `RunAsync` ghi đúng 1 `AuditEntry` (sink giả) | P0 |
| TC-A2 | `AuditStep` | Mỗi lượt `RunStreamingAsync` ghi đúng 1 `AuditEntry` | P0 |
| TC-A3 | `AuditStep` | Khi streaming vẫn nhận được **nhiều hơn 1 update** (chứng minh không bị gom) và thời lượng ghi >= thời gian phát hết stream | P0 |
| TC-A4 | `AuditStep` | `IncludePrompt = false` thì `AuditEntry.Prompt == null` | P0 |
| TC-T1 | Telemetry | Chạy một lượt có tool, đếm span `chat` bằng `ActivityListener`: chỉ một lớp OTel (không gắn đôi) | P0 |
| TC-T2 | Telemetry | RBAC vẫn chạy **đúng một lần** cho mỗi lần gọi tool (phát hiện `FunctionInvokingChatClient` bị gắn đôi) | P0 |
| TC-T3 | Telemetry | `EnableSensitiveData = false`: span không chứa nội dung tin nhắn | P0 |
| TC-T4 | Telemetry | Khi RBAC chặn tool, span `execute_tool` vẫn xuất hiện (đã đo 2026-12-04) | P1 |
| TC-S1 | `StructuredOutputGuard` | `StructuredOutputRetries = 0`, model trả JSON hỏng: trả `Error`, client giả chỉ bị gọi **1 lần** | P0 |
| TC-S2 | `StructuredOutputGuard` | `StructuredOutputRetries = 1`, lần đầu hỏng lần hai đúng: thành công, `Attempts = 2`, tin phản hồi có nêu lỗi và **không** chứa chuỗi lỗi từ ERP | P0 |
| TC-S3 | `StructuredOutputGuard` | Hết lượt thử vẫn hỏng: trả `Error`, không ném exception | P0 |
| TC-S4 | `StructuredOutputGuard` | Validator trả lỗi nội dung (mã lạ, số âm, tập mã khác `ListLowStockAsync`): tính là lỗi | P0 |
| TC-S5 | `ErpReportService` | Vai trò thiếu `InventoryRead`: trả `Error`, client giả **không bị gọi lần nào** | P0 |
| TC-S6 | `ErpReportService` | Báo cáo dùng session riêng: lịch sử của `ErpAgentService` không bị thêm tin | P1 |
| TC-M1 | Luật duyệt | Chuyển 6 test của `ConditionalApprovalTests` sang `PurchaseRequestApproval`, kết quả giữ nguyên | P0 |
| TC-M2 | Hồi quy | Toàn bộ **139 test hiện có** xanh sau mỗi bước (sau khi sửa các lời gọi ở §3.3) | P0 |
| TC-L1 | Thủ công | Chạy CLI với Ollama thật: chữ vẫn chảy dần khi bật audit; tệp `logs/audit.jsonl` có đúng 1 dòng mỗi lần gọi agent (lượt có duyệt tool ghi cho 2 dòng) — **đạt 2026-12-04** (2 câu hỏi, 2 dòng) | P1 |
| TC-L2 | Thủ công | Báo cáo tồn thấp trên Ollama thật: ghi lại tỉ lệ thành công, đây là cơ sở chỉnh `StructuredOutputRetries` | P1 |

Khi một test fail, phân tích nguyên nhân: nếu do test sai thì sửa test; nếu do logic code sai thì dừng triển khai và báo lại (quy ước dự án).

---

## 11. Kế hoạch triển khai

Mỗi bước là **một commit nhỏ**, và **chạy `dotnet test code/ErpChatbot.sln` (hoặc `/dotnet-verify`) trước khi sang bước sau**. Bước nào làm hỏng test cũ thì dừng và xem lại thiết kế.

| Bước | Việc | Xong khi |
|---|---|---|
| 1 | Nâng `Microsoft.Agents.AI` 1.25.0 lên 1.28.0 (Agent.csproj), giữ `Microsoft.Extensions.AI` 10.11.0. Kiểm tra package có thật trên nguồn NuGet đang dùng | Build xanh, 139 test xanh, không có cảnh báo API đổi |
| 2 | `IErpTool`, 5 class tool, `ToolCatalog`; `RbacFunctionInvoker` tra quyền từ catalog; xóa `ErpTools.GetTools` và `ToolPermissions`; sửa các test ở §3.3 | TC-C1..C3, TC-R1..R3, TC-M2 xanh |
| 3 | `ApprovalContext`/`ApprovalDecision`, `PurchaseRequestApproval`; `ErpAgentService` dùng `catalog.PermissionOf/ApprovalOf`, bỏ `EvaluateRequiresApproval` và kiểm quyền viết cứng | TC-M1, mọi test duyệt cũ xanh |
| 4 | `AgentPipeline`, `IAgentStep`, `TelemetryStep`, `ErpTelemetry`; `ErpAgentService` dùng pipeline; thêm gói OpenTelemetry vào CLI | TC-P1, TC-P2, TC-T1..T4, TC-M2 xanh |
| 5 | `AuditStep`, `IAuditSink`, `AuditEntry`, `AuditOptions`, `FileAuditSink`; thêm `logs/` vào `.gitignore` | TC-A1..A4 xanh, TC-L1 thủ công |
| 6 | `StructuredResult`, `LowStockReport`, `StructuredOutputGuard`, `IErpReportService`/`ErpReportService`, `LlmOptions.StructuredOutputRetries` | TC-S1..S6 xanh |
| 7 | Đo lại trên Ollama thật (TC-L1, TC-L2), ghi kết quả vào báo cáo; chỉnh cấu hình theo kết quả | Có số liệu thật, ghi vào tài liệu báo cáo |

Sau bước 7, viết báo cáo công việc theo mẫu quy ước (mục A..F) và cập nhật `.planning/STATE.md`.

---

## 12. Cố ý chưa làm (vì mới có một thứ cắm)

| Thứ | Vì sao chưa | Khi nào làm |
|---|---|---|
| `IApprovalPolicy` thành interface riêng | Hiện chỉ có một tool ghi; delegate trên `IErpTool` đủ dùng | Khi có tool ghi thứ hai với trạng thái khác |
| `IChatClientStep` (middleware cấp chat client: che PII, giới hạn tần suất) | Chưa có thứ cắm nào chốt ở Ngày 3 | Khi cần che PII hoặc giới hạn tần suất |
| Tách provider LLM khỏi `switch` | AGENTS.md: v0.1 chỉ Ollama, provider khác phải bị từ chối rõ ràng | Khi có provider thứ hai |
| `AddAIAgent`/`WithAITool` của gói Hosting | Còn preview, API đổi theo bản | Khi Hosting ra bản GA, hoặc khi lên ASP.NET Core |
| Cấu hình thử lại riêng theo từng model | Một số duy nhất trong `Llm` là đủ | Khi chạy nhiều model cùng lúc |
| Gỡ `ChatReducer`, routing/failover | API thử nghiệm | Khi Microsoft bỏ nhãn experimental |
| Lưu lịch sử hội thoại (`ChatHistoryProvider`, session store) | Chưa có Web | Giai đoạn Web API |

---

## 13. Quyết định

### 13.1. Đã chốt (người dùng, 2026-12-03)
- **D1**: Structured output dùng khuôn chặt + tool lọc + code kiểm tra.
- **D2**: Vòng thử lại **tắt bằng cấu hình** (không xóa); cấu hình nằm trong mục `Llm`, cạnh `Temperature`.
- **D3**: Telemetry hai tầng (chat client nằm trong lớp gọi hàm cho `chat`/`execute_tool`; agent cho `invoke_agent`); `EnableSensitiveData = false`; thêm metric token. *(Sửa 2026-12-04 sau khi đo: bản gốc "chỉ gắn ở agent" cho ra 1 span `chat` cho cả vòng tool và không có `execute_tool`.)*
- **D4**: Audit không được phá streaming.
- **D5**: Tool và middleware đăng ký qua DI (`IErpTool`, `IAgentStep`), bỏ bảng `ToolPermissions` và luật duyệt viết cứng.
- **D6**: Nâng MAF 1.25.0 lên 1.28.0; giữ MEAI 10.11.0.
- **D7**: Không dùng API experimental/preview cho phần lõi.

### 13.2. Mặc định tạm chọn, chờ người dùng xác nhận
- **D-A**: Audit **không** ghi nội dung câu hỏi (`IncludePrompt = false`).
- **D-B**: Báo cáo "tồn dưới ngưỡng" vẫn đi qua model (để học structured output), dù về mặt kỹ thuật có thể gọi thẳng ERP (§7.5).
- **D-C**: Nơi ghi audit là tệp JSON Lines `logs/audit.jsonl` (`FileAuditSink`).

---

## 14. Rủi ro & điểm chưa kiểm chứng

| # | Rủi ro / điều chưa biết | Giảm thiểu |
|---|---|---|
| R1 | `ChatClientAgent` có gắn thêm `FunctionInvokingChatClient` khi client đã có sẵn không (nhật ký 2026-10-29 đã ghi nghi ngờ) | **Đã xác minh 2026-12-04**: TC-T2 (`RbacRunsExactlyOncePerToolCall`) và test RBAC chặn (`Build_RbacBlocksToolBeforeItRuns_WhenUserLacksPermission`) đều đạt, không gắn đôi |
| R2 | Thứ tự lớp trong `AIAgentBuilder` (lớp `Use` đầu tiên là ngoài cùng?) | **Đã xác minh**: `Order` nhỏ nằm ngoài (TC-P1 đạt, log `in:A,in:B,out:B,out:A`) |
| R3 | `Use(sharedFunc)` đo thời lượng đúng khi streaming? | **Không còn áp dụng**: audit dùng `runFunc` + `runStreamingFunc`; TC-A3 đạt (ngưỡng `DurationMs >= 40` vì `ScriptedChatClient` chỉ trễ giữa các update, không trễ trước update đầu) |
| R4 | `RunAsync<T>` có ghi đè `ResponseFormat` do mình đặt không | **Đã xác minh một phần**: `RunAsync<T>` đọc được JSON từ `TextContent` của client giả; JSON hỏng ném `JsonException` ngay tại `RunAsync<T>`; chưa kiểm với Ollama thật ngoài bài đo `ReportLiveTests` |
| R5 | Nâng MAF 1.28.0 có đổi hành vi (approval đã đổi từ 1.22/1.23, hosting và tên span workflow đổi ở 1.28) | Bước 1 tách riêng, chạy đủ 139 test; đọc release notes `dotnet-1.26.0`..`1.28.0` |
| R6 | Chữ ký chính xác của các overload `AIAgentBuilder.Use(...)`/`UseOpenTelemetry(...)` lấy từ PDF và XML docs, chưa biên dịch thử | Xác minh khi làm bước 4 qua Context7 hoặc XML docs trong gói |
| R7 | Đổi hàm khởi tạo `ErpAgentService` ảnh hưởng 16 + 8 + 4 + 6 lời gọi trong test (§3.3) | Hàm dựng dùng chung trong project test; sửa máy móc, chạy test sau mỗi bước |
| R8 | JSON bị cắt do `MaxOutputTokens = 600` | Luôn bắt lỗi đọc JSON; chưa đo (§7.3) |
| R9 | Phép đo §7.4 chỉ có 8 mẫu/cách và chưa qua MAF | TC-L2 đo lại trên đường chạy thật |
| R10 | Tên thuộc tính `gen_ai.*` còn experimental | Không cứng hóa vào dashboard hay test |
| R11 | Exporter console làm bẩn cửa sổ chat | Mặc định tắt, bật bằng `OTEL_CONSOLE=1` |
| R12 | Tệp audit có thể chứa dữ liệu nhạy cảm nếu bật `IncludePrompt` | Mặc định tắt; `logs/` đã `.gitignore`; không bật ngoài môi trường dev |
| R13 | `dotnet build`/`dotnet test` thỉnh thoảng sập với `Fatal error. Internal CLR error (0x80131506)` ở tầng host .NET (khoảng 3 trong ~25 lần chạy ngày 2026-12-04), không liên quan code | Build/test lại; kiểm có dòng "Build succeeded" trước khi tin số test (`--no-build` sẽ chạy bản cũ). Nếu CI lặp lại cần điều tra riêng |
| R14 | Lệnh `dotnet build ... \| grep` treo vì MSBuild node reuse giữ ống đầu ra | Dùng `-nodeReuse:false` và ghi output ra file (xem memory `dotnet-build-pipe-hang`) |

---

## 15. Nguồn

Tài liệu Microsoft (agent research đọc ngày 2026-12-03):
- Agent Framework — Middleware (ms.date 22/10/2026): https://learn.microsoft.com/en-us/agent-framework/agents/middleware/
- Agent Framework — Structured outputs (03/11/2026): https://learn.microsoft.com/en-us/agent-framework/agents/structured-outputs
- Agent Framework — Observability (10/11/2026): https://learn.microsoft.com/en-us/agent-framework/agents/observability
- Agent Framework — Tool approval (01/11/2026): https://learn.microsoft.com/en-us/agent-framework/agents/tools/tool-approval
- Agent Framework — Middleware termination/guardrails (25/08/2026): https://learn.microsoft.com/en-us/agent-framework/concepts/agents/middleware/termination
- Microsoft.Extensions.AI — Use the IChatClient interface (19/08/2026): https://learn.microsoft.com/en-us/dotnet/ai/ichatclient
- Ollama provider cho Agent Framework (02/12/2026): https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/model-providers/ollama
- PR #6667 (OTel phải nằm dưới FICC): https://github.com/microsoft/agent-framework/pull/6667
- Release notes `dotnet-1.22.0`..`dotnet-1.28.0`: https://github.com/microsoft/agent-framework/releases
- Phiên bản NuGet (kiểm 2026-12-03): Microsoft.Agents.AI 1.28.0 (06/11/2026), Microsoft.Extensions.AI 11.0.1 và 10.11.1, Microsoft.Agents.AI.Hosting 1.28.0-preview.261106.1, OllamaSharp 5.5.2; MAF 1.28.0 phụ thuộc MEAI 10.11.0 theo nuspec.

**Chưa xác minh** (agent nghiên cứu ghi rõ): span `execute_tool` khi middleware chặn tool; `ChatClientAgent` có bọc thêm FICC không; Agent Hooks có cho C# không; Harness có tương thích với `FunctionInvoker` RBAC không; MEAI 11.x có thay đổi breaking nào; nội dung các trang Purview, Evaluation, Context Providers (chỉ thấy tên trong mục lục).

**Về "các hệ thống lớn"**: tài liệu này chỉ đối chiếu với tài liệu và mã nguồn Microsoft. Chưa nghiên cứu cách các hệ thống khác thiết kế.
