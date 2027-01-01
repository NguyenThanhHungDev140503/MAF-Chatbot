namespace ErpChatbot.Core.Models;

public sealed class ErpApiOptions
{
    public const string SectionName = "ErpApi";

    /// <summary>Để trống = dùng ERP giả trong RAM.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Tên đăng nhập -> token ERP. Bí mật: đặt ở appsettings.Local.json hoặc biến môi trường.</summary>
    public Dictionary<string, string> Tokens { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
