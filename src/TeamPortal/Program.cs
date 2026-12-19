using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using TeamPortal.Data;
using TeamPortal.Data.Models;
using ModelContextProtocol.AspNetCore;
using TeamPortal.Endpoints;
using TeamPortal.Middleware;
using TeamPortal.Services;
using TeamPortal.Services.Permissions;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

// ── 大文件上传支持(1GB) ──
// 需与 Next.js proxyClientMaxBodySize/serverActions.bodySizeLimit 及 Settings Files:MaxUploadMB 三处同步
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
    o.MultipartBodyLengthLimit = 1024L * 1024 * 1024);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1024L * 1024 * 1024);

// ── Validate required secrets ──
// Jwt:Key 优先来自环境变量 JWT__KEY(生产必须配置);开发环境缺失时运行时生成随机密钥,
// 不再使用任何硬编码可猜字符串。随机密钥重启后失效(已签发 token 全部作废),见启动 WARN 日志。
var jwtKey = builder.Configuration["Jwt:Key"];
var jwtKeyGenerated = false;
// 安全修复(条件性 P0):占位密钥 / 生产环境缺密钥都必须拒绝启动。
// 规则抽成 Program.ValidateJwtKey 纯函数便于单测覆盖(见 tests/api/JwtKeyValidationTests.cs)。
var jwtKeyError = Program.ValidateJwtKey(jwtKey, builder.Environment.IsProduction());
if (jwtKeyError is not null)
    throw new InvalidOperationException(jwtKeyError);
if (string.IsNullOrWhiteSpace(jwtKey))
{
    // 只有非生产环境会走到这里:生产缺密钥已在上面 fail fast,不再随机生成——
    // 随机密钥每次重启都变,会让全员已签发 token 失效,属于"能跑但不对"。
    jwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    jwtKeyGenerated = true;
    // 写回配置:AuthService 等后续通过 IConfiguration 读 Jwt:Key 的地方必须拿到同一密钥
    builder.Configuration["Jwt:Key"] = jwtKey;
}

var adminUser = builder.Configuration["Admin:Username"];
var adminPwd = builder.Configuration["Admin:Password"];
if (string.IsNullOrEmpty(adminUser)) builder.Configuration["Admin:Username"] = "admin";
if (string.IsNullOrEmpty(adminPwd)) builder.Configuration["Admin:Password"] = Guid.NewGuid().ToString("N")[..12];

// ── Database ──
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection"))
    // TODO(下次迭代):迁到 EF Migrations 后移除此 Ignore。
    // 抑制 PendingModelChangesWarning:Program.cs 内联 ALTER TABLE 加字段
    // (Level/PayloadJson on Notification),与 EF Model 不一致产生该警告。
    .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

// ── JWT Auth ──
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        };

        // Token 失效：JWT 默认活 7 天且声明不可撤销，被免职的部长 / 被换部门的人 / 被改密码的账号，
        // 旧 token 会带着旧身份继续通过鉴权与授权策略校验。这里比对库里的 TokenVersion，
        // 改角色 / 改部门 / 改密码时自增 → 旧 token 当场作废（而不是等 7 天自然过期）。
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var principal = ctx.Principal;

                var idClaim = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (idClaim is null || !int.TryParse(idClaim, out var uid))
                {
                    ctx.Fail("token 缺少有效的主体标识");
                    return;
                }

                // 本次上线前签发的 token 没有这个声明 —— 按 0 处理，
                // 于是老会话不会因为本次改动被强制登出，但一旦版本被自增就立即失效。
                var tokenVersion = int.TryParse(principal?.FindFirstValue(AuthService.TokenVersionClaim), out var v) ? v : 0;

                var current = await db.Users.AsNoTracking()
                    .Where(u => u.Id == uid)
                    .Select(u => (int?)u.TokenVersion)
                    .FirstOrDefaultAsync(ctx.HttpContext.RequestAborted);

                // 用户已被删除（current 为 null）或版本对不上 → 拒绝
                if (current is null || current.Value != tokenVersion)
                    ctx.Fail("登录状态已失效，请重新登录");
            },
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", p => p.RequireRole("admin"));
    options.AddPolicy("StaffOnly", p => p.RequireRole("admin", "部长"));
    // 每个权限点注册一个策略：端点写 RequireAuthorization("perm:material.inventory.manage")
    // 即可；管理员在 /admin/permissions 调整矩阵后立即生效（PermissionService 内存矩阵）。
    foreach (var permission in PermissionCatalog.All)
        options.AddPolicy("perm:" + permission.Key, p => p.Requirements.Add(new PermissionRequirement(permission.Key)));
});

// ── CORS (restrict in production) ──
var corsOrigins = (builder.Configuration["Cors:Origins"] ?? "http://localhost:3000")
    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(corsOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();
    });
});

// ── JSON: explicit camelCase + forced UTC DateTime serialization ──
builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    opts.SerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    opts.SerializerOptions.Converters.Add(new TeamPortal.Json.UtcDateTimeConverter());
});

// ── ProblemDetails for consistent error responses ──
builder.Services.AddProblemDetails();

// ── HTTP Resilience (Polly: retry + circuit breaker + timeout) ──
builder.Services.ConfigureHttpClientDefaults(options =>
{
    options.AddStandardResilienceHandler();
});

// ── Graceful shutdown ──
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(15);
});

// ── Health checks (DB) ──
// ai-service 已移除：DeepSeek / 解析器全部收编 C#，不再有 Python 心跳
builder.Services.AddHealthChecks()
    .AddCheck<DbHealthCheck>("database", failureStatus: HealthStatus.Unhealthy);

// ── Rate limiting ──
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // 生产默认（保持原来的严格值）：默认 60 次/10 秒，登录 5 次/60 秒，按来源 IP 分桶。
    // 可用配置覆盖；**非生产环境默认放宽** —— 集成测试都跑在 Development，
    // 且 TestServer 的对端恒为 127.0.0.1，严格阈值会让不同测试类共用同一个登录桶而互相打成 429
    // （本仓库实测：全量并行跑时既有测试类随机红成 Unauthorized/空结果）。
    var isProduction = builder.Environment.IsProduction();
    var defaultPermit = int.TryParse(builder.Configuration["RateLimiting:DefaultPermit"], out var dp) ? dp : (isProduction ? 60 : 100_000);
    var loginPermit = int.TryParse(builder.Configuration["RateLimiting:LoginPermit"], out var lp) ? lp : (isProduction ? 5 : 100_000);
    options.AddPolicy("default", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = defaultPermit,
                Window = TimeSpan.FromSeconds(10),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 10
            }));
    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = loginPermit,
                Window = TimeSpan.FromSeconds(60),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));
});

// ── Services ──
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<KnowledgeService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<AiProxyService>();
// 聊天空会话的建议问题（task-14）：doc/study/inventory 三类，纯本地查库+读文件，不调 AI
builder.Services.AddScoped<AiSuggestionService>();
// 统一的 AI 接入层：解析服务商/地址/密钥/模型，并按官方文档决定发哪些参数
//
// ⚠️ 这里必须**排除全局弹性策略**（ConfigureHttpClientDefaults 里的 AddStandardResilienceHandler）。
// 它默认 AttemptTimeout=10s / TotalRequestTimeout=30s / 重试 3 次，对 AI 聊天是致命的：
// 模型生成一段长回答本来就要 30–90s，10s 一到就被判失败、重试、再超时，
// 前端最终只看到「AI 服务不可用」——这就是线上「AI 超时/出错」的根因之一。
// AI 的超时改由 AI:RequestTimeoutSeconds 约束「等首字节」的时长；流一旦建立就不再限总时长
// （否则长回答会被拦腰切断）。重试也不该有：一次流式请求重试等于重复计费。
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers 目前仍是实验性 API（.NET 10）。它是"移除默认 10s/30s 超时"最直接可靠的手段；若将来被移除，改回手工 AddResilienceHandler 覆盖配置即可。
builder.Services.AddHttpClient<AiClient>()
    .ConfigureHttpClient(c => c.Timeout = Timeout.InfiniteTimeSpan)
    .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
builder.Services.AddTransient<AiToolCaller>();   // 组合 AiClient（typed client=transient），故也 transient
builder.Services.AddScoped<FlightDiagnosisService>();
// 房间布局"谁在编辑"在线状态：内存态 + TTL 心跳（不上 WebSocket）
builder.Services.AddSingleton<EditingPresenceService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddSingleton<KnowledgeSearchService>();
builder.Services.AddHttpClient<WikiGeneratorService>();
builder.Services.AddHttpClient<SystemAgentService>();
// 固件代理（目录查询 + 大文件下载）的注册见 FirmwareServices.AddFirmwareServices
builder.Services.AddFirmwareServices();
builder.Services.AddScoped<BaiduNetdiskService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<CertificationService>();
builder.Services.AddScoped<ExamService>();
builder.Services.AddScoped<FlightService>();
builder.Services.AddScoped<TrashService>();
builder.Services.AddScoped<FinanceService>();
builder.Services.AddScoped<MaterialService>();
builder.Services.AddScoped<DeviceAuthService>();
builder.Services.AddScoped<BatteryService>();
builder.Services.AddScoped<DeviceSyncService>();
builder.Services.AddScoped<StudyProgressService>();
builder.Services.AddScoped<RagStatsService>();
// 标签导出模板（task-17）：管理员维护、全队共用
builder.Services.AddScoped<LabelTemplateService>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService<WikiProcessingWorker>();
builder.Services.AddHostedService<MaintenanceWorker>();
builder.Services.AddSingleton<LogService>();
// LogArchiver 依赖 scoped 的 BaiduNetdiskService，但自身只在 scope 内被解析（worker 建 scope / 端点 scope）
builder.Services.AddScoped<LogArchiver>();
builder.Services.AddSingleton<NotificationService>();
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<PermissionService>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddSingleton<ConversationService>();
// Wiki 生成进度：进程内存单例（并行生成文档时不能并发写同一个 scoped DbContext）
builder.Services.AddSingleton<WikiProgressTracker>();

// ── MCP Server for external AI agents ──
builder.Services.AddHttpContextAccessor();
builder.Services.AddMcpServer()
    .WithToolsFromAssembly()
    .WithHttpTransport(options => options.Stateless = true);

builder.Services.AddOpenApi();

var app = builder.Build();

if (jwtKeyGenerated)
    app.Logger.LogWarning("未配置 JWT__KEY,已生成随机密钥。重启后所有已签发 token 失效;生产环境必须设置环境变量 JWT__KEY(≥32字符)。");

// ── Auto-recovery: check DB health before migration ──
using (var scope = app.Services.CreateScope())
{
    var backup = scope.ServiceProvider.GetRequiredService<BackupService>();
    var log = scope.ServiceProvider.GetRequiredService<LogService>();
    var recoveryResult = backup.CheckAndRecoverOnStartup();
    if (recoveryResult.Recovered)
        log.Warn("system", recoveryResult.Message);
    else
        log.Info("system", recoveryResult.Message);
}

// ── Migrate & seed ──
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate(); // EF Core Migrations：全新库由 InitialCreate 建全 29 表

    // ── 兼容历史库的幂等迁移(手写 ALTER/CREATE,逐步淘汰) ──
    // 2026-08 从 EnsureCreated 切换到 EF Migrations。历史库(无 __EFMigrationsHistory 表)
    // 需先执行 deploy/ef-baseline.sql 标记 InitialCreate 已应用,否则上方 Migrate() 会因
    // 表已存在而失败。baseline 后历史库跳过 InitialCreate,由下方幂等语句兜底补齐列/表;
    // 全新库由 InitialCreate 建表后,下方语句因 IF NOT EXISTS / duplicate column 容错全部跳过。
    // 后续 schema 变更应新增 EF 迁移,不再向本函数添加语句。
    MigrateExistingTables(db);

    var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
    var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();
    await auth.SeedAdmin();
    await settings.SeedDefaults();
    // 权限矩阵：默认 + 数据库覆盖加载进内存（授权处理器同步读取）
    await scope.ServiceProvider.GetRequiredService<PermissionService>().ReloadAsync();

    // 标签模板种子：库里一个模板都没有时建内置默认版式（幂等；响应导出的兜底）
    await scope.ServiceProvider.GetRequiredService<LabelTemplateService>().SeedDefaultIfEmptyAsync();

    // 档案补建：历史用户若从未打开过档案，PilotProfile 行不存在 → 管理端档案列表缺人、
    // 队员卡片链接的 slug 为空打不开详情（线上 bug）。启动时幂等补齐。
    await scope.ServiceProvider.GetRequiredService<ProfileService>().EnsureProfilesForAllUsersAsync();

    // Seed default departments if empty
    if (!db.Departments.Any())
    {
        db.Departments.AddRange(
            new Department { Name = "飞训部", Description = "飞行训练、飞行员培训、飞行任务执行" },
            new Department { Name = "电子部", Description = "飞控系统、电子设备、传感器、电路设计与维护" },
            new Department { Name = "工程部", Description = "机体结构设计、制造、装配、维修" },
            new Department { Name = "办公室", Description = "行政管理、文档管理、会议组织、对外联络" },
            new Department { Name = "集群部", Description = "编队飞行、集群算法、多机协同技术" },
            new Department { Name = "文创部", Description = "宣传物料、视觉设计、文化创意、媒体运营" }
        );
        db.SaveChanges();
    }

    // 管理委员会：给管理员一个「部门」属性，纯粹是名号与归属展示。
    //
    // **不改动任何权限**：所有鉴权都先按 role 判定，管理员在比对部门之前就已经短路
    // （见 ProfileEndpoints.CanManageAsync / RequireCanViewAsync、MaterialService 的
    // isAdminSelf、Wiki 可见性的 role == "admin" 等）。这里只是让组织架构页与档案页
    // 能把管理员归到一栏，而不是孤零零挂在「未分配」。
    //
    // 幂等：部门不存在就建；只给"还没有部门"的管理员补上，不覆盖别人手动设置的部门。
    {
        var committee = db.Departments.FirstOrDefault(d => d.Name == "管理委员会");
        if (committee is null)
        {
            committee = new Department
            {
                Name = "管理委员会",
                Description = "管理委员会：管理员的归属名号，不参与部门业务与权限判定",
            };
            db.Departments.Add(committee);
            db.SaveChanges();
        }
        var orphanAdmins = db.Users.Where(u => u.Role == "admin" && u.DepartmentId == null).ToList();
        if (orphanAdmins.Count > 0)
        {
            foreach (var a in orphanAdmins) a.DepartmentId = committee.Id;
            db.SaveChanges();
        }
    }

    // Seed default storage room layouts if empty (B2冯如楼)
    if (!db.StorageLayouts.Any())
    {
        db.StorageLayouts.AddRange(
            new StorageLayout { RoomCode = "1030", RoomName = "库房", Floor = 1, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "航模器材库房" },
            new StorageLayout { RoomCode = "1011", RoomName = "展厅", Floor = 1, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "作品展示与参观" },
            new StorageLayout { RoomCode = "1012", RoomName = "机械制造加工", Floor = 1, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "机械加工与制造" },
            new StorageLayout { RoomCode = "6010", RoomName = "会议室", Floor = 6, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "会议与办公" },
            new StorageLayout { RoomCode = "6011", RoomName = "电子电路/无人机试飞", Floor = 6, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "电子电路与无人机试飞" },
            new StorageLayout { RoomCode = "6012", RoomName = "办公室", Floor = 6, CabinetCount = 4, ShelfCount = 4, PositionCount = 8, Description = "日常办公" }
        );
        db.SaveChanges();
    }

    // 平面图模式：为尚无 LayoutJson 的房间（含旧数据）回填默认平面图（四周墙 + 居中 1 个货架）
    var layoutBackfilled = false;
    foreach (var l in db.StorageLayouts.Where(l => l.LayoutJson == null))
    {
        l.LayoutJson = DefaultRoomLayoutJson(l.RoomCode);
        layoutBackfilled = true;
    }
    if (layoutBackfilled) db.SaveChanges();
}

// ── Middleware pipeline ──
app.UseTeamPortalExceptionHandler();

// Forwarded Headers：必须在其它中间件之前 —— 限流按 RemoteIpAddress 分桶、审计按它记 IP，
// 晚注册会让它们都拿到代理容器 IP（所有用户共用同一个限流桶）。
// 只信任显式配置的**真实代理地址**（KnownProxies，compose 用固定子网+静态 IP 提供默认值）；
// 未配置时不注册该中间件（直连部署的正常状态）。
var forwarded = ForwardedHeadersSetup.Create(
    builder.Configuration["ForwardedHeaders:KnownNetworks"],
    builder.Configuration["ForwardedHeaders:KnownProxies"],
    int.TryParse(builder.Configuration["ForwardedHeaders:ForwardLimit"], out var forwardLimit) ? forwardLimit : 1);
// 原始 X-Forwarded-For 必须在 UseForwardedHeaders **之前**抓走：中间件消费后会改写/清空该头，
// 之后的请求日志就拿不到代理链原文了（https 下排查真实 IP 需要它）。
app.Use(async (ctx, next) =>
{
    var raw = ctx.Request.Headers["X-Forwarded-For"].ToString();
    if (!string.IsNullOrEmpty(raw)) ctx.Items["raw_xff"] = raw.Length <= 500 ? raw : raw[..500];
    await next();
});

if (forwarded is not null)
{
    app.UseForwardedHeaders(forwarded);
}
else if (!app.Environment.IsDevelopment())
{
    // 直连（无代理）时这是正常状态；但在反代后忘了配置会表现为「所有审计 IP 都是同一个」，
    // 属于排查成本很高的静默故障，所以启动就提示。
    app.Logger.LogWarning(
        "未配置 ForwardedHeaders:KnownProxies：审计日志与登录限流将使用直连对端 IP（代理后部署时全是代理地址）。" +
        "请设置 ForwardedHeaders__KnownProxies=<真实代理容器 IP>（compose 已用固定子网+静态 IP 给默认值）；" +
        "**不要**填 172.16.0.0/12 / 10.0.0.0/8 这类所有私网 —— 那会让来源 IP 可被任意私网来源伪造（审计 #22）。");
}


if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// OpenAPI 文档：始终注册，但只对 staff 开放（原先仅 Development 注册，生产上就没有了）
app.MapOpenApi("/api/admin/openapi").RequireAuthorization("StaffOnly");

// ── 请求日志：**必须注册在认证/授权之前**（不要移回去）──
// 顺序依据（生产实测盲区）：被 401/403 拒绝的请求由鉴权/授权中间件「短路返回」，
// 若日志中间件注册在它们之后，这些请求根本走不到日志中间件 —— 线上 /api/auth/me 的 401 一条都不落。
// 放在它们之前后：await next() 内部仍会完整跑认证（ctx.User 在 next 返回后才读取，此时已填充），
// finally 里记录的 user/status 都是最终值，用户名不会丢。
// 同时放在 UseRateLimiter 之前 —— 429 限流拒绝也能被记录（RequestBody/响应状态均已在 finally 里取最终值）。
app.UseRequestLogging();

app.UseStatusCodePages();
app.UseRateLimiter();
app.UseCors();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

// ── WebTools 静态站：直接托管 G:\ardupilot_log_analysis\WebTools 目录（自定义中间件）。
//    相比反向代理（:8123）：路径天然正确，无 Next rewrite 尾斜杠循环；
//    无尾斜杠目录请求直接返回 index.html（不发 301，避免 iframe 跳成跨源）；
//    HTML 相对资源路径改写为 /webtools/... 绝对路径；iframe 与主站同源，File System Access API 可用。
//    前端守卫已拦未登录，故此处无需额外鉴权。
app.UseWebToolsStatic();

app.MapGet("/", () => Results.Ok(new { status = "ok", service = "TeamPortal API" }));
app.MapHealthChecks("/health");
app.MapAuthEndpoints();
app.MapKnowledgeEndpoints();
app.MapStudyEndpoints();
app.MapInventoryEndpoints();
app.MapEditingPresenceEndpoints();
app.MapAiEndpoints();
app.MapFirmwareEndpoints();
app.MapFirmwareAdminEndpoints();
app.MapAdminEndpoints();
app.MapLogEndpoints();
app.MapClientLogEndpoints();
app.MapWikiEndpoints();
app.MapBaiduEndpoints();
app.MapNotificationEndpoints();
app.MapFileEndpoints();
app.MapDownloadEndpoints();
app.MapSystemAgentEndpoints();
app.MapSettingsEndpoints();
app.MapContentEndpoints();
app.MapPermissionEndpoints();
app.MapAdminContentEndpoints();
app.MapChatEndpoints();
app.MapProfileEndpoints();
app.MapCertificationEndpoints();
app.MapExamEndpoints();
app.MapFlightEndpoints();
app.MapSearchEndpoints();
app.MapTrashEndpoints();
app.MapFinanceEndpoints();
app.MapMaterialEndpoints();
app.MapDeviceEndpoints();
app.MapDeviceAdminEndpoints();
app.MapDeviceBatteryEndpoints();
app.MapBatteryEndpoints();
app.MapDashboardEndpoints();
app.MapStorageEndpoints();
app.MapLabelTemplateEndpoints();
app.MapFlightDiagnosisEndpoints();
app.MapBackupEndpoints();
app.MapMcp("/mcp").RequireAuthorization();
app.MapRuntimeStats();

// 启动时做一次 TLS 证书到期检查（与 MaintenanceWorker 的每日检查同一实现）：
// 部署后立刻能在「系统日志」看到证书状态，无需等到次日 03:00 的维护任务。
TlsCertMonitor.Check(app.Services.GetRequiredService<LogService>(), app.Configuration["Tls:CertPath"]);

app.Run();

// ── Schema migration helper ──
// Uses raw ADO.NET to avoid coupling to evolving EF Core SQL execution APIs.
static void MigrateExistingTables(AppDbContext db)
{
    var conn = db.Database.GetDbConnection();
    try
    {
        if (conn.State != System.Data.ConnectionState.Open)
            conn.Open();

        // Notification.UserId — added after initial table creation
        MigrateSql(conn, "ALTER TABLE Notifications ADD COLUMN UserId INTEGER NULL",
            "duplicate column");

        // PilotProfiles.FlightTypes — added after initial table creation
        MigrateSql(conn, "ALTER TABLE PilotProfiles ADD COLUMN FlightTypes TEXT",
            "duplicate column");

        // PilotProfiles.Skills — 技能标签(逗号分隔),组织架构/队员档案卡片展示
        MigrateSql(conn, "ALTER TABLE PilotProfiles ADD COLUMN Skills TEXT",
            "duplicate column");

        // BatteryRecords.IncidentDate — replaces CycleCount/CapacityMAh/LastUsedDate
        MigrateSql(conn, "ALTER TABLE BatteryRecords ADD COLUMN IncidentDate TEXT DEFAULT (datetime('now'))",
            "duplicate column");

        // IncidentRecords.ReporterUserId — 可见性:按提交人过滤(普通成员只看自己)
        MigrateSql(conn, "ALTER TABLE IncidentRecords ADD COLUMN ReporterUserId INTEGER NULL",
            "duplicate column");

        // IncidentRecords.DepartmentId — 可见性:部长按部门过滤(本部门成员)
        MigrateSql(conn, "ALTER TABLE IncidentRecords ADD COLUMN DepartmentId INTEGER NULL",
            "duplicate column");

        // Notifications.TargetRole — role-based notification filtering
        MigrateSql(conn, "ALTER TABLE Notifications ADD COLUMN TargetRole TEXT NULL",
            "duplicate column");

        // Notifications.Level — UI tier (info/success/warning/critical),默认 info
        MigrateSql(conn, "ALTER TABLE Notifications ADD COLUMN Level TEXT NOT NULL DEFAULT 'info'",
            "duplicate column");
        // Notifications.PayloadJson — 扩展数据(跳转参数、操作类型等)
        MigrateSql(conn, "ALTER TABLE Notifications ADD COLUMN PayloadJson TEXT NULL",
            "duplicate column");
        // 索引:Level 用于按等级过滤/排序
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_Notifications_Level_CreatedAt ON Notifications (Level, CreatedAt)",
            "duplicate");

        // WikiTasks.Model — 任务级 AI 模型选择(覆盖全局 CatalogModel/ContentModel)
        MigrateSql(conn, "ALTER TABLE WikiTasks ADD COLUMN Model TEXT NULL",
            "duplicate column");
        // WikiTasks.CustomCatalogJson — 用户自定义目录(JSON 树),跳过 AI 自动生成
        MigrateSql(conn, "ALTER TABLE WikiTasks ADD COLUMN CustomCatalogJson TEXT NULL",
            "duplicate column");

        // ── New tables (Phase 10+: profiles, flights, batteries, incidents, trash) ──
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS PilotProfiles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL UNIQUE,
                Level TEXT DEFAULT '学员',
                TotalFlightHours REAL DEFAULT 0,
                FirstFlightDate TEXT,
                Bio TEXT,
                EmergencyContact TEXT,
                EmergencyPhone TEXT,
                UpdatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS TrainingRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL,
                CourseName TEXT NOT NULL,
                Score REAL,
                ExamDate TEXT DEFAULT (datetime('now')),
                Examiner TEXT,
                Notes TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS CompetitionRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL,
                CompetitionName TEXT NOT NULL,
                Date TEXT DEFAULT (datetime('now')),
                Event TEXT,
                Ranking TEXT,
                Certificate TEXT,
                Notes TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS BatteryRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BatteryNumber TEXT NOT NULL,
                Health TEXT DEFAULT '正常',
                IncidentDate TEXT DEFAULT (datetime('now')),
                Notes TEXT,
                CreatedAt TEXT DEFAULT (datetime('now'))
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS IncidentRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Type TEXT DEFAULT '设备故障',
                Severity TEXT DEFAULT '一般',
                Description TEXT NOT NULL,
                Date TEXT DEFAULT (datetime('now')),
                Resolution TEXT,
                ReportedBy TEXT,
                CreatedAt TEXT DEFAULT (datetime('now'))
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS InviteCodes (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Code TEXT NOT NULL UNIQUE,
                DepartmentId INTEGER,
                MaxUses INTEGER DEFAULT 1,
                UsedCount INTEGER DEFAULT 0,
                CreatedByUserId INTEGER NOT NULL,
                IsRevoked INTEGER DEFAULT 0,
                ExpiresAt TEXT DEFAULT (datetime('now','+7 days')),
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (DepartmentId) REFERENCES Departments(Id) ON DELETE SET NULL
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS PurchaseRequests (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RequesterUserId INTEGER NOT NULL,
                ItemName TEXT NOT NULL,
                Quantity INTEGER DEFAULT 1,
                EstimatedPrice REAL DEFAULT 0,
                ActualPrice REAL,
                Reason TEXT DEFAULT '',
                Status TEXT DEFAULT 'pending',
                ApproverUserId INTEGER,
                ApprovedAt TEXT,
                PurchasedAt TEXT,
                ReceivedAt TEXT,
                RejectReason TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (RequesterUserId) REFERENCES Users(Id) ON DELETE CASCADE,
                FOREIGN KEY (ApproverUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);

        // InventoryItem new columns (Phase: material grading)
        MigrateSql(conn, "ALTER TABLE InventoryItems ADD COLUMN Grade TEXT DEFAULT 'C'",
            "duplicate column");
        MigrateSql(conn, "ALTER TABLE InventoryItems ADD COLUMN UnitPrice REAL DEFAULT 0",
            "duplicate column");
        // 注意：ProjectTag 与 DepartmentId（归属部门）均已于 2026-09 删除。
        // 这里原先各有一句 ADD COLUMN，会在每次启动把删掉的列又加回来，让迁移的
        // 效果悄悄失效 —— 已一并移除。新增列走 EF 迁移，不再往本函数加语句。
        MigrateSql(conn, "ALTER TABLE InventoryItems ADD COLUMN LocationCode TEXT",
            "duplicate column");
        // SQLite forbids ADD COLUMN with a non-constant default — add bare column, then backfill
        MigrateSql(conn, "ALTER TABLE InventoryItems ADD COLUMN CreatedAt TEXT",
            "duplicate column");
        MigrateSql(conn, "UPDATE InventoryItems SET CreatedAt = UpdatedAt WHERE CreatedAt IS NULL",
            "no such column"); // harmless on re-run: column already filled
        // Old Location column was NOT NULL but model dropped it — make nullable
        MakeColumnNullable(conn, "InventoryItems", "Location");

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS TrashItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OriginalTable TEXT NOT NULL,
                OriginalId INTEGER NOT NULL,
                Title TEXT NOT NULL,
                DataJson TEXT DEFAULT '{}',
                DeletedByUserId INTEGER NOT NULL,
                DeletedByName TEXT,
                DeletedAt TEXT DEFAULT (datetime('now'))
            )
        """);

        // ── Material grading: new tables ──
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS CheckoutRequests (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InventoryItemId INTEGER NOT NULL,
                RequesterUserId INTEGER NOT NULL,
                Quantity INTEGER NOT NULL,
                Grade TEXT NOT NULL DEFAULT 'C',
                Status TEXT NOT NULL DEFAULT 'pending_dept',
                DeptApproverUserId INTEGER,
                AdminApproverUserId INTEGER,
                Note TEXT,
                RejectReason TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                ApprovedAt TEXT,
                ReturnedAt TEXT,
                FOREIGN KEY (InventoryItemId) REFERENCES InventoryItems(Id) ON DELETE CASCADE,
                FOREIGN KEY (RequesterUserId) REFERENCES Users(Id) ON DELETE CASCADE,
                FOREIGN KEY (DeptApproverUserId) REFERENCES Users(Id) ON DELETE SET NULL,
                FOREIGN KEY (AdminApproverUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS CheckinRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                CheckoutRequestId INTEGER NOT NULL UNIQUE,
                Condition TEXT NOT NULL DEFAULT 'normal',
                HasPhoto INTEGER NOT NULL DEFAULT 0,
                TestNotes TEXT,
                PhotoUrl TEXT,
                CheckedByUserId INTEGER NOT NULL,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (CheckoutRequestId) REFERENCES CheckoutRequests(Id) ON DELETE CASCADE,
                FOREIGN KEY (CheckedByUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS Stocktakes (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Type TEXT NOT NULL DEFAULT 'weekly',
                Grade TEXT NOT NULL DEFAULT 'A',
                Status TEXT NOT NULL DEFAULT 'in_progress',
                StartedAt TEXT DEFAULT (datetime('now')),
                CompletedAt TEXT,
                CreatedByUserId INTEGER NOT NULL,
                FOREIGN KEY (CreatedByUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS StocktakeItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                StocktakeId INTEGER NOT NULL,
                InventoryItemId INTEGER NOT NULL,
                SystemQty INTEGER NOT NULL DEFAULT 0,
                ActualQty INTEGER,
                Difference INTEGER,
                Note TEXT,
                CheckedByUserId INTEGER,
                FOREIGN KEY (StocktakeId) REFERENCES Stocktakes(Id) ON DELETE CASCADE,
                FOREIGN KEY (InventoryItemId) REFERENCES InventoryItems(Id) ON DELETE CASCADE,
                FOREIGN KEY (CheckedByUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DamageReports (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InventoryItemId INTEGER NOT NULL,
                UserId INTEGER NOT NULL,
                Type TEXT NOT NULL DEFAULT 'damage',
                Description TEXT NOT NULL,
                IsApprovedTest INTEGER NOT NULL DEFAULT 0,
                Liability TEXT NOT NULL DEFAULT 'pending',
                CompensationAmount REAL,
                Resolution TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (InventoryItemId) REFERENCES InventoryItems(Id) ON DELETE CASCADE,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);

        // ── Room storage layouts (Phase: storage visualization) ──
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS StorageLayouts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RoomCode TEXT NOT NULL UNIQUE,
                RoomName TEXT NOT NULL,
                Floor INTEGER NOT NULL,
                CabinetCount INTEGER NOT NULL DEFAULT 4,
                ShelfCount INTEGER NOT NULL DEFAULT 4,
                PositionCount INTEGER NOT NULL DEFAULT 8,
                Description TEXT,
                UpdatedAt TEXT DEFAULT (datetime('now'))
            )
        """);

        // StorageLayouts.LayoutJson — 平面图 JSON（可视化编辑器），空则回退旧网格模式
        MigrateSql(conn, "ALTER TABLE StorageLayouts ADD COLUMN LayoutJson TEXT",
            "duplicate column");

        // ── OperationLogs(操作审计日志,与 SystemLogs 分离)— 全新表,EnsureCreated 对已有库不会创建,需手动建
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS OperationLogs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER,
                UserName TEXT NOT NULL,
                Action TEXT NOT NULL,
                TargetType TEXT,
                TargetId TEXT,
                Data TEXT,
                IpAddress TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_OperationLogs_UserName_CreatedAt ON OperationLogs (UserName, CreatedAt)");
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_OperationLogs_Action_CreatedAt ON OperationLogs (Action, CreatedAt)");

        // ── 设备接入(ESP32 等):设备凭据 + 遥测流水 — 全新表,已有库不会由迁移自动创建
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS Devices (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                DeviceKey TEXT NOT NULL,
                SecretHash TEXT NOT NULL,
                Type TEXT DEFAULT 'esp32',
                LocationCode TEXT,
                FirmwareVersion TEXT,
                Enabled INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                LastSeenAt TEXT,
                LastSeenIp TEXT
            )
        """);
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_Devices_DeviceKey ON Devices (DeviceKey)");

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DeviceTelemetries (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DeviceId INTEGER NOT NULL,
                Kind TEXT NOT NULL DEFAULT 'telemetry',
                PayloadJson TEXT NOT NULL DEFAULT '{}',
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (DeviceId) REFERENCES Devices(Id) ON DELETE CASCADE
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_DeviceTelemetries_DeviceId_CreatedAt ON DeviceTelemetries (DeviceId, CreatedAt)");
        // 幂等键 + 事件真实时间（补传时与 CreatedAt 区分）
        MigrateSql(conn, "ALTER TABLE DeviceTelemetries ADD COLUMN RequestId TEXT",
            "duplicate column");
        MigrateSql(conn, "ALTER TABLE DeviceTelemetries ADD COLUMN OccurredAt TEXT",
            "duplicate column");
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_DeviceTelemetries_DeviceId_RequestId ON DeviceTelemetries (DeviceId, RequestId) WHERE RequestId IS NOT NULL");

        // ── 电池单件台账 + 借还流水 — 全新表,已有库不会由迁移自动创建
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS BatteryItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Code TEXT NOT NULL,
                Model TEXT,
                Status TEXT NOT NULL DEFAULT 'in_stock',
                Health TEXT,
                CurrentBorrowerId INTEGER,
                BorrowedAt TEXT,
                Notes TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (CurrentBorrowerId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_BatteryItems_Code ON BatteryItems (Code)");

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS BatteryLoans (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BatteryId INTEGER NOT NULL,
                UserId INTEGER NOT NULL,
                BorrowedAt TEXT NOT NULL DEFAULT (datetime('now')),
                ReturnedAt TEXT,
                ReturnedByUserId INTEGER,
                Note TEXT,
                FOREIGN KEY (BatteryId) REFERENCES BatteryItems(Id) ON DELETE CASCADE,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE RESTRICT,
                FOREIGN KEY (ReturnedByUserId) REFERENCES Users(Id) ON DELETE SET NULL
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_BatteryLoans_BatteryId ON BatteryLoans (BatteryId)");
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_BatteryLoans_UserId_ReturnedAt ON BatteryLoans (UserId, ReturnedAt)");
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_BatteryLoans_BorrowedAt ON BatteryLoans (BorrowedAt)");

        // Users.DisplayName — 显示姓名（用户可自改），登录名不动
        MigrateSql(conn, "ALTER TABLE Users ADD COLUMN DisplayName TEXT",
            "duplicate column");
        // Users.StudentId — 学号（设备终端认人）
        MigrateSql(conn, "ALTER TABLE Users ADD COLUMN StudentId TEXT",
            "duplicate column");
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_Users_StudentId ON Users (StudentId)");
        // IdentityDisabled — 身份挂失（堵学号冒名）
        MigrateSql(conn, "ALTER TABLE Users ADD COLUMN IdentityDisabled INTEGER NOT NULL DEFAULT 0",
            "duplicate column");

        // ── 设备内用户会话（设备登录后借还，不复用用户 JWT）
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DeviceSessions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DeviceId INTEGER NOT NULL,
                UserId INTEGER NOT NULL,
                TokenHash TEXT NOT NULL,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                ExpiresAt TEXT NOT NULL,
                RevokedAt TEXT,
                CreatedIp TEXT,
                FOREIGN KEY (DeviceId) REFERENCES Devices(Id) ON DELETE CASCADE,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_DeviceSessions_TokenHash ON DeviceSessions (TokenHash)");
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_DeviceSessions_ExpiresAt ON DeviceSessions (ExpiresAt)");
        // UserTokenVersion — 会话绑定用户 TokenVersion（改密/改角色后旧会话作废）
        MigrateSql(conn, "ALTER TABLE DeviceSessions ADD COLUMN UserTokenVersion INTEGER NOT NULL DEFAULT 0",
            "duplicate column");
        // Method — 认人方式（password/idcode），随借还流水标记弱认定
        MigrateSql(conn, "ALTER TABLE DeviceSessions ADD COLUMN Method TEXT NOT NULL DEFAULT 'password'",
            "duplicate column");
        MigrateSql(conn, "ALTER TABLE BatteryLoans ADD COLUMN AuthMethod TEXT",
            "duplicate column");
        // RemindedAt — 超时提醒去重（每日提醒一次）
        MigrateSql(conn, "ALTER TABLE BatteryLoans ADD COLUMN RemindedAt TEXT",
            "duplicate column");

        // ── 设备借还幂等（同设备同 requestId 只执行一次）
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DeviceActionRequests (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DeviceId INTEGER NOT NULL,
                RequestId TEXT NOT NULL,
                Action TEXT NOT NULL,
                BatteryCode TEXT NOT NULL,
                StudentNo TEXT NOT NULL,
                StatusCode INTEGER NOT NULL DEFAULT 200,
                ResponseJson TEXT NOT NULL DEFAULT '{}',
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (DeviceId) REFERENCES Devices(Id) ON DELETE CASCADE
            )
            """);
        MigrateSql(conn, "CREATE UNIQUE INDEX IF NOT EXISTS IX_DeviceActionRequests_Device_Request ON DeviceActionRequests (DeviceId, RequestId)");

        // ── SystemLogs 索引(性能 #2:管理页查询全表扫描→索引查找)──
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_SystemLogs_Level_CreatedAt ON SystemLogs (Level, CreatedAt)", "duplicate");
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_SystemLogs_Category_CreatedAt ON SystemLogs (Category, CreatedAt)", "duplicate");

        // ── Notifications 索引(性能 #13:铃铛加载全表扫描)──
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_Notifications_UserId_IsRead_CreatedAt ON Notifications (UserId, IsRead, CreatedAt)", "duplicate");

        // ── WikiTasks 索引(性能 #13:WikiProcessingWorker 每 30s 轮询)──
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_WikiTasks_Status_CreatedAt ON WikiTasks (Status, CreatedAt)", "duplicate");

        // ── 组织考核认证:个人技能认证 + 部门考核(组织架构改造新增)— 全新表,EnsureCreated 对已有库不生效
        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS SkillCertifications (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL,
                CertName TEXT NOT NULL,
                Level TEXT DEFAULT '',
                Status TEXT DEFAULT 'pending',
                CertDate TEXT,
                Notes TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_SkillCertifications_UserId ON SkillCertifications (UserId)");

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DepartmentExams (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DepartmentId INTEGER NOT NULL,
                Title TEXT NOT NULL,
                ExamType TEXT DEFAULT 'theory',
                Status TEXT DEFAULT 'ongoing',
                ExamDate TEXT,
                CreatedByUserId INTEGER NOT NULL,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (DepartmentId) REFERENCES Departments(Id) ON DELETE CASCADE
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_DepartmentExams_DepartmentId ON DepartmentExams (DepartmentId)");

        MigrateSql(conn, """
            CREATE TABLE IF NOT EXISTS DepartmentExamResults (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ExamId INTEGER NOT NULL,
                UserId INTEGER NOT NULL,
                Passed INTEGER NOT NULL DEFAULT 0,
                Score REAL,
                Notes TEXT,
                CreatedAt TEXT DEFAULT (datetime('now')),
                FOREIGN KEY (ExamId) REFERENCES DepartmentExams(Id) ON DELETE CASCADE,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE,
                UNIQUE (ExamId, UserId)
            )
        """);
        MigrateSql(conn, "CREATE INDEX IF NOT EXISTS IX_DepartmentExamResults_ExamId ON DepartmentExamResults (ExamId)");
    }
    catch (Exception ex)
    {
        // Keep startup alive but surface the failure — will retry on next start
        Console.WriteLine($"[WARN] DB migration failed, will retry on next start: {ex}");
    }
}

static void MigrateSql(System.Data.Common.DbConnection conn, string sql, string? ignoreMsg = null)
{
    try
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
    catch (Microsoft.Data.Sqlite.SqliteException ex) when (ignoreMsg is not null && ex.Message.Contains(ignoreMsg))
    {
        // Expected on subsequent runs
    }
}

/// <summary>Make a column nullable. SQLite can't ALTER COLUMN, so recreates the table.</summary>
static void MakeColumnNullable(System.Data.Common.DbConnection conn, string table, string column)
{
    try
    {
        using var info = conn.CreateCommand();
        info.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var r = info.ExecuteReader();
        while (r.Read())
        {
            if (r.GetString(1) == column && !r.IsDBNull(3) && r.GetBoolean(3)) // notnull == 1 → needs fix
            {
                r.Close();
                var temp = $"\"{table}_migrate\"";
                var ddl = GetCreateSql(conn, table);
                var newDdl = ddl.Replace($"\"{column}\" TEXT NOT NULL", $"\"{column}\" TEXT NULL")
                                .Replace($"\"{column}\" INTEGER NOT NULL", $"\"{column}\" INTEGER NULL")
                                .Replace($"\"{column}\" REAL NOT NULL", $"\"{column}\" REAL NULL")
                                .Replace($"\"{column}\" BLOB NOT NULL", $"\"{column}\" BLOB NULL");
                if (newDdl == ddl) return; // no change needed
                using var tx = conn.BeginTransaction();
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = $"CREATE TABLE {temp} {newDdl[(newDdl.IndexOf('('))..]}";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = $"INSERT INTO {temp} SELECT * FROM \"{table}\"";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = $"DROP TABLE \"{table}\"";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = $"ALTER TABLE {temp} RENAME TO \"{table}\"";
                    cmd.ExecuteNonQuery();
                    tx.Commit();
                    Console.WriteLine($"[MIGRATE] Made {table}.{column} nullable");
                }
                catch { tx.Rollback(); throw; }
                return;
            }
        }
    }
    catch (Exception ex) when (ex.Message.Contains("duplicate") || ex.Message.Contains("already exists"))
    {
        // Expected on re-run
    }
}

static string GetCreateSql(System.Data.Common.DbConnection conn, string table)
{
    using var cmd = conn.CreateCommand();
    cmd.CommandText = $"SELECT sql FROM sqlite_master WHERE name='{table}' AND type='table'";
    return (string?)cmd.ExecuteScalar() ?? "";
}

/// <summary>默认平面图：900×600 画布，四周墙 + 居中一个货架占位（locCode 随房间号）</summary>
static string DefaultRoomLayoutJson(string roomCode) => $$"""
    {
      "width": 900, "height": 600,
      "walls": [
        { "id": "w1", "x": 20, "y": 20, "w": 860, "h": 10, "rotation": 0 },
        { "id": "w2", "x": 20, "y": 570, "w": 860, "h": 10, "rotation": 0 },
        { "id": "w3", "x": 20, "y": 20, "w": 10, "h": 560, "rotation": 0 },
        { "id": "w4", "x": 870, "y": 20, "w": 10, "h": 560, "rotation": 0 }
      ],
      "doors": [], "windows": [],
      "items": [
        { "id": "it1", "type": "shelf", "name": "A货架", "x": 330, "y": 240, "w": 240, "h": 120, "rotation": 0, "locCode": "{{roomCode}}-A", "shelfCount": 4, "positionCount": 8 }
      ]
    }
    """;

// 供集成测试(WebApplicationFactory<Program>)引用的入口标记
public partial class Program
{
    /// <summary>
    /// JWT 签名密钥的启动校验（纯函数，无副作用，便于单测）。
    /// 返回 null = 通过；返回非 null = 拒绝启动的中文原因。
    ///
    /// 为什么必须拒绝占位密钥：.env.example 里的
    /// "change-me-to-a-random-string-at-least-32-chars" 有 45 字符，
    /// 能通过原来只校验"长度 ≥ 32"的逻辑；仓库是公开的，这个值等于公开密钥，
    /// 任何人拿到它都能伪造 role=admin 的 JWT，线上若直接 cp .env.example 就会后台被接管。
    ///
    /// 为什么生产缺密钥不随机生成：随机密钥每次重启都变，已签发 token 全部失效，
    /// 表现为全员反复掉线（"能跑但不对"）。生产应启动即失败，逼部署方显式配置。
    /// </summary>
    internal static string? ValidateJwtKey(string? key, bool isProduction)
    {
        if (string.IsNullOrWhiteSpace(key))
            return isProduction ? "生产环境必须配置 JWT__KEY（≥32 字符），拒绝以随机密钥启动" : null;

        // 已知占位值（忽略大小写）。先判占位、再判长度：占位串通常够长，
        // 反过来先判长度会让最危险的占位密钥被当成合法密钥放行。
        var knownPlaceholders = new[] { "change-me", "changeme", "your-secret", "your_jwt" };
        foreach (var placeholder in knownPlaceholders)
        {
            if (key.Contains(placeholder, StringComparison.OrdinalIgnoreCase))
                return "检测到 JWT 占位密钥，必须替换为随机值（openssl rand -base64 48）";
        }

        // 保留原有文案，避免部署文档/运维习惯失效
        if (key.Length < 32)
            return "Jwt:Key 长度不足32字符，请在环境变量 JWT__KEY 中设置";

        return null;
    }
}