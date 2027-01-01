using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ErpTools;

/// <summary>Gọi ERP bằng token của CHÍNH người đang chat. Mỗi người dùng một ErpApiClient.</summary>
public sealed class ErpApiClient(HttpClient http)
{
    public static ErpApiClient ForUser(string userToken, string? baseUrl = null)
    {
        var http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl ?? Environment.GetEnvironmentVariable("ERP_URL") ?? "http://localhost:5080"),
            Timeout = TimeSpan.FromSeconds(10), // ERP treo thì tool báo lỗi sớm, không bắt người dùng chờ
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
        return new ErpApiClient(http);
    }

    /// <summary>GET và đọc JSON. 404 trả về null; 401/403/5xx ném HttpRequestException có StatusCode.</summary>
    public async Task<T?> GetAsync<T>(string path, CancellationToken ct, params (string Key, object? Value)[] query) where T : class
    {
        string qs = string.Join("&", query.Where(q => q.Value is not null)
            .Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value is DateOnly d ? d.ToString("yyyy-MM-dd") : q.Value!.ToString()!)}"));
        using HttpResponseMessage res = await http.GetAsync(qs.Length == 0 ? path : $"{path}?{qs}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<T>(ct);
    }
}

public sealed record ErpPage<T>(int Page, int PageSize, int Total, List<T> Items);
