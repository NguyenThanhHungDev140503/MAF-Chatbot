// ErpApi: ERP giả lập để học. Đóng vai "Web API có sẵn" của ERP thật: phân quyền, phân trang, trả về bản ghi đầy đủ cột.
// Chạy: dotnet run --project ErpApi   (mặc định http://localhost:5080)
// Mỗi người dùng một token. Token ở đây là chuỗi cố định cho dễ học; ERP thật dùng JWT hoặc cookie.
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("ERP_URL") ?? "http://localhost:5080");
var app = builder.Build();

// ---- Đăng nhập: token -> người dùng. Thiếu hoặc sai token thì 401 ----
app.Use(async (ctx, next) =>
{
    string token = ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", "");
    if (!Db.Users.TryGetValue(token, out ErpUser? user))
    {
        ctx.Response.StatusCode = 401;
        return;
    }
    ctx.Items["user"] = user;
    await next();
});

app.MapGet("/api/items", (string? q, int page = 1, int pageSize = 50) =>
    Paged.Of(Db.Items.Where(i => Db.Match(q, i.ItemCode, i.ItemName)).OrderBy(i => i.ItemCode), page, pageSize));

app.MapGet("/api/stock", (string? itemCode, string? warehouse, int? maxQty, int page = 1, int pageSize = 50) =>
    Paged.Of(Db.Stock
        .Where(s => itemCode is null || s.ItemCode.Equals(itemCode, StringComparison.OrdinalIgnoreCase))
        .Where(s => warehouse is null || s.WarehouseCode.Equals(warehouse, StringComparison.OrdinalIgnoreCase))
        .Where(s => maxQty is null || s.QtyOnHand <= maxQty)
        .OrderBy(s => s.QtyOnHand).ThenBy(s => s.ItemCode), page, pageSize));

app.MapGet("/api/customers", (string? q, int page = 1, int pageSize = 50) =>
    Paged.Of(Db.Customers.Where(c => Db.Match(q, c.CustomerCode, c.CustomerName, c.ContactName)).OrderBy(c => c.CustomerCode), page, pageSize));

// Nhân viên kinh doanh chỉ thấy đơn của chi nhánh mình. ERP lọc, chatbot không phải lọc lại.
app.MapGet("/api/orders", (HttpContext ctx, string? customerCode, string? status, DateOnly? from, DateOnly? to, int page = 1, int pageSize = 50) =>
    Paged.Of(Db.VisibleOrders(ctx)
        .Where(o => customerCode is null || o.CustomerCode.Equals(customerCode, StringComparison.OrdinalIgnoreCase))
        .Where(o => status is null || o.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
        .Where(o => from is null || o.OrderDate >= from)
        .Where(o => to is null || o.OrderDate <= to)
        .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.OrderCode), page, pageSize));

app.MapGet("/api/orders/{code}", (HttpContext ctx, string code) =>
    Db.VisibleOrders(ctx).FirstOrDefault(o => o.OrderCode.Equals(code, StringComparison.OrdinalIgnoreCase)) is { } o
        ? Results.Ok(o) : Results.NotFound());

app.MapGet("/api/receivables/{customerCode}", (HttpContext ctx, string customerCode) =>
{
    if (!((ErpUser)ctx.Items["user"]!).CanViewReceivables) return Results.StatusCode(403);
    return Db.Receivables.FirstOrDefault(r => r.CustomerCode.Equals(customerCode, StringComparison.OrdinalIgnoreCase)) is { } r
        ? Results.Ok(r) : Results.NotFound();
});

app.MapGet("/api/sales/summary", (HttpContext ctx, DateOnly from, DateOnly to) =>
{
    var orders = Db.VisibleOrders(ctx).Where(o => o.OrderDate >= from && o.OrderDate <= to && o.Status != "Cancelled").ToList();
    return new { from, to, orderCount = orders.Count, totalAmount = orders.Sum(o => o.TotalAmount) };
});

Console.WriteLine($"ERP giả lập đang chạy. Token mẫu: {string.Join(", ", Db.Users.Keys)}");
app.Run();

record ErpUser(string Login, string FullName, string? Branch, bool CanViewReceivables); // Branch null = thấy mọi chi nhánh
record Item(string ItemCode, string ItemName, string Unit, string GroupCode, decimal CostPrice, decimal SalePrice, string SupplierCode, string CreatedBy, DateTime CreatedAt);
record StockRow(string ItemCode, string ItemName, string WarehouseCode, string WarehouseName, int QtyOnHand, int QtyReserved, string Unit, decimal CostPrice, string BinLocation, string LastCountedBy, DateTime LastCountedAt, Guid RowId);
record Customer(string CustomerCode, string CustomerName, string ContactName, string Phone, string TaxCode, string BankAccount, string Address, string Branch, string InternalNote);
record OrderLine(string ItemCode, string ItemName, int Qty, decimal UnitPrice);
record Order(string OrderCode, string CustomerCode, string CustomerName, string ContactName, DateOnly OrderDate, DateOnly? DeliveryDate, string Status, decimal TotalAmount, decimal CostAmount, string Branch, string SalesLogin, string InternalNote, Guid RowId, List<OrderLine> Lines);
record Receivable(string CustomerCode, string CustomerName, decimal TotalDebt, decimal OverdueDebt, DateOnly? OldestDueDate, decimal CreditLimit, string BankAccount);

record Paged<T>(int Page, int PageSize, int Total, List<T> Items);
static class Paged
{
    public static Paged<T> Of<T>(IEnumerable<T> source, int page, int pageSize)
    {
        var all = source.ToList();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        return new(page, pageSize, all.Count, all.Skip((page - 1) * pageSize).Take(pageSize).ToList());
    }
}

static class Db
{
    public static readonly Dictionary<string, ErpUser> Users = new()
    {
        ["demo-hung"] = new("hung", "Hùng (quản lý kinh doanh)", null, true),
        ["demo-lan"] = new("lan", "Lan (nhân viên kinh doanh HCM)", "HCM", false),
    };

    public static readonly List<Item> Items =
    [
        NewItem("SP-001", "Bàn phím cơ K87", "cái", 620_000, 890_000),
        NewItem("SP-002", "Chuột không dây M3", "cái", 180_000, 290_000),
        NewItem("SP-003", "Màn hình 27 inch Q27", "chiếc", 4_100_000, 5_490_000),
        NewItem("SP-004", "Cáp HDMI 2m", "sợi", 35_000, 79_000),
        NewItem("SP-005", "Màn hình 24 inch F24", "chiếc", 2_300_000, 3_190_000),
        NewItem("SP-006", "Tai nghe chụp tai H5", "cái", 410_000, 650_000),
        .. Enumerable.Range(7, 114).Select(i => NewItem($"SP-{i:000}", $"Linh kiện mẫu {i:000}", "cái", 10_000 + i * 500, 20_000 + i * 1_000)),
    ];

    public static readonly List<StockRow> Stock = BuildStock();

    public static readonly List<Customer> Customers =
    [
        NewCustomer("KH-001", "Công ty An Phát", "Nguyễn Văn Nam", "HN"),
        NewCustomer("KH-002", "Cửa hàng Minh Long", "Trần Hoài Nam", "HCM"),
        NewCustomer("KH-003", "Công ty Việt Tiến", "Lê Thị Hoa", "HN"),
        NewCustomer("KH-004", "Siêu thị Sao Mai", "Phạm Quốc Bảo", "HCM"),
        NewCustomer("KH-005", "Công ty Nam Phong", "Đỗ Thu Hà", "HN"),
    ];

    public static readonly List<Order> Orders = BuildOrders();

    public static readonly List<Receivable> Receivables =
    [
        new("KH-001", "Công ty An Phát", 86_500_000, 21_000_000, new(2026, 11, 20), 200_000_000, "0011001234567"),
        new("KH-002", "Cửa hàng Minh Long", 12_400_000, 0, null, 50_000_000, "0071009876543"),
        new("KH-003", "Công ty Việt Tiến", 0, 0, null, 100_000_000, "0021005554443"),
        new("KH-004", "Siêu thị Sao Mai", 143_200_000, 95_000_000, new(2026, 10, 31), 150_000_000, "0031002223334"),
        new("KH-005", "Công ty Nam Phong", 7_900_000, 7_900_000, new(2026, 12, 5), 30_000_000, "0041008887776"),
    ];

    public static IEnumerable<Order> VisibleOrders(HttpContext ctx) =>
        ((ErpUser)ctx.Items["user"]!).Branch is { } branch ? Orders.Where(o => o.Branch == branch) : Orders;

    // Tìm không phân biệt hoa thường và dấu: "man hinh" vẫn khớp "Màn hình"
    public static bool Match(string? q, params string[] fields) =>
        string.IsNullOrWhiteSpace(q) || fields.Any(f => CultureInfo.InvariantCulture.CompareInfo
            .IndexOf(f.Replace('đ', 'd').Replace('Đ', 'D'), q.Trim().Replace('đ', 'd').Replace('Đ', 'D'),
                     CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    static Item NewItem(string code, string name, string unit, decimal cost, decimal price) =>
        new(code, name, unit, "NH01", cost, price, "NCC-07", "admin", new(2025, 3, 1, 8, 0, 0));

    static Customer NewCustomer(string code, string name, string contact, string branch) =>
        new(code, name, contact, "0901234567", "0101234567", "0011001234567", "Số 1 đường Mẫu", branch, "Khách hay trả chậm, chiết khấu tối đa 7%");

    static List<StockRow> BuildStock()
    {
        (string Item, int Hn, int Hcm)[] main =
            [("SP-001", 124, 40), ("SP-002", 8, 0), ("SP-003", 3, 11), ("SP-004", 560, 310), ("SP-005", 25, 9), ("SP-006", 47, 52)];
        List<StockRow> rows = [];
        foreach (Item item in Items)
        {
            var m = main.FirstOrDefault(x => x.Item == item.ItemCode);
            int n = int.Parse(item.ItemCode[3..]);
            rows.Add(Row(item, "HN", "Kho Hà Nội", m.Item is null ? 20 + n * 7 % 90 : m.Hn, n));
            rows.Add(Row(item, "HCM", "Kho TP.HCM", m.Item is null ? 20 + n * 11 % 80 : m.Hcm, n + 500));
        }
        return rows;
    }

    static StockRow Row(Item i, string wh, string whName, int qty, int seed) =>
        new(i.ItemCode, i.ItemName, wh, whName, qty, qty > 5 ? 2 : 0, i.Unit, i.CostPrice, $"A-{seed % 12:00}-{seed % 7:00}",
            "thukho01", new(2026, 12, 20, 17, 30, 0), Id(seed));

    static List<Order> BuildOrders()
    {
        List<Order> list =
        [
            NewOrder(1001, "KH-001", new(2026, 11, 5), new(2026, 11, 9), "Delivered", ("SP-001", 10), ("SP-004", 20)),
            NewOrder(1002, "KH-002", new(2026, 11, 12), new(2026, 11, 16), "Delivered", ("SP-006", 6)),
            NewOrder(1003, "KH-001", new(2026, 11, 25), new(2026, 12, 2), "Delivered", ("SP-003", 4)),
            NewOrder(1004, "KH-003", new(2026, 12, 3), new(2026, 12, 8), "Delivered", ("SP-005", 5)),
            NewOrder(1005, "KH-004", new(2026, 12, 10), new(2026, 12, 29), "Shipping", ("SP-001", 15), ("SP-002", 15)),
            NewOrder(1006, "KH-002", new(2026, 12, 18), new(2026, 12, 30), "Pending", ("SP-003", 2)),
            NewOrder(1007, "KH-005", new(2026, 12, 21), null, "Pending", ("SP-006", 12)),
            NewOrder(1008, "KH-001", new(2026, 12, 23), null, "Cancelled", ("SP-004", 100)),
        ];
        // Thêm nhiều đơn cũ của KH-004 để có dữ liệu thử phân trang
        for (int i = 0; i < 60; i++)
            list.Add(NewOrder(800 + i, "KH-004", new DateOnly(2026, 8, 1).AddDays(i), new DateOnly(2026, 8, 5).AddDays(i), "Delivered", ("SP-004", 5 + i % 9)));
        return list;
    }

    static Order NewOrder(int no, string customerCode, DateOnly date, DateOnly? delivery, string status, params (string Item, int Qty)[] lines)
    {
        Customer c = Customers.First(x => x.CustomerCode == customerCode);
        var details = lines.Select(l => (Item: Items.First(i => i.ItemCode == l.Item), l.Qty)).ToList();
        return new($"DH-{no:0000}", c.CustomerCode, c.CustomerName, c.ContactName, date, delivery, status,
            details.Sum(d => d.Item.SalePrice * d.Qty), details.Sum(d => d.Item.CostPrice * d.Qty), c.Branch, "sale01",
            "Ghi chú nội bộ: không gửi khách", Id(no),
            details.Select(d => new OrderLine(d.Item.ItemCode, d.Item.ItemName, d.Qty, d.Item.SalePrice)).ToList());
    }

    static Guid Id(int seed) => new(seed, 0, 0, new byte[8]);
}
