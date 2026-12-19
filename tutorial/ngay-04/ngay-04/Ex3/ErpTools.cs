using System.ComponentModel;

// Phân quyền nằm Ở ĐÂY, trong code. Lời dặn "chỉ xem chi nhánh của mình" trong instructions không phải hàng rào:
// người dùng có thể bảo mô hình bỏ qua. Tool không đưa dữ liệu ra thì mô hình không có gì để lộ.
sealed class ErpTools(Func<ErpUser> signedIn)
{
    private static readonly Dictionary<(string Branch, string Code), (string Name, int Qty, string Unit)> Stock = new()
    {
        [("HN", "SP-001")] = ("Bàn phím cơ K87", 124, "cái"),
        [("HN", "SP-002")] = ("Chuột không dây M3", 8, "cái"),
        [("HCM", "SP-001")] = ("Bàn phím cơ K87", 40, "cái"),
        [("HCM", "SP-003")] = ("Màn hình 27 inch Q27", 3, "chiếc"),
    };

    [Description("Tra số lượng tồn kho hiện tại của một mã sản phẩm tại chi nhánh của người dùng.")]
    public object GetStock([Description("Mã sản phẩm, dạng SP-xxx")] string productCode)
    {
        string code = productCode.Trim().ToUpperInvariant();
        string branch = signedIn().Branch;
        return Stock.TryGetValue((branch, code), out var s)
            ? (object)new { productCode = code, branch, productName = s.Name, quantity = s.Qty, unit = s.Unit }
            : new { productCode = code, branch, error = "Kho chi nhánh của bạn không có mã này" };
    }
}
