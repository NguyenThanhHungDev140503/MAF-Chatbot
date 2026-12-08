# Báo cáo triển khai Ngày 3: Middleware, OpenTelemetry, Structured Output theo OCP

- **Ngày**: 2026-12-04 · **Nhánh**: `feat/day-02-function-calling` · **Trạng thái**: đã code và test xong, **CHƯA COMMIT**
- **Tài liệu gốc**: spec `docs/superpowers/specs/2026-12-03-day-03-middleware-otel-structured-output-design.md`, plan `docs/superpowers/plans/2026-12-03-day-03-middleware-otel-structured-output.md`, sổ chạy `docs/superpowers/plans/2026-12-04-day-03-impl-run.md`
- **Kết quả test cuối**: `dotnet test code/ErpChatbot.sln` → **175 passed, 1 skipped (bài đo live), 0 failed** (baseline trước khi làm: 136)

---

## A. Tóm tắt công việc

Mục tiêu: thêm tool, middleware, audit, telemetry và structured output bằng **file mới + một dòng đăng ký ở CLI**, không sửa `ErpAgentService`.

Đã làm (7 task của plan, riêng Task 7 chỉ làm phần đo và báo cáo):

| Task | Việc | Kết quả |
|---|---|---|
| 1 | Nâng `Microsoft.Agents.AI` 1.25.0 lên 1.28.0 (giữ `Microsoft.Extensions.AI` 10.11.0) | 136 test vẫn pass |
| 2 | Luật duyệt phiếu mua hàng thành hàm thuần `PurchaseRequestApproval.Evaluate` | +12 test |
| 3 | `IErpTool` + 5 class tool + `ToolCatalog`; RBAC tra quyền từ catalog; xóa bảng `ToolPermissions` và `ErpTools` | Hết vi phạm V2, V3 |
| 4 | `AgentPipeline` + `IAgentStep` + `TelemetryStep`; OpenTelemetry SDK ở CLI | Hết vi phạm V1 |
| 5 | `AuditStep` + `IAuditSink` + `FileAuditSink` | Audit không phá streaming |
| 6 | `StructuredOutputGuard` + `ErpReportService` + cấu hình `Llm:StructuredOutputRetries` (mặc định 0) | Có test, **đo thật cho kết quả xấu** (mục C.3) |
| 7 | Đo trên Ollama thật, báo cáo này | Có số liệu |

**Không làm** (cố ý, vì chỉ có một thứ cắm): tách provider khỏi `switch` (V4), `IApprovalPolicy` thành interface riêng, `IChatClientStep`.

---

## B. Chi tiết code

### B.1. Tool tự khai báo quyền và luật duyệt
- `ErpChatbot.Agent/Tools/IErpTool.cs`, `ToolCatalog.cs`, năm file `*Tool.cs`.
- `ToolCatalog` (constructor) báo lỗi khi trùng tên (không phân biệt hoa thường) và chỉ bọc `ApprovalRequiredAIFunction` cho tool có `Approval != null`.
- `RbacFunctionInvoker.cs:25` lấy quyền từ `catalog.PermissionOf(...)`; tên lạ vẫn bị từ chối (fail-secure). `ErpAgentService.cs:141` kiểm quyền **trước** `ApprovalOf` (`:158`), nên người thiếu quyền không bao giờ thấy prompt duyệt.
- Thêm tool mới = 1 class `IErpTool` + 1 dòng `AddSingleton<IErpTool, ...>` ở `Program.cs:55-59`.

### B.2. Dây chuyền agent
- `AgentPipeline.cs:26` `UseFunctionInvocation` (giới hạn 5 vòng, 2 lỗi liên tiếp, không lộ chi tiết lỗi), `:36` `UseOpenTelemetry` **sau** nó (nằm trong), `:44` áp `IAgentStep` theo `Order` tăng dần (số nhỏ = lớp ngoài).
- `AuditStep` (Order 100) và `TelemetryStep` (Order 200) đăng ký ở `Program.cs:67-68`.

### B.3. Audit
- `AuditStep.cs:62` `yield return update` ngay khi tới (không gom stream); ghi sổ trong `finally` (`:41`, `:66`) nên hủy giữa chừng vẫn ghi `Success=false`; lỗi ghi sổ bị bắt (`:88`).
- `FileAuditSink`: mỗi entry một dòng JSON, khóa trong một process, mở file với `FileShare.ReadWrite` cho nhiều process. `logs/` đã vào `.gitignore`; mặc định không ghi nội dung câu hỏi.

### B.4. Structured output
- `StructuredOutputGuard.cs:18-37`: tối đa `StructuredOutputRetries + 1` lần gọi, mỗi lần chạy một session riêng, hết lượt trả `StructuredResult` có `Error`; chỉ `JsonException` được đưa kèm `Message` (`:53`), mọi lỗi khác ngoài hủy thành câu chung (`:58`), chi tiết chỉ vào log.
- `ErpReportService.cs:39-77` (`Validate`): mã đúng dạng SP-xxx, **không lặp** (`:56`), có trong ERP, **số lượng bằng đúng số lượng ERP** (`:66`), không thiếu. Kiểm quyền `InventoryRead` và ngưỡng > 0 trước khi gọi model.

---

## C. Kiểm thử

### C.1. Các loại test
Unit test với `IChatClient` giả (`ScriptedChatClient`, dùng chung ở `Agent/TestSupport`); kiểm tay với Ollama thật; một bài đo live (`ReportLiveTests`, chỉ chạy khi `ERP_LIVE=1`).

### C.2. Kết quả chính
| Hạng mục | Kết quả |
|---|---|
| Thứ tự lớp (`in:A,in:B,out:B,out:A`), vòng tool đúng 5, RBAC chặn thì tool không chạy | Đạt |
| Telemetry: số span `chat` bằng số lần gọi model, đúng 1 `invoke_agent`, `execute_tool` có (kể cả khi RBAC chặn), không ghi nội dung nhạy cảm, **không ghi chi tiết lỗi tool vào span** | Đạt |
| Audit: run/stream, nhiều update khi streaming, `IncludePrompt`, sink lỗi, hủy giữa stream, ghi file song song và khi file bị process khác mở | Đạt |
| Structured output: thử lại 0/1 lần, hết lượt không ném, validator lỗi nội dung, phiên riêng, thiếu quyền và ngưỡng ≤ 0 không gọi model, rỗng hợp lệ, sai số lượng, mã lặp, lỗi tool không rò | Đạt |
| Kiểm tay CLI với Ollama thật | Chữ chảy dần; `logs/audit.jsonl` đúng số dòng, `prompt: null`; span `invoke_agent`, 2 `chat`, `execute_tool get_stock` (904 token vào, 30 ra); tắt `OTEL_CONSOLE` thì không in span |
| Verifier nhóm A (10 tiêu chí) | 10/10 PASS |
| Verifier nhóm B (11 tiêu chí) | 10 PASS, 1 FAIL (đã sửa) |
| Reviewer cuối | Needs changes, 3 Important (đã sửa), Minor đã sửa phần lớn |

### C.3. Đo thật báo cáo "tồn dưới 10" (TC-L2, `llama3.2:3b`, Ollama qua Cloudflare, 5 lần mỗi chế độ)
| `StructuredOutputRetries` | Thành công | Lỗi |
|---|---|---|
| 0 (tắt) | **0/5** | 5 lần: `Mã SP-001 không nằm trong danh sách tồn thấp.` |
| 1 | **0/5** | 5 lần: lỗi y hệt, model lặp lại đúng sai lầm sau khi được báo lỗi |

Diễn giải: validator và guard hoạt động đúng (bắt được dữ liệu sai, không để lọt vào ERP), nhưng **model này không làm được việc này**: nó luôn đưa SP-001 (tồn 124) vào danh sách "dưới 10". Khớp với phép đo trước (nội dung sai 0/8) và khẳng định thử lại không giúp được với model 3B nên giữ mặc định 0. Chưa biết model có gọi tool `list_low_stock` hay tự bịa danh sách; chưa kiểm tra riêng.

### C.4. Lỗi test và cách xử lý
- **Test viết sai (đã sửa test):** `TelemetryTests` ban đầu đếm span theo `OperationName` nên pass nhầm; `StructuredOutputGuardTests` kiểm cả `FunctionResultContent.Exception` trong khi thuộc tính này không gửi cho model; `TC-A3` đặt ngưỡng 90ms trong khi chỉ có một khoảng trễ 50ms.
- **Code sai (đã sửa code):** lớp làm sạch lỗi tool lúc đầu nuốt luôn `OperationCanceledException`, test cũ của Ngày 2 (`RunStreamingAsync_AfterCancelledTurn_DoesNotReplayStaleToolEvents`) bắt được.

---

## D. Khó khăn và cách giải quyết

| Vấn đề | Phân tích | Cách giải quyết |
|---|---|---|
| Telemetry thiếu `execute_tool`, chỉ 1 span `chat` cho cả vòng tool | Probe tạm in tên nguồn và tên hiển thị: lớp OTel chat do agent tự gắn nằm **ngoài** `UseFunctionInvocation` mình dựng trước; spec ban đầu ("chỉ gắn ở agent") sai | Gắn `UseOpenTelemetry` ngay sau `UseFunctionInvocation` trong `AgentPipeline`; spec §2, §4.6, §5, D3 đã sửa |
| "Test treo hơn 5 phút" | Không phải test: MSBuild chạy nền giữ ống đầu ra của `dotnet build \| grep` | `-nodeReuse:false` và ghi output ra file; lưu vào memory `dotnet-build-pipe-hang` |
| Lỗi tool (SQL) lọt vào span telemetry | Reviewer chạy probe thật: lớp OTel ghi `Exception.Message` vào `StatusDescription` | Invoker ghi lỗi gốc vào log rồi ném lại `InvalidOperationException(ToolFailedMessage)` |
| Validator chấp nhận số lượng sai | So sánh chỉ theo khoảng `[0, ngưỡng)` | So đúng với số lượng ERP, thêm kiểm mã lặp |
| `dotnet` sập `Internal CLR error (0x80131506)` | Chập chờn (khoảng 3 trong ~25 lần), cả build lẫn test, log chỉ có đúng dòng đó | Chạy lại; luôn kiểm dòng "Build succeeded" |

---

## E. Cải tiến và tối ưu

- **Mở rộng (OCP):** thêm tool, middleware, nơi ghi audit không cần sửa code cũ.
- **Bảo mật:** lỗi tool không còn lọt ra span telemetry; model không bao giờ nhận lỗi thô từ ERP; kết quả model luôn bị đối chiếu với ERP trước khi dùng; tool ghi quên `Approval` bị test chặn (`WriteTools_MustDeclareApproval`); cộng dồn số lượng dùng `long` tránh tràn số.
- **Dễ đọc audit:** file `.jsonl` giữ tiếng Việt nguyên dạng.

---

## F. Công cụ và công nghệ

- **Phát triển:** C# / .NET 10, Microsoft.Agents.AI 1.28.0, Microsoft.Extensions.AI 10.11.0, OllamaSharp 5.5.0, OpenTelemetry 1.20.1 (chỉ ở CLI).
- **Kiểm thử:** xUnit, FluentAssertions, `ScriptedChatClient`, `ActivityListener`; Ollama `llama3.2:3b` qua Cloudflare Access cho kiểm tay và bài đo.
- **Triển khai / giám sát:** chưa có; telemetry xuất ra OTLP khi đặt `OTEL_EXPORTER_OTLP_ENDPOINT`, ra console khi đặt `OTEL_CONSOLE=1`.
- **Quy trình:** agent-team (`worker` haiku ×5, `verifier` sonnet ×2, `reviewer` opus ×1, tổng 9 lần gọi agent trên ngân sách 15); main tự làm Task 1, phần RBAC/duyệt của Task 3 và các sửa sau review.

---

## Việc còn mở (cần bạn quyết)

1. **Chưa commit.** Cần bạn nói rõ để commit (kế hoạch chia thành các commit nhỏ theo task).
2. **Hành vi đã đổi so với Ngày 2:** lỗi tool giờ được ném lại dạng đã làm sạch (3 test cũ đã đổi kỳ vọng); lời từ chối gửi cho model đổi chữ (`...không có quyền thực hiện '<tool>'.`). Bạn xem có chấp nhận không.
3. **Audit tính theo lần gọi agent:** lượt có duyệt tool ghi cho 2 dòng. Muốn 1 dòng mỗi lượt thì phải thêm mã tương quan hoặc bọc ở cấp lượt hỏi.
4. **Báo cáo "dưới 10":** cách cũ (model tự gọi tool) đo 0/5. Đã đổi (2026-12-08): code gọi `ListLowStockAsync` trước, đưa số liệu vào câu hỏi, model chỉ trình bày, validator vẫn kiểm lại. Đo lại với `llama3.2:3b`: 5/5 ở cả hai chế độ thử lại. Giá trị thật của structured output còn lại là trích dữ liệu từ câu chữ tự do (ví dụ `PurchaseDraft`).
5. **Chưa làm:** cập nhật `.planning/STATE.md` (GSD chưa cài đủ nên không sửa file do GSD quản lý); agent báo cáo chỉ với tool đọc; dispose OpenTelemetry khi Ctrl+C lúc chờ nhập; `AuditStep` giữ `IUserContext` (cần xem lại khi lên web, lúc `IUserContext` thành Scoped).
