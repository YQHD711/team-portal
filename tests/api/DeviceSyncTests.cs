using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeamPortal.Data;
using TeamPortal.Data.Models;

namespace api;

/// <summary>设备同步：telemetry/借还的 requestId 幂等 + occurredAt 真实事件时间。</summary>
public class DeviceSyncTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public DeviceSyncTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private sealed record LoginResp(string Token);
    private sealed record DeviceResp(int Id, string DeviceKey, string Secret);
    private sealed record SessionResp(string SessionToken);
    private sealed record TelemetryResp(int Id, DateTime? OccurredAt, string? RequestId, bool Duplicate);
    private sealed record BorrowResp(int LoanId, DateTime BorrowedAt);
    private sealed record ReturnResp(int LoanId, DateTime ReturnedAt);

    private HttpClient NewClient(string dbPath)
    {
        if (!File.Exists(dbPath)) File.WriteAllBytes(dbPath, Array.Empty<byte>());
        return _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={dbPath}");
            b.UseSetting("Jwt:Key", new string('k', 40));
            b.UseSetting("Jwt:Issuer", "TeamPortal");
            b.UseSetting("Jwt:Audience", "TeamPortal");
            b.ConfigureLogging(lb => lb.ClearProviders());
        }).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<HttpClient> AdminClientAsync(string dbPath)
    {
        var client = NewClient(dbPath);
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using (var db = new AppDbContext(opts))
        {
            db.Users.Add(new User
            {
                Username = "syncadmin",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw123456"),
                Role = "admin",
            });
            await db.SaveChangesAsync();
        }
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "syncadmin", password = "pw123456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static void UseDevice(HttpClient c, DeviceResp d)
    {
        c.DefaultRequestHeaders.Add("X-Device-Key", d.DeviceKey);
        c.DefaultRequestHeaders.Add("X-Device-Secret", d.Secret);
    }

    [Fact]
    public async Task TelemetryAndBorrowReturn_AreIdempotent_AndUseOccurredAt()
    {
        var dbPath = Path.Combine(Directory.GetCurrentDirectory(), $"tp-sync-{Guid.NewGuid():N}.db");
        try
        {
            var admin = await AdminClientAsync(dbPath);
            foreach (var u in new[] { "20240002001", "20240003002" })
            {
                var created = await admin.PostAsJsonAsync("/api/admin/users",
                    new { username = u, password = "pw123456", role = "member", studentId = u });
                Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            }
            var battery = await admin.PostAsJsonAsync("/api/battery", new { code = "BAT-0001", model = "6S" });
            Assert.Equal(HttpStatusCode.Created, battery.StatusCode);
            var deviceRes = await admin.PostAsJsonAsync("/api/admin/devices", new { name = "sync-test", type = "test" });
            var device = (await deviceRes.Content.ReadFromJsonAsync<DeviceResp>())!;

            var client = NewClient(dbPath);
            UseDevice(client, device);
            var occurred = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
            var tel = new { kind = "scan", payload = new { battery = "BAT-0001" }, requestId = "tel-1", occurredAt = occurred };
            var t1 = await client.PostAsJsonAsync("/api/device/telemetry", tel);
            var t2 = await client.PostAsJsonAsync("/api/device/telemetry", tel);
            Assert.Equal(HttpStatusCode.Created, t1.StatusCode);
            Assert.Equal(HttpStatusCode.OK, t2.StatusCode);
            var b1 = (await t1.Content.ReadFromJsonAsync<TelemetryResp>())!;
            var b2 = (await t2.Content.ReadFromJsonAsync<TelemetryResp>())!;
            Assert.Equal(b1.Id, b2.Id);
            Assert.False(b1.Duplicate);
            Assert.True(b2.Duplicate);
            Assert.Equal(occurred, b1.OccurredAt);

            var login = await client.PostAsJsonAsync("/api/device/login-by-id", new { identifier = "20240002001" });
            var session = (await login.Content.ReadFromJsonAsync<SessionResp>())!.SessionToken;
            client.DefaultRequestHeaders.Add("X-Device-Session", session);
            var borrow = new { requestId = "borrow-1", occurredAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc) };
            var br1 = await client.PostAsJsonAsync("/api/device/battery/BAT-0001/borrow", borrow);
            var br2 = await client.PostAsJsonAsync("/api/device/battery/BAT-0001/borrow", borrow);
            Assert.Equal(HttpStatusCode.OK, br1.StatusCode);
            Assert.Equal(HttpStatusCode.OK, br2.StatusCode);
            var loan1 = (await br1.Content.ReadFromJsonAsync<BorrowResp>())!;
            var loan2 = (await br2.Content.ReadFromJsonAsync<BorrowResp>())!;
            Assert.Equal(loan1.LoanId, loan2.LoanId);
            Assert.Equal(borrow.occurredAt, loan1.BorrowedAt);

            var login2 = await client.PostAsJsonAsync("/api/device/login-by-id", new { identifier = "20240003002" });
            var session2 = (await login2.Content.ReadFromJsonAsync<SessionResp>())!.SessionToken;
            client.DefaultRequestHeaders.Remove("X-Device-Session");
            client.DefaultRequestHeaders.Add("X-Device-Session", session2);
            var ret = new { requestId = "return-1", occurredAt = new DateTime(2026, 12, 1, 11, 0, 0, DateTimeKind.Utc) };
            var r1 = await client.PostAsJsonAsync("/api/device/battery/BAT-0001/return", ret);
            var r2 = await client.PostAsJsonAsync("/api/device/battery/BAT-0001/return", ret);
            Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
            var ret1 = (await r1.Content.ReadFromJsonAsync<ReturnResp>())!;
            var ret2 = (await r2.Content.ReadFromJsonAsync<ReturnResp>())!;
            Assert.Equal(ret1.LoanId, ret2.LoanId);
            Assert.Equal(ret.occurredAt, ret1.ReturnedAt);
        }
        finally { try { File.Delete(dbPath); } catch { } }
    }
}
