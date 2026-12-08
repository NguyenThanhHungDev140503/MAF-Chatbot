# Ngày 3 — Middleware, OpenTelemetry, Structured Output theo OCP: Kế hoạch triển khai

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Tool, middleware agent, audit, telemetry và structured output đều thêm được bằng file mới + một dòng đăng ký ở CLI, không sửa `ErpAgentService`.

**Architecture:** Tách `BuildAgent` thành `ToolCatalog` (tool tự khai báo quyền và luật duyệt) và `AgentPipeline` (dựng dây chuyền, xếp `IAgentStep` theo `Order`). `IErpAgentService` giữ nguyên. Audit và telemetry là hai `IAgentStep`; structured output là `StructuredOutputGuard` sau `IErpReportService`.

**Tech Stack:** .NET 10, Microsoft.Agents.AI 1.28.0, Microsoft.Extensions.AI 10.11.0, OllamaSharp 5.5.0, OpenTelemetry 1.20.1 (chỉ ở CLI), xUnit + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-12-03-day-03-middleware-otel-structured-output-design.md` (đọc cùng plan này; mã `TC-*`, `D*`, `R*` trong plan trỏ về spec).

## Global Constraints

- Phụ thuộc: **Core ← Infrastructure, Agent; Agent không phụ thuộc Infrastructure; CLI là composition root.** Core không tham chiếu `Microsoft.Agents.AI` (chỉ `Microsoft.Extensions.AI.Abstractions` 10.11.0), nên `IAgentStep` và `IErpTool` nằm ở **Agent**.
- Phiên bản: `Microsoft.Agents.AI` **1.28.0**; **giữ** `Microsoft.Extensions.AI` **10.11.0** (không lên 11.x). Gói OpenTelemetry chỉ thêm vào `ErpChatbot.Cli.csproj`, không vào Agent.
- Không dùng API experimental/preview cho phần lõi (chat reducer, routing, gói Hosting, ctor `OpenTelemetryAgent` nhãn `MAAI001`).
- `IErpAgentService` giữ đúng 3 hàm; `IErpAgentService` và `AgentPipeline` đăng ký **Scoped**.
- Fail-secure: tool không có trong catalog → `ToolSecurityError("PermissionDenied", ...)`. Kiểm quyền **trước** bước duyệt. Không dùng `context.Terminate`. `IncludeDetailedErrors = false`. `MaximumIterationsPerRequest = 5`, `MaximumConsecutiveErrorsPerRequest = 2`, `AllowConcurrentInvocation = false`.
- `EnableSensitiveData = false` cố định; exporter console của OpenTelemetry mặc định **tắt** (bật bằng `OTEL_CONSOLE=1`); OTLP chỉ khi có `OTEL_EXPORTER_OTLP_ENDPOINT`.
- Audit mặc định không ghi nội dung câu hỏi (`Audit:IncludePrompt = false`); file `logs/audit.jsonl`; thêm `logs/` vào `.gitignore`.
- `Llm:StructuredOutputRetries` mặc định **0** (tắt). Tin phản hồi lỗi cho model **chỉ** chứa lỗi hình dạng JSON hoặc câu lỗi do validator của mình viết; **không bao giờ** chứa lỗi thô từ ERP/database.
- `appsettings.Local.json` chứa secret, bị hook chặn sửa; không đọc ra màn hình.
- Quy trình: sau **mỗi task** chạy `dotnet test code/ErpChatbot.sln` từ thư mục gốc repo (hoặc `/dotnet-verify`), kết quả 0 failed mới sang task sau. Test fail do test sai thì sửa test; do logic sai thì dừng và báo người dùng. Sửa code nên đi qua workflow GSD; GSD chưa cài đủ trên máy này, nếu vẫn chưa có thì xin người dùng xác nhận trước khi sửa.
- Mỗi commit kết thúc bằng dòng `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Review Focus

Các tình huống spec ngầm đòi nhưng không task nào của spec gốc kiểm; mỗi dòng đã có test ở task chủ (ghi trong ngoặc).

1. Nơi ghi audit lỗi (đĩa đầy, thiếu quyền ghi file): lượt chat vẫn trả lời bình thường, không văng lỗi ra người dùng (Task 5).
2. Người dùng bấm Ctrl+C giữa lúc streaming: vẫn ghi đúng 1 dòng audit với `Success = false`, không mất dòng (Task 5).
3. Nhiều lượt ghi audit cùng lúc, nội dung chứa dấu `"` và xuống dòng: file vẫn đúng 1 dòng JSON hợp lệ cho mỗi lượt, không lẫn dòng (Task 5).
4. Không có mặt hàng nào dưới ngưỡng: `{"items":[]}` là kết quả **hợp lệ**, không bị coi là lỗi (Task 6).
5. Ngưỡng báo cáo `<= 0`: trả lỗi ngay, không gọi model (Task 6).

---

## Cấu trúc file

| File | Việc |
|---|---|
| `code/src/ErpChatbot.Agent/Tools/ApprovalDecision.cs` (mới) | `ApprovalContext`, `ApprovalDecision` |
| `code/src/ErpChatbot.Agent/Tools/PurchaseRequestApproval.cs` (mới) | Luật duyệt phiếu mua hàng |
| `code/src/ErpChatbot.Agent/Tools/IErpTool.cs`, `ToolCatalog.cs`, 5 file `*Tool.cs` (mới) | Chỗ cắm tool và danh mục |
| `code/src/ErpChatbot.Agent/Tools/ErpTools.cs` (xóa) | Thay bằng 5 class tool |
| `code/src/ErpChatbot.Agent/Security/RbacFunctionInvoker.cs` | Tra quyền từ catalog |
| `code/src/ErpChatbot.Agent/Pipeline/IAgentStep.cs`, `TelemetryStep.cs`, `AuditStep.cs` (mới) | Chỗ cắm middleware agent |
| `code/src/ErpChatbot.Agent/Services/AgentPipeline.cs` (mới) | Dựng agent |
| `code/src/ErpChatbot.Agent/Services/StructuredOutputGuard.cs`, `ErpReportService.cs` (mới) | Structured output |
| `code/src/ErpChatbot.Agent/Services/ErpAgentService.cs` | Dùng catalog và pipeline |
| `code/src/ErpChatbot.Core/Models/` : `ErpTelemetry.cs`, `AuditEntry.cs`, `AuditOptions.cs`, `StructuredResult.cs`, `LowStockReport.cs`, `LlmOptions.cs` (sửa) | Mô hình dùng chung |
| `code/src/ErpChatbot.Core/Interfaces/` : `IAuditSink.cs`, `IErpReportService.cs` | Hợp đồng |
| `code/src/ErpChatbot.Infrastructure/Services/FileAuditSink.cs` (mới) | Ghi audit JSON Lines |
| `code/src/ErpChatbot.Cli/Program.cs`, `ErpChatbot.Cli.csproj`, `appsettings.json`, `.gitignore` | Đăng ký DI, OpenTelemetry SDK, cấu hình |
| `code/tests/ErpChatbot.Tests/Agent/TestSupport/` : `TestToolCatalog.cs`, `TestAgentFactory.cs`, `ScriptedChatClient.cs`, `InMemoryAuditSink.cs`, `DenyAllUserContext.cs`, `LiveFactAttribute.cs` | Công cụ dùng chung cho test |

---

### Task 1: Nâng Microsoft.Agents.AI lên 1.28.0

**Files:**
- Modify: `code/src/ErpChatbot.Agent/ErpChatbot.Agent.csproj:8`, `code/tests/ErpChatbot.Tests/ErpChatbot.Tests.csproj` (dòng `Microsoft.Agents.AI`), `AGENTS.md` (hàng `Microsoft.Agents.AI` trong bảng Technology Stack)

**Interfaces:**
- Produces: toàn bộ solution build với MAF 1.28.0; số test baseline (ghi lại ở step 1) là mốc cho mọi task sau.

- [ ] **Step 1: Ghi baseline.** Chạy `dotnet test code/ErpChatbot.sln`. Expected: 0 failed; ghi lại số passed (`N` bên dưới; ghi chú gần nhất là 139).
- [ ] **Step 2: Đọc release notes.** Chạy `gh release view dotnet-1.28.0 -R microsoft/agent-framework` và các bản `dotnet-1.26.0`, `dotnet-1.27.0`; liệt kê mục BREAKING liên quan approval, function invocation, OpenTelemetry vào mô tả commit (nếu tag có tên khác, dùng `gh release list -R microsoft/agent-framework`).
- [ ] **Step 3: Đổi `Version="1.25.0"` thành `"1.28.0"` ở hai file `.csproj`**, không đổi gói nào khác. Sửa hàng `Microsoft.Agents.AI` trong `AGENTS.md` cho khớp.
- [ ] **Step 4: Chạy `dotnet restore code/ErpChatbot.sln && dotnet test code/ErpChatbot.sln`.** Expected: build 0 error, passed = `N`, 0 failed. Nếu có test fail hoặc lỗi biên dịch do API đổi: **dừng, báo người dùng** (đây là rủi ro R5), không tự sửa lan sang code khác.
- [ ] **Step 5: Commit** `chore(deps): bump Microsoft.Agents.AI 1.25.0 -> 1.28.0` (nêu số test và các mục BREAKING đã đọc).

---

### Task 2: Luật duyệt phiếu mua hàng (hàm thuần)

**Files:**
- Create: `code/src/ErpChatbot.Agent/Tools/ApprovalDecision.cs`, `code/src/ErpChatbot.Agent/Tools/PurchaseRequestApproval.cs`
- Test: `code/tests/ErpChatbot.Tests/Agent/PurchaseRequestApprovalTests.cs`

**Interfaces:**
- Produces (namespace `ErpChatbot.Agent.Tools`):
  - `public sealed record ApprovalContext(string ToolName, IReadOnlyDictionary<string, object?> Arguments, int TurnQuantity, int Threshold);`
  - `public abstract record ApprovalDecision` với ba record lồng nhau: `Auto`, `Ask(string Message)`, `Deny(string Reason)`.
  - `public static class PurchaseRequestApproval { public static ApprovalDecision Evaluate(ApprovalContext ctx); }`
- `ErpAgentService.EvaluateRequiresApproval` và `ConditionalApprovalTests` **chưa đụng** (xóa ở Task 3).

- [ ] **Step 1: Viết test (thất bại).** Lớp `PurchaseRequestApprovalTests`, helper `Ctx(int qty, int turn = 0, int threshold = 50)` dựng `ApprovalContext("create_purchase_request", {["quantity"]=qty}, turn, threshold)`:
  - `Evaluate_NonPositiveQuantity_Denies` (Theory −5, 0): `BeOfType<ApprovalDecision.Deny>()` và `Reason` chứa `"số nguyên dương"`.
  - `Evaluate_MissingOrUnparsableQuantity_Denies`: `Arguments` rỗng, và `["quantity"]="abc"` đều `Deny`.
  - `Evaluate_DefaultThresholdZero_AlwaysAsks` (Theory 1, 20; `threshold: ErpOptions.DefaultAutoApproveQuantityThreshold`): `Ask`.
  - `Evaluate_Threshold50_Boundaries` (Theory 10→Auto, 50→Auto, 51→Ask, 100→Ask).
  - `Evaluate_Threshold10_Boundaries` (10→Auto, 11→Ask).
  - `Evaluate_CumulativeTurnQuantity`: `Ctx(30, turn 0)`→`Auto`; `Ctx(25, turn 30)`→`Ask` và `Ask.Message` chứa `"cộng dồn lượt: 55"`.
- [ ] **Step 2: Chạy** `dotnet test code/ErpChatbot.sln --filter FullyQualifiedName~PurchaseRequestApprovalTests`. Expected: lỗi biên dịch (kiểu chưa có).
- [ ] **Step 3: Cài đặt** hai file theo signature trên. Hành vi lấy đúng `ErpAgentService.cs:66-80,205-221` hiện có: `quantity` đọc từ `Arguments["quantity"]` bằng `int.TryParse(obj?.ToString())`; `<= 0` hoặc không đọc được → `Deny("Số lượng đề xuất mua hàng phải là số nguyên dương (> 0).")`; `TurnQuantity + quantity > Threshold` → `Ask($"Yêu cầu phê duyệt thực thi '{ctx.ToolName}' (Số lượng: {qty}, cộng dồn lượt: {ctx.TurnQuantity + qty})")`; còn lại `Auto`.
- [ ] **Step 4: Chạy toàn solution** `dotnet test code/ErpChatbot.sln`. Expected: passed = `N` + test mới, 0 failed.
- [ ] **Step 5: Commit** `feat(day-03): extract purchase-request approval rule as pure function`.

---

### Task 3: `IErpTool`, `ToolCatalog`, RBAC theo catalog, `ErpAgentService` dùng catalog

**Files:**
- Create: `Agent/Tools/IErpTool.cs`, `Agent/Tools/ToolCatalog.cs`, `Agent/Tools/GetStockTool.cs`, `ListLowStockTool.cs`, `GetOrderStatusTool.cs`, `GetCustomerDebtTool.cs`, `CreatePurchaseRequestTool.cs` (tất cả dưới `code/src/ErpChatbot.Agent/`)
- Delete: `Agent/Tools/ErpTools.cs`, `code/tests/ErpChatbot.Tests/Agent/ConditionalApprovalTests.cs`
- Modify: `Agent/Security/RbacFunctionInvoker.cs`, `Agent/Services/ErpAgentService.cs`, `code/src/ErpChatbot.Cli/Program.cs`
- Create (test): `Agent/TestSupport/TestToolCatalog.cs`, `Agent/TestSupport/TestAgentFactory.cs`, `Agent/ToolCatalogTests.cs`
- Modify (test): `Agent/RbacFunctionInvokerTests.cs`, `Agent/ErpToolsTests.cs`, `Agent/ToolEventsFromStreamSpikeTests.cs`, `Agent/ErpAgentServiceTests.cs` (14 chỗ `new ErpAgentService(`), `Cli/CliCommandHandlerTests.cs` (2 chỗ)
- Sửa tham chiếu cũ: `grep -rn "ToolPermissions\|ErpTools" .claude docs/superpowers` và cập nhật các chỗ nhắc tới (ví dụ skill `rbac-tool-checklist`) thành `IErpTool.Permission`.

**Interfaces:**
- Consumes: `ApprovalContext`, `ApprovalDecision`, `PurchaseRequestApproval.Evaluate` (Task 2).
- Produces:
  - `public interface IErpTool { AIFunction Function { get; } string Permission { get; } Func<ApprovalContext, ApprovalDecision>? Approval { get; } }`
  - `public sealed class ToolCatalog { public ToolCatalog(IEnumerable<IErpTool> tools); public IList<AITool> Tools { get; } public string? PermissionOf(string toolName); public Func<ApprovalContext, ApprovalDecision>? ApprovalOf(string toolName); }`
  - `RbacFunctionInvoker.CreateInvoker(IUserContext userContext, ToolCatalog catalog, ILogger? logger = null)` (bỏ `ToolPermissions`).
  - `ErpAgentService(IChatClient chatClient, ToolCatalog catalog, IUserContext userContext, IOptions<ErpOptions> erpOptions, ILogger<ErpAgentService>? logger = null)`.
  - Test: `TestToolCatalog.AllTools(IErpDataService erp): IReadOnlyList<IErpTool>`, `TestToolCatalog.Default(IErpDataService erp): ToolCatalog`, `TestAgentFactory.Create(IChatClient chat, IErpDataService erp, IUserContext user, IOptions<ErpOptions> opts): ErpAgentService`.

- [ ] **Step 1: Viết `ToolCatalogTests` (thất bại)** với `IErpTool` giả (record nhỏ trong file test) và catalog thật:
  - `Constructor_DuplicateNamesIgnoringCase_Throws`: hai tool tên `get_stock` và `GET_STOCK` → `ArgumentException` có chứa `"get_stock"` (TC-C1).
  - `Tools_WrapsApprovalRequiredOnlyForToolsWithApproval`: tool không `Approval` → `NotBeOfType<ApprovalRequiredAIFunction>()`; tool có `Approval` → `BeOfType<ApprovalRequiredAIFunction>()` (TC-C2).
  - `PermissionOf_UnknownName_ReturnsNull` và `PermissionOf_IsCaseInsensitive` (`"GET_STOCK"` → `ErpPermissions.InventoryRead`) (TC-C3).
  - `RegisteredTools_EveryPermissionExistsInErpPermissions` (TC-R3): với `TestToolCatalog.AllTools(new InMemoryErpDataService())`, mỗi `Permission` thuộc tập hằng của `ErpPermissions` (lấy bằng reflection `GetFields().Select(f => f.GetRawConstantValue())`), và `Function.Name` không rỗng.
  - `RegisteredTools_NamesMatchExpectedFive`: tên = `get_stock, list_low_stock, get_order_status, get_customer_debt, create_purchase_request` (thay thế TC03 cũ).
- [ ] **Step 2: Chạy** `dotnet test code/ErpChatbot.sln --filter FullyQualifiedName~ToolCatalogTests`. Expected: lỗi biên dịch.
- [ ] **Step 3: Cài đặt `IErpTool`, `ToolCatalog` và 5 class tool.** Mỗi class nhận `IErpDataService` qua primary constructor; thân `AIFunction` chuyển nguyên từ `ErpTools.cs:15-51` (giữ nguyên `Description`, tên tool, và định dạng tiền `"#,##0.##"` vi-VN của `get_customer_debt`). `Permission`: `get_stock`, `list_low_stock` → `InventoryRead`; `get_order_status` → `OrdersRead`; `get_customer_debt` → `DebtRead`; `create_purchase_request` → `PurchaseRequestCreate`, và chỉ tool này có `Approval => PurchaseRequestApproval.Evaluate`. `ToolCatalog`: ném `ArgumentException` khi trùng tên (so sánh `StringComparer.OrdinalIgnoreCase`); tool có `Approval != null` được bọc `new ApprovalRequiredAIFunction(fn)`.
- [ ] **Step 4: Viết công cụ test dùng chung.** `TestToolCatalog.AllTools` liệt kê đúng 5 tool trên; `TestAgentFactory.Create` gọi `new ErpAgentService(chat, TestToolCatalog.Default(erp), user, opts)`.
- [ ] **Step 5: Sửa `RbacFunctionInvoker`.** Chữ ký mới ở trên; quyền lấy từ `catalog.PermissionOf(toolName)`; tên không có trong catalog → giữ nguyên thông điệp fail-secure cũ (`RbacFunctionInvoker.cs:35-36`); các nhánh khác (thiếu quyền → `ToolSecurityError`, lỗi tool → `logger?.LogError` rồi ném lại) giữ nguyên. Xóa `ToolPermissions`.
- [ ] **Step 6: Sửa `ErpAgentService`** theo ctor mới. `BuildAgent` dùng `catalog.Tools` và `CreateInvoker(_userContext, _catalog, _logger)`. Trong vòng duyệt (`:163-243`): (a) `var permission = _catalog.PermissionOf(toolName)`; `null` hoặc `!_userContext.HasPermission(permission)` → từ chối ngay, event `AgentToolExecutionEvent(..., Error: $"Từ chối: Tài khoản '{username}' không có quyền '{permission}'.")` (giữ tiền tố đang được test ở `ErpAgentServiceTests.cs:572`); (b) `var policy = _catalog.ApprovalOf(toolName)`; `null` coi như `Ask`; `Deny r` → event `Error = "Từ chối: " + r.Reason`, `rejectReason = r.Reason`; `Auto` → duyệt, cộng `requestedQty` vào `turnCumulativePrQuantity`; `Ask m` → phát `AgentApprovalRequiredEvent(toolName, argsDict, m.Message)` rồi gọi `approvalHandler` như cũ. Xóa nhánh `requestedQty <= 0` riêng và hàm `EvaluateRequiresApproval`. `// shortcut: service vẫn đọc tham số "quantity" để cộng dồn TurnQuantity; tổng quát hóa khi có tool ghi thứ hai khác kiểu.`
- [ ] **Step 7: Sửa test cũ.** `RbacFunctionInvokerTests`: mọi lời gọi `CreateInvoker(x)` thành `CreateInvoker(x, TestToolCatalog.Default(new InMemoryErpDataService()))` (giữ tham số `logger` nếu có); dòng 136 dùng `catalog.PermissionOf(toolName)`; xóa `TC03_ToolPermissions_KeysMatchRegisteredToolNames` (đã thay bằng `RegisteredTools_NamesMatchExpectedFive`). `ErpToolsTests`, `ToolEventsFromStreamSpikeTests`: thay `ErpTools.GetTools(erp)` bằng `TestToolCatalog.Default(erp).Tools`. 16 chỗ `new ErpAgentService(a, b, c, d)` thành `TestAgentFactory.Create(a, b, c, d)`.
- [ ] **Step 8: Đăng ký ở `Program.cs`:** 5 dòng `services.AddSingleton<IErpTool, ...Tool>();` và `services.AddSingleton<ToolCatalog>();`; xóa tham chiếu `ErpTools`.
- [ ] **Step 9: Chạy** `dotnet build code/ErpChatbot.sln && dotnet test code/ErpChatbot.sln`. Expected: 0 failed; số passed = `N` − (12 case của `ConditionalApprovalTests` đã xóa) − 1 (TC03) + test mới. TC-M2 đạt khi mọi test cũ còn lại xanh.
- [ ] **Step 10: Commit** `refactor(day-03): tools declare permission and approval via IErpTool + ToolCatalog`.

---

### Task 4: `AgentPipeline`, `IAgentStep`, `TelemetryStep`, OpenTelemetry ở CLI

**Files:**
- Create: `Agent/Pipeline/IAgentStep.cs`, `Agent/Pipeline/TelemetryStep.cs`, `Agent/Services/AgentPipeline.cs`, `Core/Models/ErpTelemetry.cs`
- Modify: `Agent/Services/ErpAgentService.cs`, `Cli/Program.cs`, `Cli/ErpChatbot.Cli.csproj`
- Create (test): `Agent/TestSupport/ScriptedChatClient.cs` (chuyển từ lớp lồng trong `ToolEventsFromStreamSpikeTests.cs:32`), `Agent/AgentPipelineTests.cs`, `Agent/TelemetryTests.cs`
- Modify (test): `Agent/ToolEventsFromStreamSpikeTests.cs` (dùng lớp chuyển ra), `Agent/TestSupport/TestAgentFactory.cs`

**Interfaces:**
- Consumes: `ToolCatalog`, `RbacFunctionInvoker.CreateInvoker(..., catalog, logger)` (Task 3).
- Produces:
  - `public interface IAgentStep { int Order { get; } AIAgentBuilder Apply(AIAgentBuilder builder); }`
  - `public sealed class AgentPipeline { public AgentPipeline(IChatClient baseClient, ToolCatalog catalog, IUserContext user, IEnumerable<IAgentStep> steps, IOptions<ErpOptions> options, ILogger<AgentPipeline>? logger = null); public AIAgent Build(); }`
  - `public static class ErpTelemetry { public const string SourceName = "ErpChatbot"; }` (Core, namespace `ErpChatbot.Core.Models`)
  - `ErpAgentService(AgentPipeline pipeline, ToolCatalog catalog, IUserContext userContext, IOptions<ErpOptions> erpOptions)`; `ResetSessionAsync` gọi `_pipeline.Build()`.
  - Test: `ScriptedChatClient` (`public sealed`, ctor `params AIContent[][] turns`, thêm `public TimeSpan DelayBetweenUpdates { get; init; }`, `public List<IReadOnlyList<ChatMessage>> ReceivedMessages { get; }`, giữ `ModelCalls`, `OneUpdatePerTurn`; **`GetResponseAsync` cài bằng cách gom `GetStreamingResponseAsync(...).ToChatResponseAsync()`** thay vì ném `NotImplementedException`); `TestAgentFactory.Create(..., IEnumerable<IAgentStep>? steps = null)`.

- [ ] **Step 1: Chuyển `ScriptedChatClient` ra `TestSupport`** theo mô tả trên, sửa `ToolEventsFromStreamSpikeTests` dùng bản chung; chạy toàn solution, Expected: số passed không đổi.
- [ ] **Step 2: Viết test (thất bại).**
  - `AgentPipelineTests.Build_AppliesStepsByOrder_LowerOrderIsOuter` (TC-P1): hai `IAgentStep` giả `RecordingStep("A", Order 100)` và `RecordingStep("B", Order 200)` đăng ký theo thứ tự ngược (B rồi A); mỗi step dùng `builder.Use(runFunc: ..., runStreamingFunc: null)` ghi `"in:X"` trước và `"out:X"` sau khi gọi `inner.RunAsync`; chạy `pipeline.Build().RunAsync("hi")` với `ScriptedChatClient(new TextContent("ok"))`; assert log `== ["in:A","in:B","out:B","out:A"]`.
  - `AgentPipelineTests.Build_StopsToolLoopWithinFiveIterations` (TC-P2): client có 8 lượt đều `FunctionCallContent("c{i}", "get_stock", {productCode="SP-001"})`; tool `get_stock` thay bằng bản đếm lần chạy; assert `count` trong khoảng `BeInRange(2, 5)` và chạy xong không treo.
  - `TelemetryTests` (dùng `ActivityListener` với `ShouldListenTo = _ => true`, gom mọi `Activity` kết thúc; `TelemetryStep` đăng ký trong pipeline):
    - `OneChatSpanPerModelCall` (TC-T1): kịch bản 1 lượt gọi `get_stock` + 1 lượt text; assert, đếm theo `DisplayName` (không phải `OperationName`, vì span `invoke_agent` cũng có `OperationName == "chat"`): số span `chat` == `client.ModelCalls`, `invoke_agent` == 1, `execute_tool get_stock` == 1.
    - `RbacRunsExactlyOncePerToolCall` (TC-T2): tool đếm; kịch bản 1 lượt gọi tool; assert `count == 1`.
    - `SensitiveContentNotCapturedByDefault` (TC-T3): prompt chứa `"SECRET-123"`; assert không activity nào có tag value chứa chuỗi đó.
    - `BlockedToolSpan_Characterization` (TC-T4): người dùng `sales_user` gọi `get_customer_debt`; assert chạy hoàn tất và kết quả tool là `ToolSecurityError`; ghi danh sách `OperationName` ra `ITestOutputHelper` và assert có span `execute_tool get_customer_debt` (đã đo: RBAC chặn thì span vẫn xuất hiện).
- [ ] **Step 3: Chạy** `dotnet test code/ErpChatbot.sln --filter "FullyQualifiedName~AgentPipelineTests|FullyQualifiedName~TelemetryTests"`. Expected: lỗi biên dịch.
- [ ] **Step 4: Cài đặt `AgentPipeline.Build()`.** Dựng như `ErpAgentService.cs:43-64` hiện tại (cùng các giá trị `UseFunctionInvocation`), rồi `.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)` đặt **sau** `UseFunctionInvocation` (nằm trong; đo thật 2026-12-04: thiếu bước này thì chỉ có 1 span `chat` cho cả vòng tool và không có `execute_tool`), `AsAIAgent(instructions: options.Value.Instructions, name: options.Value.AssistantName, tools: catalog.Tools)`, rồi `.AsBuilder()`, áp từng step theo `Order` tăng dần, `Build()`. **Nếu TC-P1 cho thứ tự đảo (step `Use` đầu tiên không phải lớp ngoài cùng), đổi hướng sắp xếp rồi ghi nhận vào spec §5 và rủi ro R2.** Cài `IAgentStep`, `ErpTelemetry`, `TelemetryStep` (`Order => 200`, `builder.UseOpenTelemetry(sourceName: ErpTelemetry.SourceName, configure: o => o.EnableSensitiveData = false)`). Xác minh chữ ký overload thật bằng Context7 hoặc XML docs của gói 1.28.0 trước khi viết (rủi ro R6).
- [ ] **Step 5: Sửa `ErpAgentService`** theo ctor mới; cập nhật `TestAgentFactory` để dựng `new AgentPipeline(chat, catalog, user, steps ?? [], opts)`; cập nhật `Program.cs`: `AddSingleton<IAgentStep, TelemetryStep>()`, `AddScoped<AgentPipeline>()`.
- [ ] **Step 6: OpenTelemetry SDK ở CLI.** Thêm vào `Cli.csproj` `OpenTelemetry`, `OpenTelemetry.Exporter.Console`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` bản `1.20.1` (nếu restore không tìm thấy thì dùng bản ổn định gần nhất và ghi lại). Trong `Program.cs` dựng `Sdk.CreateTracerProviderBuilder().AddSource(ErpTelemetry.SourceName)` + `AddOtlpExporter()` chỉ khi có `OTEL_EXPORTER_OTLP_ENDPOINT` + `AddConsoleExporter()` chỉ khi `OTEL_CONSOLE=1`, và `Sdk.CreateMeterProviderBuilder().AddMeter(ErpTelemetry.SourceName)`; cả hai bọc `using` sống tới cuối chương trình.
- [ ] **Step 7: Chạy** `dotnet test code/ErpChatbot.sln`. Expected: 0 failed. Nếu TC-T1 hoặc TC-T2 fail (span `chat` bị đôi hoặc RBAC chạy hai lần, rủi ro R1), **dừng và báo người dùng**, kèm số liệu đếm được.
- [ ] **Step 8: Kiểm tra tay (TC-L1 phần telemetry).** `OTEL_CONSOLE=1 dotnet run --project code/src/ErpChatbot.Cli`, hỏi "Tồn kho SP-001?". Expected: có dòng span `invoke_agent`, `chat`, `execute_tool`; không đặt `OTEL_CONSOLE` thì cửa sổ chat không in span.
- [ ] **Step 9: Cập nhật spec §2 dòng 8** bằng kết quả TC-T4 (có hay không span `execute_tool` khi RBAC chặn). Commit `feat(day-03): AgentPipeline + IAgentStep + TelemetryStep, OTel SDK in CLI`.

---

### Task 5: Audit (`AuditStep`, `IAuditSink`, `FileAuditSink`)

**Files:**
- Create: `Core/Models/AuditEntry.cs`, `Core/Models/AuditOptions.cs`, `Core/Interfaces/IAuditSink.cs`, `Agent/Pipeline/AuditStep.cs`, `Infrastructure/Services/FileAuditSink.cs`
- Modify: `Cli/Program.cs`, `Cli/appsettings.json`, `.gitignore`
- Create (test): `Agent/TestSupport/InMemoryAuditSink.cs`, `Agent/AuditStepTests.cs`, `Infrastructure/FileAuditSinkTests.cs`

**Interfaces:**
- Consumes: `IAgentStep`, `AgentPipeline` (dựng trực tiếp trong test, truyền `steps`), `ScriptedChatClient` (Task 4).
- Produces:
  - `public interface IAuditSink { void Record(AuditEntry entry); }`
  - `public sealed record AuditEntry(DateTimeOffset At, string User, string Operation, long DurationMs, bool Success, string? Prompt);` (`Operation` là `"run"` hoặc `"stream"`)
  - `public sealed class AuditOptions { public const string SectionName = "Audit"; public string FilePath { get; set; } = "logs/audit.jsonl"; public bool IncludePrompt { get; set; } }`
  - `public sealed class AuditStep(IAuditSink sink, IUserContext user, IOptions<AuditOptions> options, ILogger<AuditStep>? logger = null) : IAgentStep` với `Order => 100`.
  - `public sealed class FileAuditSink(IOptions<AuditOptions> options) : IAuditSink`; mỗi `Record` ghi **đúng một dòng** JSON (camelCase, `System.Text.Json`), an toàn khi gọi song song (khóa nội bộ), tự tạo thư mục.
  - Test: `InMemoryAuditSink` (`List<AuditEntry> Entries`, thread-safe).

- [ ] **Step 1: Viết test (thất bại).** `AuditStepTests` dùng pipeline với `AuditStep` + `InMemoryAuditSink`, người dùng `sales_user`, `ScriptedChatClient`:
  - `RunAsync_RecordsOneEntry` (TC-A1): `Entries.Single()` có `Operation=="run"`, `User=="sales_user"`, `Success`, `DurationMs>=0`, `Prompt==null`.
  - `RunStreamingAsync_RecordsOneEntry` (TC-A2): `Operation=="stream"`.
  - `Streaming_StillYieldsMultipleUpdates_AndRecordsAfterStreamEnds` (TC-A3): client có hai update cách nhau `DelayBetweenUpdates = 50ms`; assert `updates.Count > 1`, `Entries.Count==0` ngay sau update đầu, `Entries.Single().DurationMs >= 90` sau khi duyệt hết.
  - `IncludePromptFalse_PromptIsNull` / `IncludePromptTrue_PromptIsStored` (TC-A4): `Prompt == "xin chào"` khi bật.
  - `WhenSinkThrows_ChatStillReturnsResponse` (Review Focus 1): sink ném `InvalidOperationException`; `RunAsync` vẫn trả `"ok"`, không ném.
  - `WhenCancelledMidStream_RecordsEntryWithSuccessFalse` (Review Focus 2): hủy token sau update đầu; enumerate ném `OperationCanceledException`; `Entries.Single().Success == false`.
  - `FileAuditSinkTests.ConcurrentRecords_WriteOneValidJsonLineEach` (Review Focus 3): 20 `Record` song song vào thư mục tạm duy nhất, mỗi entry có `Prompt` chứa `"` và `\n`; đọc file: đúng 20 dòng, mỗi dòng `JsonDocument.Parse` được, `prompt` đọc lại khớp.
- [ ] **Step 2: Chạy** `dotnet test code/ErpChatbot.sln --filter "FullyQualifiedName~AuditStepTests|FullyQualifiedName~FileAuditSinkTests"`. Expected: lỗi biên dịch.
- [ ] **Step 3: Cài đặt** các kiểu theo Interfaces. `AuditStep.Apply` dùng cặp `builder.Use(runFunc, runStreamingFunc)` (đã chốt khi làm: `sharedFunc` không phân biệt run/stream): bấm `Stopwatch`, gọi bước kế tiếp, ghi sổ trong `finally` (`Success` đúng/sai theo có ngoại lệ hay không), bọc `sink.Record` bằng `try/catch` để lỗi ghi sổ chỉ ghi `logger?.LogWarning` rồi bỏ qua (`// shortcut: lỗi ghi audit bị nuốt, chưa có cảnh báo cho người vận hành; nâng cấp khi audit trở thành bắt buộc pháp lý`). **Nếu chỉ `Streaming_StillYields...` fail ở phần `DurationMs`**, thay `sharedFunc` bằng `Use(runFunc, runStreamingFunc)`, trong đó bản streaming `yield return` từng update rồi ghi sổ trong `finally` (rủi ro R3); nếu fail ở chỗ khác thì xem lại logic.
- [ ] **Step 4: Đăng ký và cấu hình.** `Program.cs`: `Configure<AuditOptions>(config.GetSection("Audit"))`, `AddSingleton<IAuditSink, FileAuditSink>()`, `AddSingleton<IAgentStep, AuditStep>()`. `appsettings.json` thêm mục `"Audit": { "FilePath": "logs/audit.jsonl", "IncludePrompt": false }`. `.gitignore` thêm dòng `logs/`.
- [ ] **Step 5: Chạy** `dotnet test code/ErpChatbot.sln`. Expected: 0 failed.
- [ ] **Step 6: Kiểm tra tay (TC-L1).** Chạy CLI, hỏi 2 câu. Expected: chữ vẫn chảy dần; `logs/audit.jsonl` có đúng 2 dòng, không có nội dung câu hỏi.
- [ ] **Step 7: Commit** `feat(day-03): audit step with file sink (streaming-safe)`.

---

### Task 6: Structured output (`StructuredOutputGuard`, `IErpReportService`)

**Files:**
- Create: `Core/Models/StructuredResult.cs`, `Core/Models/LowStockReport.cs`, `Core/Interfaces/IErpReportService.cs`, `Agent/Services/StructuredOutputGuard.cs`, `Agent/Services/ErpReportService.cs`
- Modify: `Core/Models/LlmOptions.cs`, `Cli/appsettings.json`, `Cli/Program.cs`
- Create (test): `Agent/TestSupport/DenyAllUserContext.cs`, `Agent/StructuredOutputGuardTests.cs`, `Agent/ErpReportServiceTests.cs`

**Interfaces:**
- Consumes: `AgentPipeline.Build()` (Task 4), `ScriptedChatClient` (Task 4), `TestToolCatalog.Default`.
- Produces:
  - `public sealed record StructuredResult<T>(T? Value, string? Error, int Attempts) { public bool IsSuccess => Error is null && Value is not null; }`
  - `public sealed record LowStockItem([property: Description("Mã sản phẩm dạng SP-xxx")] string ProductCode, [property: Description("Số lượng tồn hiện tại")] int Quantity);` và `public sealed record LowStockReport([property: Description("Các mặt hàng có tồn kho dưới ngưỡng")] IReadOnlyList<LowStockItem> Items);`
  - `public interface IErpReportService { Task<StructuredResult<LowStockReport>> GetLowStockReportAsync(int threshold, CancellationToken ct = default); }`
  - `LlmOptions.StructuredOutputRetries` (`int`, mặc định `0`).
  - `public sealed class StructuredOutputGuard(IOptions<LlmOptions> llm) { public Task<StructuredResult<T>> RunAsync<T>(AIAgent agent, string prompt, Func<T, string?> validator, CancellationToken ct = default); }` (validator trả `null` nếu ổn, trả câu lỗi nếu sai).
  - `public sealed class ErpReportService(AgentPipeline pipeline, StructuredOutputGuard guard, IErpDataService erp, IUserContext user) : IErpReportService`.
  - Test: `DenyAllUserContext : IUserContext` (`HasPermission` luôn `false`, `CurrentUser` lấy từ `new UserContext("sales_user").CurrentUser`).
- Dữ liệu mẫu (`InMemoryErpDataService`): SP-001=124, SP-002=8, SP-003=3, SP-004=560. Ngưỡng 10 → đáp án `SP-002:8`, `SP-003:3`.

- [ ] **Step 1: Viết test guard (thất bại)** với `ScriptedChatClient` trả văn bản JSON; `LlmOptions { StructuredOutputRetries = x }`:
  - `ValidJson_ReturnsSuccess_Attempts1`: JSON đúng khuôn → `IsSuccess`, `Attempts==1`, `Value.Items.Count==2`.
  - `Retries0_BadJson_ReturnsError_ClientCalledOnce` (TC-S1): lượt đầu `"không phải json"`; `IsSuccess==false`, `Error` khác rỗng, `Attempts==1`, `client.ModelCalls==1`.
  - `Retries1_BadThenGood_Succeeds_FeedbackNamesTheError` (TC-S2): `Attempts==2`; tin người dùng ở lần gọi thứ hai (`ReceivedMessages[1]`) bắt đầu bằng `"Kết quả trước không hợp lệ:"` và chứa câu lỗi của validator; **không** chứa chuỗi `"SQL"`.
  - `Retries1_AlwaysBad_ReturnsErrorAfterTwoCalls_NoThrow` (TC-S3): `ModelCalls==2`, trả `Error`, không ném.
  - `ValidatorError_CountsAsFailure` (TC-S4): JSON đúng khuôn nhưng validator trả `"mã lạ"` → `IsSuccess==false`, `Error` chứa `"mã lạ"`.
  - `EachRunUsesItsOwnSession`: chạy hai lần liên tiếp; `ReceivedMessages[0]` của lần hai không chứa nội dung lần một.
- [ ] **Step 2: Viết test báo cáo (thất bại)**, pipeline thật + `ScriptedChatClient` (lượt 1 gọi `list_low_stock`, lượt 2 trả JSON), `InMemoryErpDataService`:
  - `NoInventoryPermission_ReturnsError_ModelNeverCalled` (TC-S5, dùng `DenyAllUserContext`): `IsSuccess==false`, `client.ModelCalls==0`.
  - `ThresholdNotPositive_ReturnsError_ModelNeverCalled` (Review Focus 5; Theory 0, −3): `ModelCalls==0`.
  - `MatchingModelOutput_Succeeds` (ngưỡng 10, JSON = SP-002:8, SP-003:3): `Value.Items` đúng hai mục.
  - `ModelIncludesWrongItem_FailsValidation` (JSON thêm `SP-001:124`): `IsSuccess==false`.
  - `ModelInventsUnknownCode_FailsValidation` (`SP-999`): `IsSuccess==false`.
  - `NoItemBelowThreshold_EmptyItemsIsValid` (ngưỡng 1, JSON `{"items":[]}`; Review Focus 4): `IsSuccess==true`, `Value.Items.Should().BeEmpty()`.
- [ ] **Step 3: Chạy** `dotnet test code/ErpChatbot.sln --filter "FullyQualifiedName~StructuredOutputGuardTests|FullyQualifiedName~ErpReportServiceTests"`. Expected: lỗi biên dịch.
- [ ] **Step 4: Cài đặt `StructuredOutputGuard.RunAsync<T>`.** Mỗi lần gọi tạo `AgentSession` mới (`agent.CreateSessionAsync`); chạy `agent.RunAsync<T>(prompt, session)`, đọc kết quả bằng `TryGetResult` và bắt `JsonException`; sai hình dạng hoặc `validator` trả lỗi thì tính là một lần hỏng; còn lượt (`Attempts <= StructuredOutputRetries`) thì gửi cùng session tin `$"Kết quả trước không hợp lệ: {error}. Trả lại đúng JSON theo khuôn đã cho."` rồi lặp; hết lượt trả `StructuredResult(default, error, attempts)`. **Nếu `RunAsync<T>` không chạy được với `ScriptedChatClient` (không tự đọc được `TextContent`), chuyển sang `RunAsync` thường với `AgentRunOptions.ResponseFormat = ChatResponseFormat.ForJsonSchema<T>()` và `JsonSerializer.Deserialize<T>(response.Text)`; ghi nhận vào spec rủi ro R4.** Lỗi gửi cho model chỉ lấy `JsonException.Message` hoặc câu của validator.
- [ ] **Step 5: Cài đặt `ErpReportService`.** Kiểm `ThresholdNotPositive` và `user.HasPermission(ErpPermissions.InventoryRead)` **trước**, trả `StructuredResult(default, "...", 0)` không gọi model; sau đó `guard.RunAsync(pipeline.Build(), $"Mặt hàng nào có tồn kho dưới {threshold}?", validator)`. Validator: mọi `ProductCode` khớp `^SP-\d{3}$`; `Quantity` trong `[0, threshold)`; **tập mã trùng khít** kết quả `erp.ListLowStockAsync(threshold)` (rỗng hợp lệ). Cấu hình: thêm `StructuredOutputRetries` vào `LlmOptions` (mặc định 0) và `appsettings.json` mục `Llm`; `Program.cs` đăng ký `AddScoped<StructuredOutputGuard>()` và `AddScoped<IErpReportService, ErpReportService>()`.
- [ ] **Step 6: Chạy** `dotnet test code/ErpChatbot.sln`. Expected: 0 failed.
- [ ] **Step 7: Commit** `feat(day-03): structured output guard and low-stock report service`.

---

### Task 7: Đo trên Ollama thật và báo cáo

**Files:**
- Create: `code/tests/ErpChatbot.Tests/Agent/TestSupport/LiveFactAttribute.cs`, `code/tests/ErpChatbot.Tests/Agent/ReportLiveTests.cs`
- Create: `docs/superpowers/plans/2026-12-03-day-03-impl-report.md` (báo cáo theo mẫu A..F của `CLAUDE.md` toàn cục)
- Modify: `.planning/STATE.md` (một dòng trạng thái Ngày 3)

**Interfaces:**
- Consumes: `ErpReportService` (Task 6), `ChatClientFactory` (có sẵn).
- Produces: `[LiveFact]` — `FactAttribute` đặt `Skip = "Đặt ERP_LIVE=1 để chạy với Ollama thật"` khi biến môi trường `ERP_LIVE` khác `"1"`.

- [ ] **Step 1: Viết `ReportLiveTests.Report_10Runs_ReportsSuccessRate` (`[LiveFact]`).** Tìm thư mục gốc repo bằng cách đi ngược từ `AppContext.BaseDirectory` tới thư mục chứa `code/ErpChatbot.sln`; đọc `code/src/ErpChatbot.Cli/appsettings.json` + `appsettings.Local.json` vào `LlmOptions` (không in giá trị secret); dựng `ChatClientFactory`, pipeline, guard, `ErpReportService` với `InMemoryErpDataService` và `UserContext("sales_user")`; chạy `GetLowStockReportAsync(10)` 10 lần với `StructuredOutputRetries = 0`, rồi 10 lần với `= 1`; in qua `ITestOutputHelper` số lần `IsSuccess` và danh sách `Error` khác nhau. Không assert tỉ lệ (đây là phép đo).
- [ ] **Step 2: Chạy mặc định** `dotnet test code/ErpChatbot.sln`. Expected: test live ở trạng thái Skipped, 0 failed.
- [ ] **Step 3: Chạy đo thật** `ERP_LIVE=1 dotnet test code/ErpChatbot.sln --filter FullyQualifiedName~ReportLiveTests --logger "console;verbosity=detailed"` (TC-L2). Ghi số liệu thật.
- [ ] **Step 4: Chạy kiểm tra tay TC-L1** (chữ chảy dần khi bật audit, `logs/audit.jsonl` đúng số dòng) nếu chưa làm ở Task 5.
- [ ] **Step 5: Viết báo cáo** `2026-12-03-day-03-impl-report.md`: mục A..F theo mẫu, bảng TC-* đã đạt/không đạt (nêu rõ test nào fail và vì sao), số liệu TC-L2, chỉnh `Llm:StructuredOutputRetries` nếu số liệu cho thấy nên bật; cập nhật spec §14 các rủi ro R1..R4 đã được xác minh hay chưa. Thêm một dòng vào `.planning/STATE.md`.
- [ ] **Step 6: Commit** `docs(day-03): implementation report and live measurement`.
