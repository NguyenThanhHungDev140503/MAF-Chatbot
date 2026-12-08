// Ex3: Structured output với IChatClient: bắt mô hình trả về enum, record, danh sách thay vì đoạn văn
// Mục đích: dùng kết quả của mô hình trong code (rẽ nhánh, ghi form, hiển thị bảng) mà không phải tự cắt chuỗi.
using System.ClientModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

Console.OutputEncoding = Encoding.UTF8;

IChatClient client = CreateClient();
var options = new ChatOptions { Temperature = 0 }; // trích xuất dữ liệu: nhiệt độ 0 cho ổn định

// ---------- 1. Phân loại ý định: kết quả là một enum ----------
Console.WriteLine("== 1. Phân loại câu hỏi (enum) ==");
string[] questions =
[
    "SP-002 còn hàng không?",
    "Đơn DH-1001 giao chưa?",
    "Khách KH-01 còn nợ bao nhiêu?",
    "Đặt mua thêm 20 màn hình SP-003",
    "Hôm nay trời đẹp nhỉ",
];
foreach (string q in questions)
{
    ChatResponse<ErpIntent> r = await client.GetResponseAsync<ErpIntent>(
        $"Phân loại câu hỏi sau của người dùng ERP: {q}", options);
    Console.WriteLine($"  {q,-35} -> {r.Result}");
}

// ---------- 2. Trích xuất form: kết quả là một record ----------
Console.WriteLine("\n== 2. Trích phiếu đề xuất mua hàng từ câu chat (record) ==");
string chat = "Anh ơi đặt giúp em 20 cái màn hình SP-003, cần gấp trước 30/10 nhé, giao về kho Hà Nội";
ChatResponse<PurchaseDraft> draft = await client.GetResponseAsync<PurchaseDraft>(
[
    new(ChatRole.System, "Trích thông tin đề xuất mua hàng từ tin nhắn. Trường nào không có trong tin nhắn thì để null. Không đoán."),
    new(ChatRole.User, chat)
], options);

Console.WriteLine($"  JSON mô hình trả về: {draft.Text}");
// TryGetResult: không ném exception khi mô hình trả JSON hỏng (hay gặp với mô hình nhỏ)
if (draft.TryGetResult(out PurchaseDraft? pd) && pd is not null)
{
    Console.WriteLine($"  Mã SP     : {pd.ProductCode}");
    Console.WriteLine($"  Số lượng  : {pd.Quantity}");
    Console.WriteLine($"  Cần trước : {pd.NeedBy?.ToString("dd/MM/yyyy") ?? "(không nói)"}");
    Console.WriteLine($"  Ưu tiên   : {pd.Priority}");
    Console.WriteLine($"  Ghi chú   : {pd.Note}");
    // Kết quả của mô hình vẫn là ĐẦU VÀO KHÔNG TIN CẬY: kiểm tra trước khi ghi vào ERP
    List<string> errors = Validate(pd);
    Console.WriteLine(errors.Count == 0 ? "  -> Hợp lệ, có thể đưa lên form để người dùng bấm xác nhận" : $"  -> Lỗi: {string.Join("; ", errors)}");
}
else
{
    Console.WriteLine("  Mô hình không trả về JSON đúng dạng. Hỏi lại hoặc báo người dùng nhập form.");
}

// ---------- 3. Danh sách: đọc đơn hàng từ email lộn xộn, in thành bảng ----------
Console.WriteLine("\n== 3. Đọc email đặt hàng thành danh sách dòng (List<T> trong record) ==");
string email = """
    Chào phòng kinh doanh, Công ty An Phát muốn đặt: bàn phím SP-001 x 15,
    chuột SP-002 x 40 và thêm SP-004 x 200 sợi cáp. Cảm ơn!
    """;
ChatResponse<OrderRequest> order = await client.GetResponseAsync<OrderRequest>(
    $"Trích tên khách hàng và các dòng hàng (mã SP, số lượng) từ email sau:\n{email}", options);
PrintTable(order.Result);

// ---------- 4. Tự đặt ResponseFormat khi cần JSON thô (ví dụ trả thẳng cho frontend) ----------
Console.WriteLine("\n== 4. ChatResponseFormat.ForJsonSchema<T>() + tự deserialize ==");
var rawOptions = new ChatOptions { Temperature = 0, ResponseFormat = ChatResponseFormat.ForJsonSchema<PurchaseDraft>() };
ChatResponse raw = await client.GetResponseAsync("Cần 5 chuột SP-002, không gấp", rawOptions);
Console.WriteLine($"  {raw.Text}");
try
{
    PurchaseDraft? again = JsonSerializer.Deserialize<PurchaseDraft>(raw.Text, JsonSerializerOptions.Web);
    Console.WriteLine($"  -> {again}");
}
catch (JsonException ex) // ví dụ mô hình trả "needBy": "" hoặc "30/10" thay vì "2026-10-30"
{
    Console.WriteLine($"  -> JSON không khớp kiểu C#: {ex.Message}");
}

static List<string> Validate(PurchaseDraft d)
{
    List<string> e = [];
    if (!System.Text.RegularExpressions.Regex.IsMatch(d.ProductCode ?? "", @"^SP-\d{3}$")) e.Add("mã SP sai dạng");
    if (d.Quantity is <= 0 or > 1000) e.Add("số lượng phải từ 1 đến 1000");
    if (d.NeedBy is { } date && date < DateOnly.FromDateTime(DateTime.Today)) e.Add("ngày cần đã qua");
    return e;
}

static void PrintTable(OrderRequest o)
{
    Console.WriteLine($"  Khách hàng: {o.CustomerName}");
    Console.WriteLine($"  {"STT",-4}| {"Mã SP",-8}| {"Số lượng",9}");
    Console.WriteLine($"  {new string('-', 4)}+-{new string('-', 8)}+-{new string('-', 9)}");
    int i = 1;
    foreach (OrderLine l in o.Lines)
        Console.WriteLine($"  {i++,-4}| {l.ProductCode,-8}| {l.Quantity,9}");
}

static IChatClient CreateClient()
{
    string provider = Env("LLM_PROVIDER", "ollama");
    string model = Env("LLM_MODEL", "llama3.2");
    return provider switch
    {
        "ollama" => new OllamaApiClient(new Uri(Env("OLLAMA_ENDPOINT", "http://localhost:11434")), model),
        "openai" => new OpenAIClient(
                        new ApiKeyCredential(Env("OPENAI_API_KEY", "ollama")),
                        new OpenAIClientOptions { Endpoint = new Uri(Env("OPENAI_ENDPOINT", "http://localhost:11434/v1")) })
                    .GetChatClient(model).AsIChatClient(),
        _ => throw new InvalidOperationException($"LLM_PROVIDER không hợp lệ: {provider}")
    };
}

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

// ---- Kiểu dữ liệu: [Description] đi vào JSON schema, giúp mô hình hiểu từng trường ----
// JsonStringEnumConverter: enum đi dưới dạng chữ ("TonKho") thay vì số, mô hình hiểu tốt hơn
[JsonConverter(typeof(JsonStringEnumConverter<ErpIntent>))]
enum ErpIntent { TonKho, DonHang, CongNo, MuaHang, Khac }

[JsonConverter(typeof(JsonStringEnumConverter<Priority>))]
enum Priority { Cao, TrungBinh, Thap }

[Description("Phiếu đề xuất mua hàng nháp")]
record PurchaseDraft(
    [property: Description("Mã sản phẩm dạng SP-xxx")] string? ProductCode,
    [property: Description("Số lượng cần mua")] int Quantity,
    [property: Description("Ngày cần hàng, null nếu không nói")] DateOnly? NeedBy,
    [property: Description("Mức ưu tiên: gấp/khẩn = Cao")] Priority Priority,
    [property: Description("Ghi chú thêm, ví dụ nơi giao")] string? Note);

record OrderRequest(string CustomerName, List<OrderLine> Lines);
record OrderLine(string ProductCode, int Quantity);
