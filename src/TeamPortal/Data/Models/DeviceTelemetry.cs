namespace TeamPortal.Data.Models;

/// <summary>
/// 设备上报的原始遥测/事件。PayloadJson 原样保存设备发来的 JSON，
/// 不做结构化解析——先保证"数据能落库、能回放"，字段语义由设备侧约定。
/// </summary>
public class DeviceTelemetry
{
    public int Id { get; set; }

    public int DeviceId { get; set; }

    /// <summary>telemetry / heartbeat / scan / stock 等，由设备声明。</summary>
    public string Kind { get; set; } = "telemetry";

    public string PayloadJson { get; set; } = "{}";

    /// <summary>设备端生成的唯一请求号（幂等键）；旧设备可为空。</summary>
    public string? RequestId { get; set; }

    /// <summary>事件真实发生时间（设备端时钟，UTC）；补传时不等同于 CreatedAt。</summary>
    public DateTime? OccurredAt { get; set; }

    /// <summary>服务端收到并落库的时间（补传时间）。</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Device? Device { get; set; }
}
