namespace TeamPortal.Data.Models;

/// <summary>
/// 设备动作（借出/归还）的幂等记录：同一设备 + requestId 只执行一次，
/// 重复请求回放首次结果，避免网络重试产生重复借还流水。
/// </summary>
public class DeviceActionRequest
{
    public int Id { get; set; }

    public int DeviceId { get; set; }

    /// <summary>设备端生成的唯一请求号。</summary>
    public string RequestId { get; set; } = string.Empty;

    /// <summary>borrow / return。</summary>
    public string Action { get; set; } = string.Empty;

    public string BatteryCode { get; set; } = string.Empty;

    /// <summary>会话登录的用户名（审计/冲突判定）。</summary>
    public string StudentNo { get; set; } = string.Empty;

    public int StatusCode { get; set; } = 200;

    public string ResponseJson { get; set; } = "{}";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
