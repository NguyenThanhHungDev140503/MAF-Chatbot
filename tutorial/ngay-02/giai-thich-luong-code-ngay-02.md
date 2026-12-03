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

# Ngày 2 — Luồng thật của chatbot ERP (function calling + phân quyền + hỏi duyệt)

> Tài liệu này giải thích **code chatbot thật** của Ngày 2 trong `code/src/`, theo trạng thái ngày 2026-11-30 (139 test đạt).
> Tài liệu `giai-thich-ngay-02-function-calling.md` cùng thư mục giải thích 4 bài mẫu Ex1–Ex4. File này nối tiếp: bài mẫu đã ráp thành chatbot hoàn chỉnh thế nào.
> Số dòng ghi dạng `file:dòng`. Nếu code đổi, số dòng có thể lệch; hãy tìm theo tên hàm.

## Mục lục

1. [Bức tranh tổng thể](#1-bức-tranh-tổng-thể) (Trang 1)
2. [Khởi động và lắp ráp](#2-khởi-động-và-lắp-ráp) (Trang 2)
3. [Vòng lặp nhập liệu và lệnh `/user`](#3-vòng-lặp-nhập-liệu-và-lệnh-user) (Trang 3)
4. [Một lượt hỏi–đáp: từ luồng trả lời thành sự kiện](#4-một-lượt-hỏiđáp-từ-luồng-trả-lời-thành-sự-kiện) (Trang 4)
5. [Công cụ (tool): đủ 5 tool cho mọi vai trò](#5-công-cụ-tool-đủ-5-tool-cho-mọi-vai-trò) (Trang 5)
6. [Chặn quyền lúc chạy và giấu lỗi](#6-chặn-quyền-lúc-chạy-và-giấu-lỗi) (Trang 6)
7. [Hỏi duyệt y/n cho thao tác ghi](#7-hỏi-duyệt-yn-cho-thao-tác-ghi) (Trang 7)
8. [Ba kịch bản chạy thật](#8-ba-kịch-bản-chạy-thật) (Trang 8)
9. [Giới hạn đã biết](#9-giới-hạn-đã-biết) (Trang 9)
10. [Bảng tổng hợp Source Mapping và ẩn dụ chốt](#10-bảng-tổng-hợp-source-mapping-và-ẩn-dụ-chốt) (Trang 10)

---

## 1. Bức tranh tổng thể

### Vấn đề là gì?

Một mô hình ngôn ngữ chỉ biết **viết chữ**. Nó không tự tra được tồn kho hay công nợ. Ngày 2 giải bốn bài toán cùng lúc:

1. **Cho mô hình "tay chân":** nó xin gọi hàm (tool), code của mình chạy hàm rồi đưa kết quả lại. Mô hình chỉ xin, không tự chạy.
2. **Mỗi người một quyền:** kinh doanh không được xem công nợ; kế toán không được tạo phiếu mua.
3. **Thao tác ghi cần người gật đầu:** tạo đề xuất mua hàng luôn hỏi `y/n` trước.
4. **Không để lộ ruột hệ thống:** lỗi từ ERP (có thể chứa câu lệnh SQL) không được hiện ra màn hình chat.

**Ẩn dụ:** quán cà phê có ba vai. Khách (người dùng) gọi món, **nhân viên order** (mô hình) chỉ ghi phiếu, **bếp** (code của mình) mới được nấu. Chủ quán (hàm kiểm quyền) dán danh sách món mỗi nhân viên được làm, và món đắt tiền phải có chữ ký khách.

### Kiến trúc các lớp

Luật phụ thuộc: `Core` ← `Infrastructure`, `Agent`; `Cli` là nơi lắp mọi thứ lại. `Agent` không biết `Infrastructure`.

| Lớp | Việc chính | File tiêu biểu |
|---|---|---|
| `Core` | Khai báo kiểu dữ liệu và giao diện, không có logic nặng | `AgentEvents.cs`, `IErpDataService.cs`, `UserContext.cs` |
| `Infrastructure` | Nói chuyện với bên ngoài: Ollama, dữ liệu ERP | `ChatClientFactory.cs`, `InMemoryErpDataService.cs` |
| `Agent` | Bộ não: tool, kiểm quyền, vòng lặp hỏi–đáp | `ErpAgentService.cs`, `ErpTools.cs`, `RbacFunctionInvoker.cs` |
| `Cli` | Màn hình console và lắp ráp | `Program.cs`, `CliRunner.cs` |

### CallGraph tổng

```mermaid
graph LR
    User[Người dùng gõ chữ] --> Loop[Program.cs vòng lặp]
    Loop --> Chat[CliChatLoop.ProcessLineAsync]
    Chat --> Svc[ErpAgentService.RunStreamingAsync]
    Svc --> Agent[AIAgent + FunctionInvokingChatClient]
    Agent --> LLM[(Ollama llama3.2:3b)]
    Agent --> Inv[RbacFunctionInvoker kiểm quyền]
    Inv --> Tool[ErpTools hàm công cụ]
    Tool --> Data[(InMemoryErpDataService)]
    Svc -. sự kiện .-> Chat
    Chat -. in ra .-> User
```

### Một lượt hỏi–đáp ở mức cao

```mermaid
flowchart TD
    A((Người dùng hỏi)) --> B[Agent gửi câu hỏi + danh sách tool cho mô hình]
    B --> C{Mô hình xin gọi tool?}
    C -->|Không| Z[Mô hình trả lời bằng chữ]
    C -->|Có| D{Tool ghi cần duyệt?}
    D -->|Có| E[Hỏi y/n người dùng]
    E -->|n| F[Báo mô hình: người dùng từ chối]
    E -->|y| G[Kiểm quyền rồi chạy tool]
    D -->|Không| G
    G --> H[Đưa kết quả cho mô hình]
    F --> H
    H --> C
    Z --> END((Hiện chữ + số token))
```

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 1</span></div>
<div class="page-break"></div>

---

## 2. Khởi động và lắp ráp

### Vấn đề là gì?

Có nhiều bộ phận (khách LLM, dữ liệu, người dùng, agent). Cần một chỗ duy nhất quyết định "ai nối với ai", gọi là **composition root** (điểm lắp ráp). Ở đây là `Program.cs`.

**Ẩn dụ:** bàn lắp ráp của thợ điện: cắm dây đúng ổ một lần, các phòng sau chỉ việc bật công tắc.

### Code thật

```csharp
// code/src/ErpChatbot.Cli/Program.cs:46-52
builder.Services.AddSingleton<IUserContext>(new UserContext(envUser));
builder.Services.AddSingleton<IErpDataService, InMemoryErpDataService>();
builder.Services.AddSingleton<IChatClientFactory, ChatClientFactory>();
builder.Services.AddSingleton(sp => sp.GetRequiredService<IChatClientFactory>().CreateClient());

builder.Services.AddScoped<IErpAgentService, ErpAgentService>();
builder.Services.AddScoped<CliCommandHandler>();
```

- `IUserContext` là **một** đối tượng dùng chung: lệnh `/user` đổi người ở đây thì agent thấy ngay.
- `IErpDataService` trỏ tới bản dữ liệu mẫu. Ngày 3 sẽ đổi dòng này sang lớp gọi API thật.
- `UserContext` mặc định là `sales_user`, đổi bằng biến môi trường `ERP_USER` (`Program.cs:36`).

```csharp
// code/src/ErpChatbot.Cli/Program.cs:21-22
// shortcut: tắt log ra console (nó in stack trace lỗi tool vào cửa sổ chat), Ngày 4 thêm log file/server.
builder.Logging.ClearProviders();
```

Tắt log để lỗi kỹ thuật không chen vào màn hình chat. Hệ quả: hiện chưa có nhật ký lỗi nào được lưu.

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:43-64
private AIAgent BuildAgent()
{
    var tools = ErpTools.GetTools(_erpDataService, _userContext);   // chỉ tool user này được dùng
    var invoker = RbacFunctionInvoker.CreateInvoker(_userContext, _logger);

    var clientWithFunctions = new ChatClientBuilder(_baseChatClient)
        .UseFunctionInvocation(configure: f =>
        {
            f.MaximumIterationsPerRequest = 5;          // tối đa 5 vòng gọi tool
            f.MaximumConsecutiveErrorsPerRequest = 2;   // lỗi liên tiếp quá 2 thì dừng
            f.IncludeDetailedErrors = false;            // không đưa chi tiết lỗi cho mô hình
            f.AllowConcurrentInvocation = false;        // chạy tool lần lượt
            f.FunctionInvoker = invoker;                // mọi lần gọi tool đi qua hàm kiểm quyền
        })
        .Build();

    return clientWithFunctions.AsAIAgent(instructions: _options.Instructions, name: _options.AssistantName, tools: tools);
}
```

### Bảng Input → Output

| Bước | Input | Kết quả |
|---|---|---|
| Đọc cấu hình | `appsettings.json` + `appsettings.Local.json` (bí mật, không đưa lên git) + biến môi trường | `LlmOptions`, `ErpOptions` |
| Tạo khách LLM | `Provider=ollama`, `Model=llama3.2:3b`, địa chỉ VPS | `IChatClient` (`ChatClientFactory.cs:38-50`); có khóa Cloudflare thì gắn header (`:60-63`) |
| Kiểm tra sức khỏe | một câu "ping" tối đa 30 giây | `[SẴN SÀNG]` hoặc `[CẢNH BÁO KẾT NỐI]` (`Program.cs:72-74`) |
| Dựng agent | đủ 5 công cụ + hàm kiểm quyền | `AIAgent` (`ErpAgentService.cs:40`) |

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 2</span></div>
<div class="page-break"></div>

---

## 3. Vòng lặp nhập liệu và lệnh `/user`

### Vấn đề là gì?

Người dùng gõ nhiều loại dòng: câu hỏi cho trợ lý, hoặc lệnh bắt đầu bằng `/` (`/user`, `/whoami`, `/reset`...). Cần phân loại trước khi tốn công gọi mô hình. Phải cho phép **Ctrl+C** hủy giữa chừng mà không sập chương trình.

**Ẩn dụ:** tiếp tân phân loại thư: thư gửi sếp thì chuyển lên, giấy đăng ký nội bộ thì tự xử lý ở quầy.

### CallGraph

```mermaid
graph LR
    P[Program.cs dòng 77 while true] --> PL[CliChatLoop.ProcessLineAsync]
    PL --> H[CliCommandHandler.HandleInputAsync]
    H -->|SendToLlm| S[ErpAgentService.RunStreamingAsync]
    H -->|/user| U[UserContext.SwitchUser]
    U --> R[ErpAgentService.ResetSessionAsync]
    R --> B[BuildAgent: dựng lại agent]
```

### Flowchart

```mermaid
flowchart TD
    A[Nhận một dòng] --> B{Dòng rỗng?}
    B -->|Có| X[Bỏ qua]
    B -->|Không| C{Bắt đầu bằng /?}
    C -->|/exit /quit| E[Thoát]
    C -->|/user /role| U[Đổi người rồi xóa phiên]
    C -->|/reset /stats /whoami /info| L[Tự xử lý, không gọi mô hình]
    C -->|/lạ| W[Báo lệnh không hợp lệ]
    C -->|Không| S[Gửi cho trợ lý]
```

### Code thật

```csharp
// code/src/ErpChatbot.Cli/CliRunner.cs:103-108
string targetUser = parts[1];
try
{
    _userContext.SwitchUser(targetUser);
    await _agentService.ResetSessionAsync();   // xóa lịch sử + dựng lại agent
```

Đổi người luôn kéo theo `ResetSessionAsync` (`ErpAgentService.cs:256-260`): xóa lịch sử hội thoại để kế toán vừa xem công nợ xong, đổi sang kinh doanh thì không "nhớ" số cũ. `BuildAgent()` cũng chạy lại (danh sách tool vẫn đủ 5, quyền được kiểm lúc chạy theo người dùng mới).

```csharp
// code/src/ErpChatbot.Cli/Program.cs:86-96
using var turnCts = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, e) =>
{
    e.Cancel = true;          // chặn chương trình bị tắt
    turnCts.Cancel();         // chỉ hủy lượt đang chạy
};
Console.CancelKeyPress += cancelHandler;
// ...
if (!await chatLoop.ProcessLineAsync(rawInput, turnCts.Token)) break;
```

Mỗi lượt có một "công tắc hủy" riêng. Bấm Ctrl+C chỉ hủy lượt đó, in `(đã hủy phản hồi)` (`CliRunner.cs:232-235`), phiên chat vẫn còn.

### Bảng Input → Output

| Người dùng gõ | Nhánh | Kết quả |
|---|---|---|
| `/user accountant_user` | `CliRunner.cs:93-123` | Đổi sang Trần Thị Kế Toán, in vai trò và quyền, xóa phiên |
| `/user ai_do` | cùng nhánh, vào `catch` | In `[LỖI]` kèm thông báo "không tồn tại" (đây là lỗi đổi người dùng, không liên quan tool) |
| `/whoami` | `CliRunner.cs:125-135` | In mã, họ tên, vai trò, quyền |
| `SP-003 còn bao nhiêu?` | `SendToLlm` | Chuyển sang mục 4 |

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 3</span></div>
<div class="page-break"></div>

---

## 4. Một lượt hỏi–đáp: từ luồng trả lời thành sự kiện

### Vấn đề là gì?

Mô hình trả lời **từng mảnh** (stream). Trong lúc đó còn lẫn các thứ khác: yêu cầu duyệt, lời gọi tool, kết quả tool, số token. Màn hình cần biết "đoạn nào là chữ, đoạn nào là tool, đoạn nào cần hỏi y/n". `ErpAgentService.RunStreamingAsync` đọc luồng thô rồi phát ra **4 loại sự kiện** gọn gàng cho màn hình:

| Sự kiện (`AgentEvents.cs`) | Ý nghĩa | Màn hình làm gì |
|---|---|---|
| `AgentTextChunkEvent` | một mảnh chữ | in ra liền, không xuống dòng |
| `AgentToolExecutionEvent` | một tool đã chạy xong (ok hoặc lỗi) | in dòng xám `[tool] ...` |
| `AgentApprovalRequiredEvent` | cần người dùng gật đầu | hỏi `y/n` |
| `AgentTurnCompletedEvent` | hết lượt: token và thời gian | in dòng thống kê |

**Ẩn dụ:** người dẫn chương trình truyền hình phân loại tín hiệu thô từ trường quay thành "cảnh quay", "phụ đề", "báo cáo tốc độ" rồi mới đưa lên sóng.

### CallGraph

```mermaid
graph LR
    CLI[CliChatLoop] -->|await foreach| RS[RunStreamingAsync]
    RS --> AG[_agent.RunStreamingAsync]
    AG --> FIC[FunctionInvokingChatClient]
    FIC --> LLM[(Ollama)]
    FIC --> INV[RbacFunctionInvoker]
    RS -. yield .-> EV[AgentResponseEvent]
    EV --> CLI
```

### Flowchart của vòng lặp chính

```mermaid
flowchart TD
    S((Bắt đầu lượt)) --> V{Câu hỏi rỗng?}
    V -->|Có| Q((Kết thúc))
    V -->|Không| R[Chạy agent, đọc từng mảnh]
    R --> K{Loại mảnh}
    K -->|Chữ| T[Phát TextChunk]
    K -->|Token| U[Cộng token]
    K -->|Xin duyệt| P[Ghi vào danh sách chờ]
    K -->|Lời gọi tool| C[Nhớ CallId, tên, giờ bắt đầu]
    K -->|Kết quả tool| X[Phát ToolExecution]
    T --> M{Còn mảnh?}
    U --> M
    P --> M
    C --> M
    X --> M
    M -->|Có| K
    M -->|Không| W{Có yêu cầu duyệt chờ?}
    W -->|Không| D[Phát TurnCompleted]
    W -->|Có| A[Mục 7: xử lý duyệt]
    A --> R
    D --> Q
```

### Code thật

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:119-155 (rút gọn)
await foreach (var update in responseStream.WithCancellation(cancellationToken))
{
    if (!string.IsNullOrEmpty(update.Text))
        yield return new AgentTextChunkEvent(update.Text);

    foreach (var content in update.Contents)
    {
        if (content is UsageContent usageContent && usageContent.Details != null) { /* cộng token */ }
        else if (content is ToolApprovalRequestContent approvalReq) pendingApprovalRequests.Add(approvalReq);
        else if (content is FunctionCallContent fc)
            calls[fc.CallId] = (fc.Name, SummarizeArgs(fc.Arguments), Stopwatch.GetTimestamp());
        else if (content is FunctionResultContent fr && !skipResultCallIds.Remove(fr.CallId))
            yield return new AgentToolExecutionEvent(/* tên, tham số, thời gian, thành công?, lỗi an toàn */);
    }
}
```

Hai điểm cần nhớ:
- **Ghép đôi lời gọi và kết quả bằng `CallId`** (`:101-102`, `:141`, `:145`). Lời gọi tới trước, kết quả tới sau, nên phải nhớ bảng `calls`. Bảng sống suốt cả lượt vì kết quả có thể tới ở vòng sau (sau khi duyệt).
- Kết quả tool **không bao giờ** lấy từ nội dung lỗi gốc, chỉ dùng thông điệp an toàn (xem mục 6, dòng `:146-152`).

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:248-250
turnSw.Stop();
_stats.RecordTurn(turnInputTokens, turnOutputTokens);
yield return new AgentTurnCompletedEvent(turnInputTokens, turnOutputTokens, turnSw.ElapsedMilliseconds);
```

Màn hình in sự kiện thế này (`CliRunner.cs:203-222`): chữ in thẳng; tool thành công in `[tool] get_stock(productCode=SP-003) -> ok (95ms)`; tool lỗi in `[tool] get_stock -> LỖI: Tool gặp lỗi khi thực thi.`; sau mỗi tool in lại nhãn `Trợ lý:` để chữ trả lời tiếp theo nằm đúng chỗ.

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 4</span></div>
<div class="page-break"></div>

---

## 5. Công cụ (tool): đủ 5 tool cho mọi vai trò

### Vấn đề là gì?

Mô hình chỉ biết tool qua **mô tả bằng chữ**. Cần biến hàm C# thành tool có mô tả. Mọi vai trò đều thấy **đủ 5 tool**; quyền được kiểm ở mục 6. Lý do: trước đây tool công nợ bị ẩn khỏi kinh doanh, nên mô hình gọi nhầm tool khác rồi báo "không tìm thấy" thay vì "không có quyền" (đã đo thật, xem mục 9).

**Ẩn dụ:** thực đơn chung cho mọi khách. Khách thường gọi món "chỉ dành cho hội viên" thì bảo vệ chặn lại và nói rõ lý do, thay vì giấu món rồi để nhân viên đoán bừa.

### Ma trận quyền (`UserContext.cs:7-42`)

| Quyền | `sales_user` | `accountant_user` | `admin_user` |
|---|:-:|:-:|:-:|
| `Inventory:Read` (tồn kho) | ✔ | ✔ | ✔ |
| `Orders:Read` (đơn hàng) | ✔ | ✔ | ✔ |
| `Debt:Read` (công nợ) | ✘ | ✔ | ✔ |
| `PurchaseRequest:Create` (tạo đề xuất mua) | ✔ | ✘ | ✔ |

### Code thật

```csharp
// code/src/ErpChatbot.Agent/Tools/ErpTools.cs:33-43 (công cụ công nợ)
var getCustomerDebt = AIFunctionFactory.Create(
    [Description("Tra cứu thông tin công nợ hiện tại và hạn thanh toán của khách hàng trong ERP.")]
    async ([Description("Mã khách hàng, dạng KH-xxx (ví dụ: KH-001)")] string customerCode, CancellationToken ct) =>
    {
        var d = await erpService.GetCustomerDebtAsync(customerCode, ct);
        // Model nhỏ đọc số thô 45000000 thành "45 tỷ": chỉ đưa chuỗi đã định dạng để model chép lại.
        var debt = $"{d.DebtAmount.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN"))} {d.Currency}";
        return new { d.CustomerCode, d.CustomerName, Debt = debt, d.DueDate };
    },
    name: "get_customer_debt");
```

- Hàm `GetTools` không còn tham số người dùng và không còn `if` lọc theo quyền: luôn trả đủ 5 tool.
- `[Description(...)]` chính là "mô tả món ăn" mô hình đọc để biết khi nào nên gọi.
- Đoạn định dạng tiền sửa một lỗi thật: mô hình đọc số thô `45000000` thành "45 tỷ" (sai 6/7 lần). Giờ mô hình chỉ nhận chuỗi `"45.000.000 VND"` để chép lại.

```csharp
// code/src/ErpChatbot.Agent/Tools/ErpTools.cs:44-53 (công cụ ghi)
var createPr = AIFunctionFactory.Create(/* ... */ name: "create_purchase_request");
return [getStock, listLowStock, getOrderStatus, getCustomerDebt, new ApprovalRequiredAIFunction(createPr)];  // bọc: buộc phải qua bước duyệt
```

`ApprovalRequiredAIFunction` là lớp bọc của framework: khi mô hình xin gọi tool này, framework **không chạy** mà phát ra một yêu cầu duyệt (mục 7).

### Dữ liệu phía sau

```csharp
// code/src/ErpChatbot.Infrastructure/Services/InMemoryErpDataService.cs:9-28 (rút gọn)
["SP-003"] = ("Màn hình 27 inch Q27", 3, "chiếc", "Kho Hà Nội"),   // Stock
["DH-1001"] = ("Công ty An Phát", "Đang giao", "2026-10-23"),        // Orders
["KH-001"] = ("Công ty TNHH Ánh Dương", 45000000m, "VND", "2026-11-15"), // Debts
```

Đây là **số liệu mẫu viết cứng**: 4 sản phẩm, 2 đơn hàng, 3 khách hàng. Tắt chương trình là mất các phiếu đã tạo. Ngày 3 thay bằng lớp gọi ERP thật qua cùng giao diện `IErpDataService`.

### Bảng Input → Output

| Người dùng | Tool mô hình thấy | Khi gọi tool ngoài quyền |
|---|---|---|
| `sales_user` | cả 5 tool | gọi `get_customer_debt` thì bị chặn lúc chạy: "không có quyền `Debt:Read`" |
| `accountant_user` | cả 5 tool | gọi `create_purchase_request` thì bị từ chối ngay ở bước duyệt, không hỏi y/n |
| `admin_user` | cả 5 tool | được dùng cả 5 |

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 5</span></div>
<div class="page-break"></div>

---

## 6. Chặn quyền lúc chạy và giấu lỗi

### Vấn đề là gì?

Mọi vai trò thấy đủ tool (mục 5), nên việc kiểm quyền diễn ra **ngay lúc chạy** và là lớp bảo vệ chính: mô hình gọi tool ngoài quyền thì nhận về câu "không có quyền" rõ ràng. Và nếu tool lỗi, thông tin lỗi (có thể chứa câu lệnh SQL) **không được** lọt ra ngoài.

**Ẩn dụ:** bảo vệ kiểm thẻ trước cửa kho và nói rõ "thẻ của bạn không vào được kho này". Thêm vào đó, nhân viên kho không được đọc to nguyên văn báo cáo sự cố cho khách.

### CallGraph

```mermaid
graph LR
    FIC[FunctionInvokingChatClient] --> INV[RbacFunctionInvoker.CreateInvoker]
    INV --> MAP[ToolPermissions bảng tên tool → quyền]
    INV --> UC[UserContext.HasPermission]
    INV --> FN[ctx.Function.InvokeAsync]
    FN --> DATA[(InMemoryErpDataService)]
```

### Flowchart

```mermaid
flowchart TD
    A[Mô hình xin gọi tool X] --> B{X có trong bảng quyền?}
    B -->|Không| D1[Trả ToolSecurityError: mặc định từ chối]
    B -->|Có| C{User có quyền cần?}
    C -->|Không| D2[Trả ToolSecurityError: không có quyền]
    C -->|Có| E[Chạy tool]
    E --> F{Tool ném lỗi?}
    F -->|Không| G[Trả kết quả]
    F -->|Có| H[Ghi log, ném lại]
    H --> I[Framework gói lỗi, CLI hiện Tool gặp lỗi khi thực thi]
```

### Code thật

```csharp
// code/src/ErpChatbot.Agent/Security/RbacFunctionInvoker.cs:33-37
// Fail-Secure: Từ chối mặc định nếu tool chưa đăng ký quyền hạn trong hệ thống
if (!ToolPermissions.TryGetValue(toolName, out var requiredPermission))
{
    string errorMsg = $"Tool '{toolName}' chưa được đăng ký quyền hạn trong hệ thống (Default Deny / Fail-Secure).";
    return new ToolSecurityError("PermissionDenied", errorMsg);
}
```

```csharp
// code/src/ErpChatbot.Agent/Security/RbacFunctionInvoker.cs:47-55
try { return await ctx.Function.InvokeAsync(ctx.Arguments, ct); }
catch (Exception ex)
{
    logger?.LogError(ex, "Tool {Tool} lỗi khi thực thi", toolName);   // chi tiết chỉ vào log
    throw;
}
```

**Nguyên tắc "mặc định từ chối":** tool nào chưa được ghi vào bảng `ToolPermissions` (`:15-22`) thì bị chặn, kể cả khi người dùng có quyền khác. Thêm tool mới mà quên khai báo quyền thì tool đó vô dụng chứ không bị hở.

### Lỗi đi qua 3 lớp rồi mới tới màn hình

| Lớp | Việc làm | Chống lộ thế nào |
|---|---|---|
| `RbacFunctionInvoker` (`:51-55`) | Ghi log chi tiết rồi ném lại | Chi tiết chỉ nằm trong log |
| Framework (`ErpAgentService.cs:53`) | `IncludeDetailedErrors = false` | Mô hình chỉ nhận lỗi chung, không nhận câu lỗi gốc |
| `ErpAgentService` (`:146-152`) | Tạo sự kiện lỗi từ hằng `ToolFailedMessage` | Màn hình chỉ thấy `Tool gặp lỗi khi thực thi.` |

Ví dụ thật: hỏi `SP-999` (không tồn tại). Dữ liệu mẫu cố tình ném lỗi chứa chữ `SELECT ...` (`InMemoryErpDataService.cs:37`) để kiểm chứng. Kết quả chạy thật ba lần: màn hình chỉ hiện `[tool] get_stock -> LỖI: Tool gặp lỗi khi thực thi.`, không có `SELECT`.

### Lớp cuối: lỗi thoát ra khỏi cả luồng

Nếu tool lỗi liên tiếp quá 2 lần (`ErpAgentService.cs:52`), framework ném lỗi ra ngoài. `CliChatLoop` bắt lại và **không in nội dung lỗi gốc**:

```csharp
// code/src/ErpChatbot.Cli/CliRunner.cs:236-245
catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
{
    // Không in ex.Message: lỗi từ tool/ERP (ví dụ timeout mang SQL) có thể thoát ra theo đường này.
    WriteLine(ConsoleColor.Red, "\n[Mất kết nối tới Ollama hoặc ERP. Thử lại hoặc gõ /reset]");
}
catch (Exception)
{
    WriteLine(ConsoleColor.Red, "\n[Lỗi xử lý yêu cầu. Thử lại hoặc gõ /reset]");
}
```

Đã chạy thật: ép tool lỗi liên tục thì màn hình hiện đúng `[Lỗi xử lý yêu cầu. Thử lại hoặc gõ /reset]`.

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 6</span></div>
<div class="page-break"></div>

---

## 7. Hỏi duyệt y/n cho thao tác ghi

### Vấn đề là gì?

Tạo đề xuất mua hàng là thao tác **ghi**: làm sai thì có phiếu rác. Mô hình nhỏ đôi khi gọi nhầm. Chính sách đã chốt ngày 2026-11-18: **luôn hỏi** người dùng `y/n` trước, bất kể số lượng (`AutoApproveQuantityThreshold = 0`, `ErpOptions.cs:6-9`).

**Ẩn dụ:** nhân viên mua hàng muốn đặt hàng thì phải đưa phiếu cho chính bạn ký. Bạn không ký thì phiếu không đi, và nhân viên phải nói thật là "sếp (bạn) không ký", không được bịa là "trưởng phòng từ chối".

### Trình tự

```mermaid
sequenceDiagram
    participant U as Người dùng
    participant C as CliChatLoop
    participant S as ErpAgentService
    participant F as Framework
    participant L as Ollama
    U->>C: Tạo đề xuất mua 20 cái SP-003
    C->>S: RunStreamingAsync(handler)
    S->>F: chạy agent
    F->>L: gửi câu hỏi + tool
    L-->>F: xin gọi create_purchase_request(SP-003, 20)
    F-->>S: ToolApprovalRequestContent (chưa chạy tool)
    S->>S: kiểm quyền, kiểm số lượng, hỏi chính sách
    S-->>C: AgentApprovalRequiredEvent
    C->>U: [cần duyệt] ... Đồng ý? (y/n)
    U-->>C: y
    C-->>S: approved = true
    S->>F: gửi CreateResponse(true) trong ChatMessage mới
    F->>F: chạy tool (qua RbacFunctionInvoker)
    F->>L: kết quả tool
    L-->>F: câu trả lời cuối
    F-->>S: chữ + kết quả tool
    S-->>C: TextChunk + ToolExecution + TurnCompleted
```

### Flowchart quyết định cho từng yêu cầu duyệt

```mermaid
flowchart TD
    A[Có yêu cầu duyệt] --> B{User có PurchaseRequest:Create?}
    B -->|Không| R1[Từ chối, lý do: không có quyền]
    B -->|Có| C{Số lượng > 0?}
    C -->|Không| R2[Từ chối, lý do: số lượng không hợp lệ]
    C -->|Có| D{Chính sách có bắt hỏi?}
    D -->|Không: dưới ngưỡng| OK[Tự duyệt, cộng dồn số lượng lượt này]
    D -->|Có: mặc định luôn hỏi| E[Hỏi y/n qua handler]
    E -->|y| OK
    E -->|n hoặc không có handler| R3[Từ chối, lý do: người dùng tự từ chối]
```

### Code thật

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:66-80
public static bool EvaluateRequiresApproval(string toolName, IReadOnlyDictionary<string, object?>? arguments,
    int cumulativeTurnQty = 0, int threshold = ErpOptions.DefaultAutoApproveQuantityThreshold)
{
    if (toolName.Equals("create_purchase_request", StringComparison.OrdinalIgnoreCase))
    {
        if (arguments != null && arguments.TryGetValue("quantity", out var qtyObj))
        {
            if (int.TryParse(qtyObj?.ToString(), out int qty))
            {
                if (qty <= 0) return true;                       // số lượng xấu không được tự duyệt
                return (cumulativeTurnQty + qty) > threshold;    // threshold = 0 → luôn true
            }
        }
    }
    return true;                                                  // mặc định: hỏi
}
```

Với ngưỡng mặc định 0, mọi số lượng dương đều cho `true` (phải hỏi). Muốn tự duyệt lại thì đặt `Erp:AutoApproveQuantityThreshold` trong cấu hình.

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:223-233
// Mặc định từ chối an toàn nếu approvalHandler == null
approved = approvalHandler != null && await approvalHandler(approvalEvent);
if (approved) { turnCumulativePrQuantity += requestedQty; }
else
{
    // Nói rõ ai từ chối để model 3B không bịa "trưởng phòng không duyệt".
    rejectReason = "Người dùng đã tự từ chối thao tác này. Không phải do trưởng phòng hay người khác.";
}
```

```csharp
// code/src/ErpChatbot.Agent/Services/ErpAgentService.cs:237-245
if (!approved && toolCall != null) skipResultCallIds.Add(toolCall.CallId);   // đừng báo "tool đã chạy" nếu bị từ chối
approvalResponses.Add(req.CreateResponse(approved, rejectReason));            // gửi quyết định + lý do cho mô hình
// ... hết vòng foreach:
currentInput = new ChatMessage(ChatRole.User, approvalResponses);              // chạy tiếp vòng lặp với câu trả lời duyệt
```

Phía màn hình hỏi `y/n`:

```csharp
// code/src/ErpChatbot.Cli/CliRunner.cs:250-258
string argsStr = string.Join(", ", req.Arguments.Select(a => $"{a.Key}={a.Value}"));
Console.Write($"\n   [cần duyệt] {req.ToolName}({argsStr}). Đồng ý? (y/n): ");
string? response = Console.ReadLine()?.Trim().ToLowerInvariant();
bool approved = response == "y";      // chỉ đúng chữ "y" mới là đồng ý; "yes", Enter, rỗng đều là từ chối
```

Câu hỏi hiện **tham số thật** lấy từ lời gọi tool, không lấy từ lời mô hình nói, nên mô hình không thể "nói một đằng hỏi một nẻo".

### Bảng Input → Output

| Người dùng gõ | Quyết định | Phiếu | Mô hình được báo |
|---|---|---|---|
| `y` | duyệt | có tạo, mã `PR-xxxx` (`InMemoryErpDataService.cs:72-82`) | kết quả tool |
| `n`, Enter, `yes`, chữ khác | từ chối | **không** tạo | "Người dùng đã tự từ chối..." |
| (không có handler) | từ chối an toàn | không tạo | như trên |

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 7</span></div>
<div class="page-break"></div>

---

## 8. Ba kịch bản chạy thật

Tất cả lấy từ lần chạy thật với Ollama trên VPS (model `llama3.2:3b`, dữ liệu mẫu), các ngày 16/11, 18/11 và 30/11/2026.

### Kịch bản A — Câu hỏi đọc dữ liệu (kế toán hỏi công nợ)

```text
[accountant_user] Bạn: Công nợ KH-001 là bao nhiêu?
Trợ lý:
   [tool] get_customer_debt(customerCode=KH-001) -> ok (64ms)
Trợ lý: Công nợ của khách hàng KH-001 hiện tại là 45.000.000 VND, do hạn ngày 15/11/2026.
```

Luồng: mục 4 (đọc stream) → mục 5 (tool có mặt vì kế toán có `Debt:Read`) → mục 6 (invoker cho qua) → dữ liệu mẫu → định dạng tiền → mô hình chép lại số.

### Kịch bản B — Người không có quyền hỏi công nợ (kinh doanh)

```text
[sales_user] Bạn: Công nợ KH-001 là bao nhiêu?
Trợ lý:
   [tool] get_customer_debt -> LỖI: Người dùng 'sales_user' (vai trò: Sales) không có quyền 'Debt:Read' để thực thi tool 'get_customer_debt'.
Trợ lý: Xin lỗi, người dùng 'sales_user' không có quyền truy cập thông tin công nợ của khách hàng KH-001. Vui lòng liên hệ với người quản lý để được hỗ trợ.
```

Luồng: mô hình xin gọi `get_customer_debt` → `RbacFunctionInvoker` (mục 6, `:40-45`) chặn và trả lý do → mô hình đọc lý do và nói đúng. Không lộ số công nợ. Đo thật 8/8 lần. (Trước 2026-12-03 tool này bị ẩn, mô hình gọi nhầm `get_order_status` và chỉ báo "không tìm thấy".)

### Kịch bản C — Tạo đề xuất mua và từ chối

```text
[sales_user] Bạn: Tạo đề xuất mua 3 cái SP-003
Trợ lý:
   [cần duyệt] create_purchase_request(productCode=SP-003, quantity=3). Đồng ý? (y/n):
   -> Đã từ chối thực thi.
Trợ lý: Xin lỗi, tôi không thể tạo đề xuất mua 3 cái SP-003 vì người dùng đã tự từ chối thao tác này.
```

Luồng: mô hình xin gọi tool ghi → framework chặn lại và phát yêu cầu duyệt → mục 7: quyền ✔, số lượng ✔, chính sách "luôn hỏi" → người dùng gõ `n` → `CreateResponse(false, lý do)` → mô hình nhận lý do đúng nên trả lời đúng. Không có dòng `[tool] ... ok`, nghĩa là phiếu **không** được tạo.

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 8</span></div>
<div class="page-break"></div>

---

## 9. Giới hạn đã biết

| # | Giới hạn | Ở đâu | Ghi chú |
|---|---|---|---|
| 1 | Model 3B còn hay gọi nhầm tool, hoặc giải thích lý do từ chối chưa ổn định | `llama3.2:3b` | Đo 3 lần bấm `n`: 1 lần đúng, 2 lần nói chung chung. Dòng `-> Đã từ chối thực thi.` của màn hình luôn đúng |
| 2 | Thông báo thiếu quyền nêu cả tên tài khoản, vai trò và quyền; mô hình và người dùng đều đọc được | `RbacFunctionInvoker.cs:42-44` | Chấp nhận được cho công cụ nội bộ; nếu cần kín hơn thì rút gọn câu |
| 3 | Bước kiểm quyền lúc duyệt cố định theo `PurchaseRequest:Create` | `ErpAgentService.cs:182` | Thêm tool ghi khác cần xử lý lại chỗ này |
| 4 | Chưa lưu nhật ký lỗi, chưa có audit log ai duyệt gì | `Program.cs:22` | Dự kiến Ngày 3–4 |
| 5 | Chưa có hạn mức theo số tiền, chưa cộng dồn theo người dùng và ngày | `ErpOptions.cs:6-9` | Chính sách hiện tại: luôn hỏi |
| 6 | Dữ liệu là số mẫu trong bộ nhớ | `InMemoryErpDataService.cs` | Ngày 3 đổi sang API thật |
| 7 | Bình luận cũ ghi "tổng <= 50" còn sót | `ErpAgentService.cs:210` | Chỉ là chú thích, chưa sửa; ngưỡng thật đọc từ cấu hình |

### Đã kiểm chứng bằng test

| Nhóm | File test | Ví dụ |
|---|---|---|
| Chính sách duyệt | `ConditionalApprovalTests.cs` | mặc định luôn hỏi; ngưỡng 50 tự duyệt dưới ngưỡng |
| Luồng agent + duyệt | `ErpAgentServiceTests.cs` | người dùng từ chối thì mô hình được báo đúng lý do |
| Kiểm quyền và giấu lỗi | `RbacFunctionInvokerTests.cs` | tool lạ bị chặn; lỗi không lộ chữ `SELECT` |
| Công cụ | `ErpToolsTests.cs` | đủ 5 tool cho mọi vai trò; công nợ chỉ trả chuỗi đã định dạng |
| Màn hình | `CliChatLoopTests.cs`, `CliCommandHandlerTests.cs` | chỉ `y` mới là đồng ý; lỗi không in nguyên văn |

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 9</span></div>
<div class="page-break"></div>

---

## 10. Bảng tổng hợp Source Mapping và ẩn dụ chốt

### Source Mapping

| File (trong `code/src/`) | Lớp | Vai trò | Dòng chính |
|---|---|---|---|
| `ErpChatbot.Cli/Program.cs` | Cli | Lắp ráp DI, vòng lặp nhập, Ctrl+C | 22, 46-52, 77-101 |
| `ErpChatbot.Cli/CliRunner.cs` | Cli | Phân loại lệnh, in sự kiện, hỏi y/n, bắt lỗi | 61-158, 179-248, 250-269 |
| `ErpChatbot.Agent/Services/ErpAgentService.cs` | Agent | Dựng agent, vòng lặp stream, duyệt, sự kiện | 43-64, 66-80, 82-251 |
| `ErpChatbot.Agent/Tools/ErpTools.cs` | Agent | Định nghĩa 5 tool (đủ cho mọi vai trò), bọc duyệt | 11-56 |
| `ErpChatbot.Agent/Security/RbacFunctionInvoker.cs` | Agent | Bảng quyền, chặn mặc định, ghi log lỗi | 13, 15-22, 33-55 |
| `ErpChatbot.Core/Models/AgentEvents.cs` | Core | 4 loại sự kiện | 3-22 |
| `ErpChatbot.Core/Models/ErpOptions.cs` | Core | Ngưỡng duyệt (0), chỉ dẫn cho mô hình | 6-17 |
| `ErpChatbot.Core/Models/Rbac/UserContext.cs` | Core | 3 vai trò, 3 người dùng mẫu, đổi người | 7-42, 58-67 |
| `ErpChatbot.Core/Interfaces/IErpAgentService.cs` | Core | Hợp đồng: 1 phiên = 1 người dùng | 15-24 |
| `ErpChatbot.Infrastructure/Services/InMemoryErpDataService.cs` | Infrastructure | Dữ liệu mẫu, lỗi thử có chữ SELECT | 9-28, 37, 61-82 |
| `ErpChatbot.Infrastructure/Factories/ChatClientFactory.cs` | Infrastructure | Tạo khách Ollama, kiểm tra sức khỏe | 31-64, 66-90 |
| `ErpChatbot.Cli/appsettings.json` | Cli | Model, địa chỉ, ngưỡng 0, chỉ dẫn | 2-16 |

### Ẩn dụ chốt: quán cà phê có kiểm soát

- **Khách** gõ yêu cầu ở quầy (`Program.cs`, `CliRunner.cs`).
- **Nhân viên order** (mô hình) chỉ ghi phiếu, không nấu (`UseFunctionInvocation`).
- **Thực đơn chung** cho mọi khách (`ErpTools.cs` trả đủ 5 tool).
- **Bảo vệ kho** kiểm thẻ lần nữa trước khi lấy hàng (`RbacFunctionInvoker`).
- **Phiếu đắt tiền** phải có chữ ký của chính khách (bước `y/n`, `ErpAgentService.cs` mục duyệt).
- **Báo cáo sự cố** chỉ nói "có lỗi", không đọc nguyên văn cho khách nghe (`ToolFailedMessage`).
- **Sổ sách** hiện còn là sổ tập (dữ liệu mẫu); Ngày 3 đổi sang sổ thật của công ty.

<div class="page-footer"><span>Ngày 2 — Luồng thật chatbot ERP</span><span>Trang 10</span></div>
