using System.Security.Claims;
using System.Text;
using System.Text.Json;
using TeamPortal.Data.Models;
using TeamPortal.Services;

namespace TeamPortal.Endpoints;

public static class NotificationEndpoints
{
    private static int GetUserId(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return id is not null ? int.Parse(id) : 0;
    }

    private static string? GetUserRole(ClaimsPrincipal user)
        => user.FindFirstValue(ClaimTypes.Role);

    public static void MapNotificationEndpoints(this WebApplication app)
    {
        var n = app.MapGroup("/api/notifications").RequireAuthorization();

        n.MapGet("/", async (ClaimsPrincipal user, NotificationService svc) =>
            Results.Ok(await svc.GetNotifications(GetUserId(user), GetUserRole(user))));

        n.MapGet("/unread-count", async (ClaimsPrincipal user, NotificationService svc) =>
            Results.Ok(new { count = await svc.GetUnreadCount(GetUserId(user), GetUserRole(user)) }));

        n.MapPost("/{id:long}/read", async (long id, ClaimsPrincipal user, NotificationService svc) =>
        {
            var ok = await svc.MarkReadIfVisible(id, GetUserId(user), GetUserRole(user));
            return ok ? Results.Ok(new { success = true }) : Results.NotFound();
        });

        n.MapPost("/read-all", async (ClaimsPrincipal user, NotificationService svc) =>
            { await svc.MarkAllRead(GetUserId(user), GetUserRole(user)); return Results.Ok(new { success = true }); });

        // 清除：只清「我」的列表 —— 按用户打清除标记，不删共享的通知行（见 NotificationService.ClearAll）
        n.MapPost("/clear", async (ClaimsPrincipal user, NotificationService svc) =>
            Results.Ok(new { cleared = await svc.ClearAll(GetUserId(user), GetUserRole(user)) }));

        // SSE 实时推送:浏览器 fetch + ReadableStream 消费,不能用 EventSource(无法自定义 Authorization 头)
        n.MapGet("/stream", async (HttpContext ctx, NotificationService svc, ClaimsPrincipal user) =>
        {
            var uid = GetUserId(user);
            var role = GetUserRole(user);

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-cache, no-transform";
            ctx.Response.Headers["Connection"] = "keep-alive";
            // nginx 反代必须显式禁用缓冲
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            // 立即 flush 首部,避免中间代理等待
            await ctx.Response.Body.FlushAsync();

            var subscription = svc.Subscribe(uid, role, out var reader);

            // 1. 先发最近的 50 条作为初始 backlog
            var backlog = await svc.GetNotifications(uid, role);
            foreach (var n in backlog)
                await WriteSseEventAsync(ctx.Response.Body, n);

            // 2. 30 秒心跳保活(防 nginx/proxy 超时断连)
            //
            // ⚠️ 这里**不能**用同一个 PeriodicTimer 反复 WaitForNextTickAsync：
            // 新事件先到时心跳任务还没结束，下一轮再对一个还在等待的 timer 调用 →
            // InvalidOperationException（PeriodicTimer 只允许一个并发等待者），
            // 线上表现为 SSE 连接 500 + "response has already started" 日志刷屏。
            // 改用 Task.Delay + 每轮独立 CTS：取消本轮 delay 不会污染下一轮。
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);

            try
            {
                await ctx.Response.Body.FlushAsync();
                while (!cts.Token.IsCancellationRequested)
                {
                    // 同时等心跳或新事件(任一即返回)
                    var waitEvent = reader.WaitToReadAsync(cts.Token).AsTask();
                    using var tickCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    var waitHeartbeat = Task.Delay(TimeSpan.FromSeconds(30), tickCts.Token);
                    var first = await Task.WhenAny(waitEvent, waitHeartbeat);
                    if (first == waitHeartbeat)
                    {
                        await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(": heartbeat\n\n"), cts.Token);
                        await ctx.Response.Body.FlushAsync(cts.Token);
                        continue;
                    }
                    // 新事件先到：取消本轮心跳，避免残留一个 30s 的 delay 任务
                    tickCts.Cancel();
                    // 新事件
                    while (reader.TryRead(out var item))
                        await WriteSseEventAsync(ctx.Response.Body, item);
                    await ctx.Response.Body.FlushAsync(cts.Token);
                }
            }
            catch (OperationCanceledException) { /* client disconnect */ }
            finally
            {
                subscription.Dispose();
            }
        });

        static async Task WriteSseEventAsync(Stream body, Notification n)
        {
            var json = JsonSerializer.Serialize(n, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            // SSE 格式:event/data/id + 空行
            var payload = Encoding.UTF8.GetBytes($"event: notification\ndata: {json}\nid: {n.Id}\n\n");
            await body.WriteAsync(payload);
        }
    }
}
