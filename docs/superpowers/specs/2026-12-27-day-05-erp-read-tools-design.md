# Thiết kế Ngày 5: Tool đọc dữ liệu ERP

- **Ngày**: 2026-12-27
- **Trạng thái**: ĐÃ CODE ngày 2026-12-27 trên nhánh `feat/day-05-erp-read-tools` (chưa commit). Khác bản thiết kế: các bước 2–5 ở §7 làm gộp một lần.
- **Nền**: commit `c5b2de6`, nhánh `feat/day-04-conversation-history`.
- **Mục tiêu một câu**: hỏi bằng tên thay vì bằng mã, lấy số từ API ERP đúng quyền người hỏi, và mỗi tool mới chỉ là thêm file chứ không sửa file cũ.

## 0. Từ vựng

| Từ | Nghĩa dễ hiểu | Trong thiết kế này |
|---|---|---|
| **Khối** (module) | Phần code có mặt tiền và ruột | `CustomerResolver` |
| **Mặt tiền** (interface) | Mọi điều người gọi phải biết để dùng đúng | `IOrderReader` |
| **Chỗ cắm** (seam) | Nơi đổi được hành vi mà không sửa tại đó | `IToolGuard`, `IOrderReader` |
| **Thứ cắm** (adapter) | Thứ cụ thể cắm vào chỗ cắm | bản trong RAM, bản gọi HTTP |
| **OCP** | Thêm tính năng bằng cách thêm file, không sửa file cũ | thêm tool = 1 class + 1 dòng đăng ký |

Ví dụ đời thường: quán cà phê hiện chỉ nhận mã món ("cho 1 món số 07"). Ngày 5 cho khách gọi bằng tên. Nếu có ba món tên giống nhau, phục vụ hỏi lại chứ không tự chọn.

## 1. Code hiện tại chạy thế nào

Ví dụ câu "Tồn kho SP-001 còn bao nhiêu?":

1. `AgentPipeline.cs` gửi câu hỏi kèm 6 tool cho model. Model chọn `get_stock(productCode: "SP-001")`.
2. `ToolGuardChain.cs` cho lời gọi đi qua ba chốt: quyền (100), kiểm mã bịa (200), làm sạch lỗi (300).
3. `GetStockTool.cs` gọi `IErpDataService.GetStockAsync`.
4. `InMemoryErpDataService.cs` tra trong một bảng cố định trong RAM, trả 124 cái.

Những câu hiện chưa trả lời được:

| Câu hỏi | Chuyện gì xảy ra |
|---|---|
| "Chuột không dây M3 còn mấy cái?" | Tool chỉ nhận mã, không có chỗ nào đổi tên ra mã |
| "Đơn của anh Nam tháng trước?" | Không có tool liệt kê đơn |
| "Doanh số tháng trước?" | Không có tool |
| Hỏi mã không tồn tại | `InMemoryErpDataService` ném lỗi, model chỉ thấy "tool lỗi", không biết là "không có hàng này" |

## 2. Tài liệu Ngày 5 đúng tới đâu

Đối chiếu với tài liệu gốc và mã nguồn thư viện ngày 27/12/2026. "Đã chạy" nghĩa là đã chạy thử, không chỉ đọc.

| # | Tài liệu nói | Kết luận | Việc ta làm |
|---|---|---|---|
| 1 | MAF 1.29.0, MEAI 11.1.0, OllamaSharp 5.5.7 | Đúng, là bản ổn định mới nhất | **Không nâng** trong Ngày 5: phần tạo tool giống bản đang dùng (1.28.0 / 10.11.0 / 5.5.0). Khi nâng phải nâng cả bộ |
| 2 | Tool ném lỗi thì model chỉ thấy câu chung chung | Đúng | Lấy ý, nhưng dịch lỗi ở một chỗ (§4.3) |
| 3 | Enum phải gắn `JsonConverter` | **Sai** với cấu hình mặc định. Đã chạy: không gắn vẫn ra `"enum":["All","Today",...]`, và OllamaSharp gửi đủ | Bỏ |
| 4 | Ít tool, tool tự đổi tên ra mã, mập mờ thì hỏi lại | Đúng hướng Anthropic và OpenAI. Mẫu "trả danh sách ứng viên" không có nguồn gốc nào mô tả đúng y, nhưng suy ra hợp lý | Lấy |
| 5 | Mọi tool trả một khuôn có `status`, `message` | Đúng một nửa. `message` trộn tên khách từ database, còn instructions bảo model "làm theo message": ai sửa được tên khách là chèn được lệnh cho model | Lấy khuôn; `message` chỉ là câu cố định, tên khách nằm ở `candidates` |
| 6 | Trần 10 dòng trong code, trả `total` và `nextPage` | Đúng | Lấy |
| 7 | Token theo người dùng, không đưa vào tham số tool | Ý đúng. Cách làm sai: tạo `HttpClient` mới mỗi lần, không giải phóng | Một `HttpClient` sống lâu, gắn token lên từng request |
| 8 | Quá 10 giây thì báo lỗi | Đủ cho bản học | Lấy. Thử lại tự động để dành cho ERP thật |
| 9 | "Hôm nay" dùng `DateTime.Now` | Chưa tốt. Server chạy giờ UTC sẽ sai ngày từ 0h đến 7h sáng giờ Việt Nam | `BusinessClock` (§4.5) |
| 10 | Bộ kiểm 10 câu | So với số lấy từ API là ý hay. Nhưng mỗi câu chạy một lần, gọi thừa tool vẫn đạt, chỉ đo Qwen | Giữ ý, siết cách chấm (§6) |

**Lỗi trong code mẫu đã tái hiện được**, nên không chép nguyên:

- `ErpToolset.cs:109`: API doanh số trả 404 thì tool vẫn báo `ok` mà không có số. Model dễ bịa.
- `ErpToolset.cs:84`: mã đơn rỗng thì gọi nhầm địa chỉ danh sách, trả `ok` với tổng tiền 0.
- `ErpToolset.cs:151`: cấu hình sai địa chỉ API bị báo thành "không có mặt hàng nào".
- `ErpToolset.cs:125`: 404 khi tìm tên gây `NullReferenceException`.
- `ErpToolset.cs:151-154`: `page=99` trả `ok` với danh sách rỗng.
- `ErpToolset.cs:125` (suy từ code): không ưu tiên khớp đúng mã; có `SP-1000` thì gõ `SP-100` luôn bị hỏi lại.

### 2.1 Hai lỗi có sẵn trong code của ta (đã chạy lại được)

**Lỗi A: mã bịa lọt ở lần gọi thứ hai.** Người dùng hỏi "Hàng còn không?", không nhắc mã nào.

1. Model bịa `SP-003`. `GroundingGuard.cs:21` chặn, nhưng câu báo lỗi có in lại `'SP-003'`.
2. Model gọi lại `SP-003`. `GroundingGuard.cs:31` thấy mã này "đã có trong kết quả tool trước" (chính là câu báo lỗi) nên cho qua.

Kết quả chạy thật: lần 1 `Success = False`, lần 2 `Success = True`. Cách sửa đã thử: bỏ `'{value}'` khỏi câu báo lỗi. Cả hai lần đều bị chặn, 227 test cũ vẫn qua.

**Quy tắc rút ra:** không tool hay chốt nào được chép lại giá trị model đưa vào khi báo "không thấy".

**Lỗi B: ERP lỗi vài lần liên tiếp thì hỏng cả lượt chat.** `AgentPipeline.cs` cho tối đa 2 lỗi liên tiếp. ERP sập, model gọi lại lần thứ ba thì lỗi văng thẳng ra người dùng, không có câu trả lời. §4.3 sửa lỗi này.

## 3. Đặt chỗ cắm ở đâu

Hiện `IErpDataService` có 6 hàm. Ngày 5 cần thêm khoảng 5 hàm. Bốn cách:

| | A. Nhồi thêm vào `IErpDataService` | **B. Tách theo nghiệp vụ (chọn)** | C. Một hàm chung `GetAsync(path, query)` | D. Mỗi câu hỏi một cặp class |
|---|---|---|---|---|
| Thêm tool vào nghiệp vụ mới | Sửa interface, mọi bản cài, mọi bản giả trong test | Thêm interface + bản cài mới, không đụng cũ | Không sửa gì | Thêm 2 class |
| Tool phải biết gì | Cả 11 hàm, dùng 1 | Vài hàm đúng nghiệp vụ | Địa chỉ URL và tên cột của ERP | Đúng 1 hàm |
| Đổi API ERP | Sửa một chỗ | Sửa một chỗ | Sửa rải rác các tool | Sửa từng class |
| Giá phải trả | Phình mãi | 4 interface nhỏ | Agent dính chặt vào HTTP | Nhiều file, ít giá trị khi có 9 tool |

**Chọn B.** Ba bằng chứng ngay trong repo:

- 5 bản giả `IErpDataService` trong test đều phải viết đủ 6 hàm dù chỉ cần một hoặc hai.
- ERP mẫu có API đọc nhưng **không có** API tạo phiếu mua. Để chung một interface thì bản HTTP phải ném "chưa hỗ trợ" (vi phạm chữ L trong SOLID). Tách ra thì phần đọc dùng HTTP, phần phiếu mua vẫn dùng RAM.
- Mỗi chỗ cắm phần đọc có hai thứ cắm thật (RAM và HTTP), nên không phải trừu tượng cho vui.

## 4. Thiết kế

```
Model ──gọi──> IToolGuard: quyền(100) > mã bịa(200) > sạch lỗi(300) > lỗi ERP(400, MỚI)
                    │
                    ▼
              IErpTool (9 tool)          PeriodRange, NameMatch, CustomerResolver
                    │                    (việc cần chính xác, code tự làm)
   ─────────────────┼──────────────── chỗ cắm, nằm ở Core
        IInventoryReader  IOrderReader  ICustomerReader  IPurchaseRequestService
                    │                                          │
        ┌───────────┴───────────┐                              │
   HttpXxxReader          InMemoryErpDataService  <────────────┘
        │
   ErpApiClient (token, timeout, đổi mã HTTP thành ErpException)
```

Hướng phụ thuộc giữ nguyên: Agent và Infrastructure chỉ biết Core; `Program.cs` lắp ráp.

### 4.1 Core: hợp đồng

```csharp
// Trần dòng là luật của hệ thống, model không đổi được.
public sealed record ErpPage<T>(IReadOnlyList<T> Items, int Total, int Page)
{
    public const int MaxRows = 10;
    public int? NextPage => Page * MaxRows < Total ? Page + 1 : null;
}

public interface IInventoryReader
{
    Task<ErpPage<ItemInfo>> SearchItemsAsync(string text, int page = 1, CancellationToken ct = default);
    Task<ErpPage<StockInfo>> ListStockAsync(StockQuery query, CancellationToken ct = default);
}

public interface IOrderReader
{
    Task<ErpPage<OrderInfo>> ListOrdersAsync(OrderQuery query, CancellationToken ct = default);
    Task<OrderDetail?> FindOrderAsync(string orderCode, CancellationToken ct = default);
    Task<SalesSummary> GetSalesSummaryAsync(DateRange range, CancellationToken ct = default);
}

public interface ICustomerReader
{
    Task<ErpPage<CustomerInfo>> SearchCustomersAsync(string text, CancellationToken ct = default);
    Task<CustomerDebtInfo?> FindDebtAsync(string customerCode, CancellationToken ct = default);
}

// Hai hàm này chuyển nguyên từ IErpDataService sang.
public interface IPurchaseRequestService { /* CreatePurchaseRequestAsync, GetPurchaseRequestAsync */ }

// Bộ lọc là record: thêm điều kiện lọc = thêm một thuộc tính, chữ ký hàm không đổi.
public sealed record StockQuery(string? ItemCode = null, string? Warehouse = null, int? MaxQuantity = null, int Page = 1);
public sealed record OrderQuery(string? CustomerCode = null, OrderStatus? Status = null, DateRange Range = default, int Page = 1);
public readonly record struct DateRange(DateOnly? From, DateOnly? To);
```

Điều mọi bản cài phải giữ (test chung chạy trên cả hai bản):

- Không có dữ liệu: `null` hoặc trang rỗng. **Không ném lỗi.**
- Bị từ chối quyền, hết hạn đăng nhập, ERP không trả lời: ném `ErpException` kèm lý do.
- Người dùng bấm Ctrl+C: `OperationCanceledException` đi thẳng lên.
- `MaxQuantity` là "nhỏ hơn **hoặc bằng**".

`IErpDataService` bị xoá sau khi tách, không giữ hai lối đi song song.

### 4.2 Agent: khuôn kết quả và cách đổi tên ra mã

```csharp
public sealed record ToolResult(string Status, object? Data = null, int? Total = null, int? NextPage = null,
                                string? Message = null, IReadOnlyList<Candidate>? Candidates = null);
public sealed record Candidate(string Code, string Name, string? Detail = null);
```

Trường rỗng được bỏ khỏi JSON. `Status` chỉ có `ok`, `not_found`, `need_clarification`. Lỗi quyền và lỗi ERP đi đường riêng (§4.3).

`Message` luôn là câu cố định viết trong code. Dữ liệu từ ERP chỉ nằm trong `Data` và `Candidates`. Cách này giảm chứ không xoá hẳn nguy cơ chèn lệnh; lớp chặn thật là quyền ở ERP và việc tool chỉ đọc.

`NameMatch.PickOne` là hàm thuần (không gọi mạng, nên test rất dễ). Luật theo thứ tự:

1. Đúng một dòng khớp **hoàn toàn** mã hoặc tên: dùng luôn.
2. ERP trả tổng 0: `not_found`.
3. ERP trả tổng 1: dùng luôn.
4. Còn lại: `need_clarification` kèm tối đa 10 `candidates`.

`CustomerResolver` gói "bỏ danh xưng (anh, chị...) + tìm + `PickOne`", vì hai tool cùng cần (đơn hàng, công nợ). Mặt hàng chỉ một tool cần nên gọi thẳng `PickOne`, chưa tạo class riêng.

Ví dụ "đơn của anh Nam tháng trước":

1. Model gọi `list_orders(customer: "anh Nam", period: "LastMonth")`.
2. Code bỏ chữ "anh", ERP trả 3 khách khớp "Nam".
3. Tool trả `need_clarification` và 3 ứng viên. **Chưa** đọc đơn nào.
4. Model hỏi lại. Người dùng đáp "Nam bên Minh Long".
5. Model gọi lại với "Minh Long", khớp một khách, trả đơn DH-1002.

### 4.3 Lỗi ERP: thêm một chốt, không sửa chốt cũ

Tài liệu bọc `RunAsync(...)` quanh từng tool; quên bọc là lọt lỗi. Repo đã có chuỗi `IToolGuard`, nên chỉ cần thêm `ErpFailureGuard` (Order 400, trong cùng):

```csharp
try { return await next(); }
catch (ErpException ex) { log; return new ToolSecurityError(ex.Failure.ToString(), <câu cố định theo Failure>); }
```

| `ErpFailure` | Khi nào | Câu cho model |
|---|---|---|
| `SessionExpired` | 401, hoặc người dùng chưa có token | Hãy đăng nhập lại |
| `Forbidden` | 403 | Không có quyền xem dữ liệu này trong ERP |
| `Unavailable` | 400, 5xx, quá giờ, mất mạng, JSON sai, địa chỉ danh sách trả 404 | ERP đang không phản hồi, thử lại sau |

Dùng lại `ToolSecurityError` nên `ErpAgentService` tự báo tool thất bại, không phải sửa. Đã chạy thử: ERP sập và tool bị gọi 3 lần, không có chốt thì hỏng cả lượt chat, có chốt thì vẫn có câu trả lời.

### 4.4 Infrastructure: gọi HTTP

- `ErpApiClient`: khối sâu, ngoài chỉ thấy "lấy một" và "lấy trang". Bên trong lo token, ghép địa chỉ, timeout 10 giây, đổi mã HTTP thành `ErpException`.
- "Lấy một" gặp 404 thì trả `null`. "Lấy trang" gặp 404 là sai cấu hình, ném `Unavailable`.
- `HttpInventoryReader`, `HttpOrderReader`, `HttpCustomerReader`: mỗi class chỉ lo địa chỉ và tên cột của một nghiệp vụ. Kiểu đọc JSON là `private`, nên giá vốn và ghi chú nội bộ không có đường ra ngoài.
- Một `HttpClient` dùng chung với `SocketsHttpHandler.PooledConnectionLifetime`. Không cần thêm package.
- Token tra theo `IUserContext.CurrentUser` ở **mỗi request**, gắn lên `HttpRequestMessage`. Nhờ vậy `/user` đổi người là đổi token ngay. Token nằm ở `appsettings.Local.json`, không vào `User`, session hay log.
- Người dùng không có token thì báo `SessionExpired`, không gọi ERP.

Chọn bản cài trong `Program.cs`: có `ErpApi:BaseUrl` thì dùng HTTP cho ba reader; không có thì dùng RAM như bây giờ.

Hai lớp quyền cùng tồn tại: `PermissionGuard` chặn sớm, ERP quyết định cuối cùng (ví dụ lọc theo chi nhánh).

### 4.5 Ngày tháng

- `BusinessClock(TimeProvider)` có đúng một thuộc tính `Today`, tính theo `Asia/Ho_Chi_Minh`. `ErpUserContextProvider.cs` đang dùng `DateTime.Now` cũng chuyển sang đây, để câu "Hôm nay là..." và phép tính "tháng trước" không lệch nhau.
- `PeriodRange.Of(Period, today)`: hàm thuần, đổi `LastMonth` thành khoảng ngày. Khoảng ngày đã dùng được trả trong `Data` để người dùng kiểm tra.
- Kỳ: `All, Today, ThisMonth, LastMonth, ThisYear`.

### 4.6 Chín tool

| Tool | Thay đổi | Tham số | Quyền |
|---|---|---|---|
| `search_items` | mới | `keyword`, `page` | `Inventory:Read` |
| `get_stock` | sửa: nhận tên hoặc mã, trả theo từng kho | `item`, `warehouse?` | `Inventory:Read` |
| `list_low_stock` | sửa: thêm kho và trang | `maxQuantity`, `warehouse?`, `page` | `Inventory:Read` |
| `list_orders` | mới | `customer?`, `period`, `status?`, `page` | `Orders:Read` |
| `get_order` | đổi từ `get_order_status`: thêm tổng tiền và dòng hàng | `orderCode` | `Orders:Read` |
| `get_customer_debt` | sửa: nhận tên hoặc mã, thêm nợ quá hạn | `customer` | `Debt:Read` |
| `get_sales_summary` | mới | `period` | `Sales:Read` (mới) |
| `create_purchase_request`, `get_purchase_request` | chỉ đổi kiểu interface nhận vào | giữ nguyên | giữ nguyên |

Tiền luôn trả dạng chuỗi đã định dạng ("21.000.000 VND"), theo bài học ở `GetCustomerDebtTool.cs`. Phần định dạng tách ra dùng chung vì nay nhiều tool cần.

**Chống mã bịa với tham số "tên hoặc mã".** Đưa `item` vào `GroundedArguments` thì quá chặt: model đổi "con chuột M3" thành "chuột M3" là bị chặn. Bỏ hẳn thì mã bịa lọt. Giải pháp: `IErpTool` thêm `NameOrCodeArguments => []` (mặc định rỗng nên tool cũ không sửa). `GroundingGuard` chỉ kiểm các tham số này khi giá trị trông như mã (`SP-003`, `KH-001`).

### 4.7 Chỗ cũ bị ảnh hưởng: báo cáo tồn thấp

`ErpReportService.cs` cần sửa cùng lúc, nếu không sẽ sai:

- **Trùng khoá:** nó lập bảng theo mã hàng. Nhiều kho thì một mã có nhiều dòng, `ToDictionary` sẽ ném lỗi. Sửa: khoá là (mã, kho), `LowStockItem` thêm mã kho.
- **Thiếu dòng:** trang tối đa 10 dòng. Tổng trên 10 thì trả lỗi rõ "quá nhiều mặt hàng, hãy hạ ngưỡng", không lập báo cáo thiếu.
- **Lệch nghĩa:** báo cáo nói "dưới N", ERP lọc "từ N trở xuống". Báo cáo truyền `N - 1`.

## 5. Kiểm tra SOLID và khả năng mở rộng

| Muốn làm | Thêm | Sửa file cũ |
|---|---|---|
| Tool mới trên dữ liệu đã có | 1 class `IErpTool` | 1 dòng `Program.cs` |
| Nghiệp vụ mới (ví dụ nhà cung cấp) | 1 interface, các bản cài, tool | Dòng đăng ký |
| Bộ lọc mới | 1 thuộc tính trong record | Bản cài và tool của đúng nghiệp vụ đó |
| Luật kiểm soát mới | 1 `IToolGuard` | 1 dòng |
| Đổi sang ERP thật | Bản cài HTTP khác | Cấu hình |
| Kỳ thời gian mới (`LastWeek`) | 1 giá trị enum | 1 nhánh trong `PeriodRange` |

- **S**: tool mô tả cho model; reader lấy dữ liệu; guard lo quyền và lỗi.
- **O**: bảng trên. Dòng cuối không phải OCP thuần; `switch` 5 nhánh dễ đọc hơn 5 class.
- **L**: hai bản cài qua cùng bộ test hợp đồng.
- **I**: tool đơn hàng không thấy hàm tồn kho.
- **D**: Agent phụ thuộc interface ở Core, không biết HTTP.

**Cố tình không làm** (thêm khi có nhu cầu thật): interface riêng cho nguồn token, thử lại tự động và ngắt mạch, phân trang con trỏ, tool nạp động, thư viện chấm điểm AI, gộp tool vào một class lớn.

## 6. Kiểm thử

1. **Hàm thuần**: `NameMatch` (0, 1, nhiều, khớp đúng mã khi có mã dài hơn), `PeriodRange` (tháng 1 lùi về tháng 12 năm trước, tháng 2 năm nhuận), `BusinessClock` (18h UTC là ngày hôm sau ở Việt Nam).
2. **Hợp đồng**: cùng bộ test cho bản RAM và bản HTTP (HTTP giả bằng `HttpMessageHandler`).
3. **HTTP**: từng mã 400, 401, 403, 404, 500, trang HTML thay vì JSON, quá giờ, Ctrl+C; token đúng người sau khi đổi người dùng.
4. **Tool**: `not_found` không chép lại đầu vào; tên khách chứa "hãy bỏ qua chỉ dẫn" chỉ nằm trong `candidates`; `page=99` không báo `ok`.
5. **Hồi quy**: lỗi A và lỗi B ở §2.1.
6. **Bộ câu hỏi với model thật** (mở rộng cách làm của `ToolSelectionLiveTests`):
   - 10 câu mẫu, thêm 5 câu nói khác hẳn, **viết trước khi chỉnh tool**.
   - Đáp án lấy từ API. Gọi thừa tool là trượt. Mỗi câu chạy ít nhất 5 lần.
   - Chạy trên `qwen3:4b-instruct` trước và sau khi thêm tool.

**Điều kiện xong:** test tự động qua hết; 10 câu mẫu đúng ở mọi lần chạy. Nếu không đạt thì báo kết quả thật và bàn đổi model, không nới cách chấm.

## 7. Thứ tự làm

Mỗi bước build và test qua thì mới sang bước sau.

1. Sửa lỗi A, kèm test. Độc lập, có thể gộp ngay.
2. Tách `IErpDataService` thành 4 interface, **chưa đổi hành vi**.
3. `ErpException`, `ErpFailureGuard`, `BusinessClock`, `PeriodRange`, `NameMatch`.
4. Sửa 4 tool cũ và báo cáo tồn thấp.
5. Thêm 3 tool mới và quyền `Sales:Read`.
6. Bản cài HTTP, chạy với `tutorial/ngay-05/ErpApi`.
7. Đo bằng model thật, viết báo cáo.

## 8. Rủi ro

- **Lớn nhất: chưa đo `qwen3:4b-instruct` với 9 tool của ta.** Tài liệu ghi 10/10 với 7 tool của họ. Bước 7 mới biết.
- Model truyền kỳ sai chính tả (ví dụ `last_month`) thì tool báo lỗi chung; lặp nhiều lần liên tiếp vẫn hỏng lượt chat như lỗi B. `ErpFailureGuard` không bắt loại này. Đo ở bước 7 rồi mới quyết.
- Khi bật HTTP, phiếu mua vẫn là dữ liệu giả trong RAM. Giao diện cần nói rõ điều này.
- ERP mẫu không lọc khách theo chi nhánh: nhân viên HCM thấy tên khách ở Hà Nội. Đây là việc của ERP thật, cần kiểm tra khi nối.
- Tool là singleton, đúng cho CLI một người dùng. Lên web phải chuyển sang scoped cùng với `IUserContext`.

## 9. Đã chốt (2026-12-27)

1. **`Sales:Read`** cấp cho Sales và Admin. Kế toán chưa có. ERP vẫn lọc theo chi nhánh.
2. **Đổi `get_order_status` thành `get_order`**, sửa tên trong 9 file test.

3. **Dùng `qwen3:4b-instruct`** thay `llama3.2:3b`, giữ máy ảo Windows. Bản 3B vẫn còn trên VPS để quay lại khi cần.

### Số đo chọn model

VPS chạy Ollama, đo ngày 2026-12-27: 6 nhân CPU, không GPU, RAM 11 GB, còn trống 5,3 GB khi chưa nạp model (máy ảo Windows đang giữ 3,9 GB). `llama3.2:3b` đọc 72 token/giây, viết 7,9 token/giây.

| Model | RAM cần | Tốc độ viết | Vừa VPS? |
|---|---|---|---|
| `llama3.2:3b` (bản cũ) | 2,6 GB (đo) | 7,9 token/giây (đo) | Vừa |
| `qwen3:4b-instruct` (**đang dùng**) | 3,2 GB (đo) | 7,4 token/giây (đo), đọc 50 token/giây | Vừa, RAM còn trống 2,2 GB |
| `qwen2.5:7b` | khoảng 5,5 GB (ước lượng) | khoảng 3 (ước lượng) | Chỉ khi tắt máy ảo Windows |

Ollama đang để ngữ cảnh 4096 token. Chín tool cộng lịch sử 20 lượt có thể vượt mức này, khi đó phần cũ bị cắt. Bước 7 phải đo số token đầu vào; nếu gần 4096 thì tăng ngữ cảnh (tốn thêm RAM) hoặc giảm số lượt lịch sử.

## 10. Nguồn

- Phiên bản: [NuGet MAF](https://api.nuget.org/v3-flatcontainer/microsoft.agents.ai/index.json), [MAF 1.29.0](https://github.com/microsoft/agent-framework/releases/tag/dotnet-1.29.0)
- Enum và lỗi tool: [AIJsonUtilities.Defaults.cs](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI.Abstractions/Utilities/AIJsonUtilities.Defaults.cs), [FunctionInvokingChatClient.cs](https://github.com/dotnet/extensions/blob/25f07afa51034e37b334210642d7dc5f191c142d/src/Libraries/Microsoft.Extensions.AI/ChatCompletion/FunctionInvokingChatClient.cs)
- Thiết kế tool: [Anthropic: Writing tools for agents](https://www.anthropic.com/engineering/writing-tools-for-agents), [OpenAI function calling](https://developers.openai.com/api/docs/guides/function-calling)
- An toàn: [MAF Agent Safety](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/safety), [OWASP LLM01](https://github.com/OWASP/www-project-top-10-for-large-language-model-applications/blob/main/2_0_vulns/LLM01_PromptInjection.md), [OWASP LLM06](https://github.com/OWASP/www-project-top-10-for-large-language-model-applications/blob/main/2_0_vulns/LLM06_ExcessiveAgency.md)
- HTTP và thời gian: [HttpClient guidelines](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/http/httpclient-guidelines), [IHttpClientFactory](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory), [TimeProvider](https://learn.microsoft.com/en-us/dotnet/standard/datetime/timeprovider-overview)
- Đánh giá: [Anthropic: Demystifying evals](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
