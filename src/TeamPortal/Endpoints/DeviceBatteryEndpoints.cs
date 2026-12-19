using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeamPortal.Data;
using TeamPortal.Data.Models;
using TeamPortal.Services;

namespace TeamPortal.Endpoints;

/// <summary>
/// 设备端电池借还：认证 = 设备凭据（X-Device-Key/Secret）+ 设备内用户会话（X-Device-Session）。
/// 借用人取自会话登录的用户，因此**不依赖用户 JWT**。
/// 可选请求体 {"requestId":"...","occurredAt":"..."} 用于幂等与真实事件时间。
/// </summary>
public static class DeviceBatteryEndpoints
{
    private static IResult Unauthorized() => Results.Problem("设备认证失败", statusCode: 401);
    private static IResult NoSession() =>
        Results.Problem("设备未登录用户或会话已过期，请先在设备上登录", statusCode: 401);

    public static void MapDeviceBatteryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/device/battery");

        async Task<(Device? Device, DeviceSession? Session, IResult? Error)> AuthAsync(
            HttpContext ctx, DeviceAuthService auth)
        {
            var device = await auth.AuthenticateAsync(ctx);
            if (device is null) return (null, null, Unauthorized());
            var session = await auth.AuthenticateSessionAsync(ctx, device);
            if (session is null) return (device, null, NoSession());
            return (device, session, null);
        }

        // 没有会话也可能命中幂等回放（成功后会话已按安全要求撤销）
        async Task<IResult?> ReplayAsync(Device device, string? requestId,
            string action, string code, DeviceSyncService sync)
        {
            if (requestId is null) return null;
            var (status, json, conflict) = await sync.ReplayActionAsync(device.Id, requestId, action, code);
            if (conflict) return Results.Problem("同一 requestId 已被其他操作使用", statusCode: 409);
            if (json is null) return null;
            return Results.Content(json, "application/json", statusCode: status);
        }

        // 当前会话用户的在借电池
        group.MapGet("/mine", async (HttpContext ctx, DeviceAuthService auth, BatteryService svc) =>
        {
            var (_, session, error) = await AuthAsync(ctx, auth);
            if (error is not null) return error;
            return Results.Ok(await svc.GetMineAsync(session!.UserId));
        });

        // 按编码查询（扫码后先看状态）
        group.MapGet("/{code}", async (string code, HttpContext ctx, DeviceAuthService auth, AppDbContext db) =>
        {
            var (_, _, error) = await AuthAsync(ctx, auth);
            if (error is not null) return error;

            var item = await db.BatteryItems.Include(b => b.CurrentBorrower)
                .FirstOrDefaultAsync(b => b.Code == code.ToUpperInvariant());
            if (item is null) return Results.Problem("没有找到这个编码对应的电池", statusCode: 404);
            return Results.Ok(new
            {
                item.Id, item.Code, item.Model, item.Status, item.Health,
                borrower = item.CurrentBorrower?.Username,
                borrowerName = item.CurrentBorrower?.DisplayName,
                borrowedAt = item.BorrowedAt,
            });
        });

        // 借出：借用人 = 当前设备会话登录的用户
        group.MapPost("/{code}/borrow", async (string code, HttpContext ctx, DeviceAuthService auth,
            BatteryService svc, AppDbContext db, LogService log, DeviceSyncService sync) =>
        {
            var device = await auth.AuthenticateAsync(ctx);
            if (device is null) return Unauthorized();
            var (_, requestId, occurredAt, metaError) = await DeviceActionBodyReader.ReadMetaAsync(ctx.Request);
            if (metaError is not null) return metaError;

            var item = await db.BatteryItems.FirstOrDefaultAsync(b => b.Code == code.ToUpperInvariant());
            if (item is null) return Results.Problem("没有找到这个编码对应的电池", statusCode: 404);

            var replay = await ReplayAsync(device, requestId, "borrow", item.Code, sync);
            if (replay is not null) return replay;

            var session = await auth.AuthenticateSessionAsync(ctx, device);
            if (session is null) return NoSession();
            try
            {
                var loan = await svc.BorrowAsync(item.Id, session.UserId, null,
                    authMethod: session.Method, occurredAt: occurredAt);
                await auth.RevokeSessionAsync(ctx, device);
                var body = new
                {
                    loanId = loan.Id, batteryId = item.Id, code = item.Code,
                    borrowerId = session.UserId, borrowedAt = loan.BorrowedAt,
                };
                if (requestId is not null)
                    await sync.SaveActionAsync(device.Id, requestId, "borrow", item.Code,
                        session.User.Username, 200, JsonSerializer.Serialize(body));
                log.Audit("device-borrow", $"device:{device.DeviceKey}", targetType: "battery",
                    targetId: item.Id.ToString(),
                    data: new { item.Code, borrowerId = session.UserId, loanId = loan.Id },
                    ipAddress: LogService.ClientIp(ctx));
                return Results.Ok(body);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: 409);
            }
        });

        // 归还：操作人 = 当前设备会话登录的用户
        group.MapPost("/{code}/return", async (string code, HttpContext ctx, DeviceAuthService auth,
            BatteryService svc, AppDbContext db, LogService log, DeviceSyncService sync) =>
        {
            var device = await auth.AuthenticateAsync(ctx);
            if (device is null) return Unauthorized();
            var (meta, requestId, occurredAt, metaError) = await DeviceActionBodyReader.ReadMetaAsync(ctx.Request);
            if (metaError is not null) return metaError;

            var item = await db.BatteryItems.FirstOrDefaultAsync(b => b.Code == code.ToUpperInvariant());
            if (item is null) return Results.Problem("没有找到这个编码对应的电池", statusCode: 404);

            var replay = await ReplayAsync(device, requestId, "return", item.Code, sync);
            if (replay is not null) return replay;

            var session = await auth.AuthenticateSessionAsync(ctx, device);
            if (session is null) return NoSession();
            try
            {
                var loan = await svc.ReturnAsync(item.Id, session.UserId, meta.Note, meta.Health, occurredAt);
                await auth.RevokeSessionAsync(ctx, device);
                var body = new
                {
                    loanId = loan.Id, batteryId = item.Id, code = item.Code,
                    returnedAt = loan.ReturnedAt,
                };
                if (requestId is not null)
                    await sync.SaveActionAsync(device.Id, requestId, "return", item.Code,
                        session.User.Username, 200, JsonSerializer.Serialize(body));
                log.Audit("device-return", $"device:{device.DeviceKey}", targetType: "battery",
                    targetId: item.Id.ToString(),
                    data: new { item.Code, operatorId = session.UserId, loanId = loan.Id },
                    ipAddress: LogService.ClientIp(ctx));
                return Results.Ok(body);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: 409);
            }
        });
    }
}
