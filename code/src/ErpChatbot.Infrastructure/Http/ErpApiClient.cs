using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models;
using Microsoft.Extensions.Options;

namespace ErpChatbot.Infrastructure.Http;

/// <summary>
/// Cổng duy nhất sang API ERP: gắn token của người đang chat vào TỪNG request và đổi mọi lỗi thành <see cref="ErpException"/>.
/// Dùng chung một HttpClient sống lâu; không gắn token lên HttpClient vì người dùng có thể đổi.
/// </summary>
public sealed class ErpApiClient(HttpClient http, IUserContext user, IOptions<ErpApiOptions> options)
{
    // Thiếu cột là lỗi, không được âm thầm thành 0 hay rỗng.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Đọc một bản ghi theo mã. ERP không có thì null.</summary>
    public Task<T?> FindAsync<T>(string path, CancellationToken ct) where T : class => SendAsync<T>(path, [], nullOn404: true, ct);

    /// <summary>Đọc một thứ luôn phải có (danh sách, tổng hợp). 404 ở đây là sai cấu hình.</summary>
    public async Task<T> GetAsync<T>(string path, CancellationToken ct, params (string Key, object? Value)[] query) where T : class =>
        (await SendAsync<T>(path, query, nullOn404: false, ct))!;

    private async Task<T?> SendAsync<T>(string path, (string Key, object? Value)[] query, bool nullOn404, CancellationToken ct) where T : class
    {
        if (!options.Value.Tokens.TryGetValue(user.CurrentUser.Username, out var token))
        {
            throw new ErpException(ErpFailure.SessionExpired, "Người dùng chưa có token ERP.");
        }

        var parts = query.Where(q => q.Value is not null).Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value switch
        {
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => Convert.ToString(q.Value, CultureInfo.InvariantCulture)!,
        })}").ToList();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, parts.Count == 0 ? path : $"{path}?{string.Join('&', parts)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);

            if (nullOn404 && response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
            {
                var failure = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => ErpFailure.SessionExpired,
                    HttpStatusCode.Forbidden => ErpFailure.Forbidden,
                    _ => ErpFailure.Unavailable,
                };
                throw new ErpException(failure, $"ERP trả {(int)response.StatusCode} cho {path}.");
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                   ?? throw new ErpException(ErpFailure.Unavailable, $"ERP trả rỗng cho {path}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || ex is OperationCanceledException && !ct.IsCancellationRequested) // quá giờ
        {
            throw new ErpException(ErpFailure.Unavailable, $"Không đọc được {path}.", ex);
        }
    }
}
