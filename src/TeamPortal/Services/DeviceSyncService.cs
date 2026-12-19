using Microsoft.EntityFrameworkCore;
using TeamPortal.Data;
using TeamPortal.Data.Models;

namespace TeamPortal.Services;

/// <summary>
/// 设备上报的幂等与事件时间：同一设备 + requestId 只落一次，
/// 重试回放首次结果；时间统一用设备事件时间（occurredAt）而非补传时间。
/// </summary>
public sealed class DeviceSyncService
{
    private readonly AppDbContext _db;

    public DeviceSyncService(AppDbContext db) => _db = db;

    /// <summary>统一成 UTC；不带时区的时间按 UTC 处理。</summary>
    public static DateTime? NormalizeTime(DateTime? value)
    {
        if (value is null) return null;
        var dt = value.Value;
        if (dt.Kind == DateTimeKind.Unspecified) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToUniversalTime();
    }

    public async Task<(DeviceTelemetry Row, bool Duplicate)> SaveTelemetryAsync(
        Device device, string kind, string payload, string? requestId, DateTime? occurredAt)
    {
        if (requestId is not null)
        {
            var old = await FindTelemetryAsync(device.Id, requestId);
            if (old is not null) return (old, true);
        }

        var row = new DeviceTelemetry
        {
            DeviceId = device.Id, Kind = kind, PayloadJson = payload,
            RequestId = requestId, OccurredAt = occurredAt ?? DateTime.UtcNow,
        };
        _db.DeviceTelemetries.Add(row);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException) when (requestId is not null)
        {
            // 并发同 requestId：回读已落库的那条
            _db.ChangeTracker.Clear();
            var old = await FindTelemetryAsync(device.Id, requestId);
            if (old is null) throw;
            return (old, true);
        }
        return (row, false);
    }

    private Task<DeviceTelemetry?> FindTelemetryAsync(int deviceId, string requestId) =>
        _db.DeviceTelemetries.AsNoTracking()
            .FirstOrDefaultAsync(t => t.DeviceId == deviceId && t.RequestId == requestId);

    /// <summary>
    /// 借还幂等：返回 (StatusCode, ResponseJson, Conflict)。
    /// ResponseJson 非空表示命中已有记录，可直接回放；Conflict=true 表示 requestId 被别用。
    /// </summary>
    public async Task<(int StatusCode, string? ResponseJson, bool Conflict)> ReplayActionAsync(
        int deviceId, string requestId, string action, string batteryCode)
    {
        var existing = await _db.DeviceActionRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.DeviceId == deviceId && r.RequestId == requestId);
        if (existing is null) return (0, null, false);
        if (existing.Action != action || existing.BatteryCode != batteryCode)
            return (0, null, true);
        return (existing.StatusCode, existing.ResponseJson, false);
    }

    public async Task SaveActionAsync(int deviceId, string requestId, string action, string batteryCode,
        string studentNo, int statusCode, string responseJson)
    {
        _db.DeviceActionRequests.Add(new DeviceActionRequest
        {
            DeviceId = deviceId, RequestId = requestId, Action = action,
            BatteryCode = batteryCode, StudentNo = studentNo,
            StatusCode = statusCode, ResponseJson = responseJson,
        });
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); }
    }
}
