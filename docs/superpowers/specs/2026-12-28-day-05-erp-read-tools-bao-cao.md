# Báo cáo Ngày 5: Tool đọc dữ liệu ERP

- **Ngày**: 2026-12-28
- **Nhánh**: `feat/day-05-erp-read-tools` (tạo từ `feat/day-04-conversation-history`), **chưa commit**
- **Thiết kế**: [2026-12-27-day-05-erp-read-tools-design.md](2026-12-27-day-05-erp-read-tools-design.md)

## A. Tóm tắt

Trợ lý nay trả lời được khi hỏi bằng **tên** thay vì mã, lấy được số từ API ERP đúng quyền người hỏi, và hỏi lại khi tên mập mờ.

Ví dụ đời thường: trước đây quán chỉ nhận mã món. Nay khách gọi bằng tên, ba món trùng tên thì phục vụ hỏi lại.

- 9 tool (thêm `search_items`, `list_orders`, `get_sales_summary`; đổi `get_order_status` thành `get_order`).
- Đọc ERP qua HTTP khi có `ErpApi:BaseUrl`, không thì dùng dữ liệu giả trong RAM như cũ.
- Vá 2 lỗi có sẵn: mã bịa lọt ở lần gọi thứ hai; ERP lỗi liên tiếp làm hỏng lượt chat.
- Model đổi từ `llama3.2:3b` sang `qwen3:4b-instruct`.

## B. Chi tiết code

### B.1 Tách hợp đồng ERP theo nghiệp vụ

`code/src/ErpChatbot.Core/Interfaces/ErpReaders.cs` thay cho `IErpDataService` (đã xoá):

```csharp
public interface IInventoryReader   // hàng hoá, tồn kho
public interface IOrderReader       // đơn hàng, doanh số
public interface ICustomerReader    // khách, công nợ
public interface IPurchaseRequestService   // phiếu mua (ghi)
```

Lý do: API mẫu không có chỗ tạo phiếu mua. Nếu để chung một interface thì bản HTTP phải ném "chưa hỗ trợ". Quy ước chung cho mọi bản cài: không có dữ liệu thì trả `null` hoặc rỗng; bị từ chối hay mất kết nối thì ném `ErpException`.

### B.2 Đổi tên ra mã, không tự chọn khi mập mờ

`code/src/ErpChatbot.Agent/Tools/ToolResult.cs:35-57` (`NameMatch.PickOne`). Thứ tự luật: khớp đúng mã hoặc tên thì dùng; không có thì `not_found`; đúng một thì dùng; nhiều hơn thì `need_clarification` kèm danh sách `candidates`.

```csharp
var (match, stop) = await CustomerResolver.ResolveAsync(customers, customer, ct);
if (match is null) return stop!;   // trả câu hỏi lại, chưa đọc đơn hay nợ nào
```

Quyết định: `Message` luôn là câu cố định, tên lấy từ database chỉ nằm trong `Data` và `Candidates`. Nhờ vậy tên khách không bị đọc như một lệnh cho model.

### B.3 Lỗi mã bịa lọt ở lần thứ hai

`code/src/ErpChatbot.Agent/Security/GroundingGuard.cs:43`. Trước đây câu báo lỗi in lại mã model bịa, nên lần gọi sau mã đó "đã xuất hiện". Nay câu báo lỗi không chép lại giá trị.

Cùng file, dòng 25-37: tham số nhận "tên hoặc mã" chỉ bị kiểm khi giá trị trông như mã (`SP-003`). Tên được model viết gọn vẫn đi qua.

### B.4 Lỗi ERP thành câu đọc được

`code/src/ErpChatbot.Agent/Security/ErpFailureGuard.cs:8-23` là chốt mới, thêm vào chuỗi có sẵn:

```csharp
catch (ErpException ex)
{
    logger?.LogError(ex, ...);                 // chi tiết kỹ thuật chỉ vào log
    return new ToolSecurityError(ex.Failure.ToString(), MessageFor(ex.Failure));
}
```

Thêm chốt này không phải sửa chốt cũ.

### B.5 Gọi HTTP

`code/src/ErpChatbot.Infrastructure/Http/ErpApiClient.cs`:

- Dòng 36, 50: token tra theo người đang chat, gắn lên **từng request**. `/user` đổi người là đổi token ngay.
- Dòng 22: thiếu cột trong JSON là lỗi, không âm thầm thành số 0.
- Dòng 53: chỉ "tìm một bản ghi" mới coi 404 là không có. 404 ở danh sách là sai cấu hình.

`Http/HttpErpReaders.cs`: kiểu đọc JSON là `private`, nên giá vốn và ghi chú nội bộ không đi ra ngoài. Mã chứa ký tự lạ như `..` không được gửi đi.

### B.6 Thêm tool mới bây giờ tốn gì

Một class `IErpTool` và một dòng ở `Program.cs:84-92`.

### B.7 Báo cáo tồn thấp

`Services/ErpReportService.cs:35-49`: khoá gồm cả mã kho, trên 10 dòng thì báo lỗi thay vì lập báo cáo thiếu, và truyền `ngưỡng - 1` vì ERP lọc "nhỏ hơn hoặc bằng".

## C. Kiểm thử

### Test tự động

277 qua, 0 trượt, 3 bỏ qua (cần model thật). Test mới chính:

| File | Kiểm gì |
|---|---|
| `Agent/ErpReadToolsTests.cs` | Chọn bản ghi, tính kỳ (cả năm nhuận), ngày theo giờ Việt Nam, không chép lại mã, lỗi ERP, quyền doanh số |
| `Infrastructure/HttpErpReaderTests.cs` | Mã 400/401/403/404/500, trang HTML, quá giờ, người dùng hủy, token sau khi đổi người |
| `Agent/ToolGuardChainTests.cs` | `Grounding_ErrorMessageIsNotEvidence_SecondAttemptStillRejected` |

Test lỗi mã bịa đã được thấy trượt trước khi sửa. Các test của phần mới được viết trước code, nhưng mình không chạy để thấy trượt (khi đó chưa biên dịch được).

**Test cũ đã sửa** do thiết kế đổi, không nới tiêu chí: tên tool và tham số mới; bản giả ERP kế thừa `DelegatingErp`; mã không tồn tại nay trả rỗng thay vì ném lỗi; báo cáo tồn thêm mã kho; tool `get_order` thay `get_stock` trong các test "mã bắt buộc".

### Model thật (`qwen3:4b-instruct`, ERP mẫu qua HTTP)

| Phép đo | Kết quả |
|---|---|
| 15 câu hỏi, mỗi câu 5 lần | **75/75** |
| Chọn đúng tool, 14 câu x 3 lần | 42/42 |
| Báo cáo tồn thấp | 6/6 |

Cách chấm: gọi đúng một tool và câu trả lời chứa đúng số lấy từ API.

Lần chạy đầu đạt 14/15: câu 11 gọi thừa `search_items`. Mình sửa mô tả hai tool rồi mới đo 75/75. Vì vậy **câu 11 không còn là câu "chưa từng thấy"**.

Đã chạy tay CLI: tồn kho, "anh Nam", đổi người dùng, doanh số, và ERP bị tắt.

## D. Khó khăn và cách giải quyết

| Vấn đề | Cách xử lý |
|---|---|
| `dotnet test` thỉnh thoảng sập "Internal CLR error" (lỗi có từ trước Ngày 5) | Đo theo nhóm 3 câu, chỉ chạy lại nhóm bị sập; câu trượt vẫn tính trượt. **Chưa tìm ra nguyên nhân** |
| Máy chủ T3 khởi động lại, phép đo mất | Dựng lại ERP mẫu, đo lại từ đầu |
| Bản giả ERP trong test phải viết đủ mọi hàm | Một lớp `DelegatingErp`, mỗi test chỉ ghi đè hàm cần |

Khác thiết kế: các bước 2-5 ở §7 làm gộp một lần.

## E. Cải tiến

- **Bảo mật:** vá mã bịa; DTO chỉ lấy cột cần; chặn mã lạ trong đường dẫn; thiếu token thì không gọi ERP.
- **Bền hơn:** ERP sập vẫn có câu trả lời; thiếu cột không thành số 0.
- **Dễ mở rộng:** interface nhỏ theo nghiệp vụ, tool và chốt kiểm soát là thứ cắm thêm.
- **Đúng ngày:** tính theo giờ Việt Nam.

## F. Công cụ

- **Phát triển:** C#, .NET 10, Microsoft.Agents.AI 1.28.0, Microsoft.Extensions.AI 10.11.0, OllamaSharp 5.5.0 (không thêm package).
- **Kiểm thử:** xUnit, FluentAssertions, `HttpMessageHandler` giả, ERP mẫu `tutorial/ngay-05/ErpApi`.
- **Model:** Ollama trên VPS (chạy CPU), `qwen3:4b-instruct`.
- **Triển khai, giám sát:** không đổi.

## Còn lại và rủi ro

- **Ngữ cảnh 4096 token** của Ollama: với 9 tool, mỗi lần gọi ước chừng 1.500-2.500 token. Hội thoại dài có thể bị cắt phần cũ. Chưa đo hội thoại nhiều lượt.
- Model đôi khi chép cả câu "không đoán số liệu" ra cho người dùng.
- Phiếu đề xuất mua vẫn là dữ liệu giả, kể cả khi bật HTTP.
- ERP mẫu không lọc khách hàng theo chi nhánh; ERP thật cần kiểm tra.
- Thay đổi đụng phân quyền: nên chạy `codex review` trước khi commit.
