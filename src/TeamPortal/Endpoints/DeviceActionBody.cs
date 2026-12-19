using System.Text.Json;
using TeamPortal.Services;

namespace TeamPortal.Endpoints;

/// <summary>设备借还请求的可选 body（旧固件不发 body 时全为空）。</summary>
public sealed class DeviceActionBody
{
    public string? Note { get; set; }
    public string? Health { get; set; }
    public string? RequestId { get; set; }
    public DateTime? OccurredAt { get; set; }
}

public static class DeviceActionBodyReader
{
    /// <summary>读取可选 JSON body；空 body 返回默认值，格式错误抛 JsonException。</summary>
    public static async Task<DeviceActionBody> ReadAsync(HttpRequest request)
    {
        using var reader = new StreamReader(request.Body);
        var raw = await reader.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(raw)) return new DeviceActionBody();
        return JsonSerializer.Deserialize<DeviceActionBody>(raw,
                   new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? new DeviceActionBody();
    }

    /// <summary>读 body 并校验 requestId，统一返回 error 便于端点直接返回。</summary>
    public static async Task<(DeviceActionBody Body, string? RequestId, DateTime? OccurredAt, IResult? Error)>
        ReadMetaAsync(HttpRequest request)
    {
        DeviceActionBody body;
        try { body = await ReadAsync(request); }
        catch (JsonException) { return (new DeviceActionBody(), null, null,
            Results.Problem("请求体格式不正确", statusCode: 400)); }

        var requestId = string.IsNullOrWhiteSpace(body.RequestId) ? null : body.RequestId.Trim();
        if (requestId is { Length: > 64 })
            return (body, null, null, Results.Problem("requestId 不能超过 64 个字符", statusCode: 400));

        return (body, requestId, DeviceSyncService.NormalizeTime(body.OccurredAt), null);
    }
}
