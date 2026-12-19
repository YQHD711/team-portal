using Microsoft.EntityFrameworkCore;
using TeamPortal.Data.Models;

namespace TeamPortal.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<WikiTask> WikiTasks => Set<WikiTask>();
    public DbSet<SharedFile> SharedFiles => Set<SharedFile>();
    public DbSet<SystemLog> SystemLogs => Set<SystemLog>();
    public DbSet<OperationLog> OperationLogs => Set<OperationLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationDismissal> NotificationDismissals => Set<NotificationDismissal>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();
    public DbSet<PilotProfile> PilotProfiles => Set<PilotProfile>();
    public DbSet<TrainingRecord> TrainingRecords => Set<TrainingRecord>();
    public DbSet<CompetitionRecord> CompetitionRecords => Set<CompetitionRecord>();
    public DbSet<BatteryRecord> BatteryRecords => Set<BatteryRecord>();
    public DbSet<IncidentRecord> IncidentRecords => Set<IncidentRecord>();
    public DbSet<TrashItem> TrashItems => Set<TrashItem>();
    public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<CheckoutRequest> CheckoutRequests => Set<CheckoutRequest>();
    public DbSet<CheckinRecord> CheckinRecords => Set<CheckinRecord>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeItem> StocktakeItems => Set<StocktakeItem>();
    public DbSet<DamageReport> DamageReports => Set<DamageReport>();
    public DbSet<StorageLayout> StorageLayouts => Set<StorageLayout>();
    public DbSet<SkillCertification> SkillCertifications => Set<SkillCertification>();
    public DbSet<DepartmentExam> DepartmentExams => Set<DepartmentExam>();
    public DbSet<DepartmentExamResult> DepartmentExamResults => Set<DepartmentExamResult>();
    public DbSet<StudyProgress> StudyProgresses => Set<StudyProgress>();
    public DbSet<WikiDocEdit> WikiDocEdits => Set<WikiDocEdit>();
    public DbSet<LabelTemplate> LabelTemplates => Set<LabelTemplate>();
    public DbSet<FlightDiagnosisRecord> FlightDiagnosisRecords => Set<FlightDiagnosisRecord>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceTelemetry> DeviceTelemetries => Set<DeviceTelemetry>();
    public DbSet<BatteryItem> BatteryItems => Set<BatteryItem>();
    public DbSet<BatteryLoan> BatteryLoans => Set<BatteryLoan>();
    public DbSet<DeviceSession> DeviceSessions => Set<DeviceSession>();
    public DbSet<DeviceActionRequest> DeviceActionRequests => Set<DeviceActionRequest>();
    public DbSet<SiteText> SiteTexts => Set<SiteText>();
    public DbSet<GuideContent> GuideContents => Set<GuideContent>();
    public DbSet<UserTourProgress> UserTourProgresses => Set<UserTourProgress>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(u => u.Username).IsUnique();
            entity.Property(u => u.Username).IsRequired().HasMaxLength(50);
            entity.Property(u => u.Role).HasMaxLength(20);
            // 公开 URL 标识：唯一、不可枚举（见 Services/Slug.cs）
            entity.Property(u => u.Slug).HasMaxLength(40);
            entity.HasIndex(u => u.Slug).IsUnique();
            // 学号：设备认人的现实标识，全队唯一（可空）
            entity.Property(u => u.StudentId).HasMaxLength(30);
            entity.HasIndex(u => u.StudentId).IsUnique();
            entity.Property(u => u.IdentityDisabled).HasDefaultValue(false);
        });

        modelBuilder.Entity<User>()
            .HasOne(u => u.Department)
            .WithMany()
            .HasForeignKey(u => u.DepartmentId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<WikiTask>(entity =>
        {
            entity.Property(t => t.ProjectName).HasMaxLength(100);
            entity.Property(t => t.Status).HasMaxLength(20);
        });

        modelBuilder.Entity<WikiDocEdit>(entity =>
        {
            entity.Property(m => m.Path).HasMaxLength(400);
            entity.Property(m => m.Lang).HasMaxLength(8);
            entity.Property(m => m.Editor).HasMaxLength(100);
            // 同一任务同一语言的同一篇文档只留一条标记（写接口按此三列 upsert）
            entity.HasIndex(m => new { m.TaskId, m.Lang, m.Path }).IsUnique();
        });

        modelBuilder.Entity<Department>(entity =>
        {
            entity.Property(d => d.Name).IsRequired().HasMaxLength(50);
        });

        modelBuilder.Entity<InventoryItem>(entity =>
        {
            entity.Property(i => i.Name).IsRequired().HasMaxLength(100);
            entity.Property(i => i.Category).HasMaxLength(50);
            entity.Property(i => i.Code).HasMaxLength(60);
            entity.Property(i => i.LocationCode).HasMaxLength(50);
            entity.Property(i => i.Status).HasMaxLength(20);
            entity.Property(i => i.Grade).HasMaxLength(1);
            // 编码全队唯一。SQLite 的唯一索引允许多个 NULL，所以"未贴标"的
            // 物料可以有很多条，但一旦填了编码就不能重复。
            entity.HasIndex(i => i.Code).IsUnique();
        });

        modelBuilder.Entity<SystemSetting>(entity =>
        {
            entity.HasKey(s => s.Key);
            entity.Property(s => s.Value).HasMaxLength(2000);
            entity.Property(s => s.Category).HasMaxLength(50);
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.HasIndex(c => c.SessionId);
            entity.HasIndex(c => new { c.UserName, c.CreatedAt });
            entity.Property(c => c.Content).HasMaxLength(10000);
            entity.Property(c => c.Role).HasMaxLength(20);
        });

        modelBuilder.Entity<InventoryTransaction>(entity =>
        {
            entity.HasIndex(t => t.InventoryItemId);
            entity.HasIndex(t => t.CreatedAt);
            entity.Property(t => t.Type).IsRequired().HasMaxLength(20);
            entity.Property(t => t.UserName).IsRequired().HasMaxLength(50);
            // Restrict：删物料不许抹掉对账流水（Quantity 与流水将永久对不上）
            entity.HasOne(t => t.Item)
                .WithMany()
                .HasForeignKey(t => t.InventoryItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PilotProfile>(entity =>
        {
            entity.HasIndex(p => p.UserId).IsUnique();
            entity.Property(p => p.Level).HasMaxLength(20);
            entity.Property(p => p.EmergencyContact).HasMaxLength(50);
            entity.Property(p => p.EmergencyPhone).HasMaxLength(30);
            entity.HasOne(p => p.User)
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TrainingRecord>(entity =>
        {
            entity.HasIndex(t => t.UserId);
            entity.Property(t => t.CourseName).IsRequired().HasMaxLength(100);
            entity.Property(t => t.Examiner).HasMaxLength(50);
            entity.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CompetitionRecord>(entity =>
        {
            entity.HasIndex(c => c.UserId);
            entity.Property(c => c.CompetitionName).IsRequired().HasMaxLength(100);
            entity.Property(c => c.Event).HasMaxLength(50);
            entity.Property(c => c.Ranking).HasMaxLength(30);
            entity.HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BatteryRecord>(entity =>
        {
            entity.HasIndex(b => b.BatteryNumber);
            entity.Property(b => b.BatteryNumber).IsRequired().HasMaxLength(50);
            entity.Property(b => b.Health).HasMaxLength(20);
            entity.Property(b => b.Notes).HasMaxLength(500);
        });

        modelBuilder.Entity<IncidentRecord>(entity =>
        {
            entity.HasIndex(i => i.Date);
            entity.Property(i => i.Type).HasMaxLength(30);
            entity.Property(i => i.Severity).HasMaxLength(20);
            entity.Property(i => i.Description).IsRequired();
            entity.Property(i => i.ReportedBy).HasMaxLength(50);
        });

        modelBuilder.Entity<TrashItem>(entity =>
        {
            entity.HasIndex(t => t.DeletedAt);
            entity.Property(t => t.OriginalTable).IsRequired().HasMaxLength(50);
            entity.Property(t => t.Title).IsRequired().HasMaxLength(200);
            entity.Property(t => t.DeletedByName).HasMaxLength(50);
        });

        modelBuilder.Entity<StudyProgress>(entity =>
        {
            // 一个用户对一个课时只有一条记录；完成率统计按 UserId+Path 命中
            entity.HasIndex(p => new { p.UserId, p.Path }).IsUnique();
            entity.Property(p => p.Path).IsRequired().HasMaxLength(400);
            entity.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationDismissal>(entity =>
        {
            // 一个用户对一条通知只留一条清除标记；查询按 UserId + NotificationId 命中
            entity.HasIndex(d => new { d.UserId, d.NotificationId }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InviteCode>(entity =>
        {
            entity.HasIndex(i => i.Code).IsUnique();
            entity.Property(i => i.Code).IsRequired().HasMaxLength(20);
        });

        modelBuilder.Entity<PurchaseRequest>(entity =>
        {
            entity.HasIndex(p => p.Status);
            entity.HasIndex(p => p.RequesterUserId);
            entity.Property(p => p.ItemName).IsRequired().HasMaxLength(200);
            entity.Property(p => p.Status).HasMaxLength(20);
            entity.Property(p => p.RejectReason).HasMaxLength(500);
            entity.HasOne(p => p.Requester)
                .WithMany()
                .HasForeignKey(p => p.RequesterUserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(p => p.Approver)
                .WithMany()
                .HasForeignKey(p => p.ApproverUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CheckoutRequest>(entity =>
        {
            entity.HasIndex(c => c.Status);
            entity.HasIndex(c => c.RequesterUserId);
            entity.Property(c => c.Grade).HasMaxLength(1);
            entity.Property(c => c.Status).HasMaxLength(20);
            entity.Property(c => c.Note).HasMaxLength(500);
            entity.Property(c => c.RejectReason).HasMaxLength(500);
            // Restrict：领用单/借用人是责任证据，删物料/删用户都不许抹掉
            entity.HasOne(c => c.Item)
                .WithMany()
                .HasForeignKey(c => c.InventoryItemId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(c => c.Requester)
                .WithMany()
                .HasForeignKey(c => c.RequesterUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(c => c.DeptApprover)
                .WithMany()
                .HasForeignKey(c => c.DeptApproverUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(c => c.AdminApprover)
                .WithMany()
                .HasForeignKey(c => c.AdminApproverUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CheckinRecord>(entity =>
        {
            entity.HasIndex(c => c.CheckoutRequestId).IsUnique();
            entity.Property(c => c.Condition).HasMaxLength(20);
            entity.Property(c => c.TestNotes).HasMaxLength(1000);
            entity.HasOne(c => c.CheckoutRequest)
                .WithOne(c => c.Checkin)
                .HasForeignKey<CheckinRecord>(c => c.CheckoutRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(c => c.CheckedBy)
                .WithMany()
                .HasForeignKey(c => c.CheckedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Stocktake>(entity =>
        {
            entity.HasIndex(s => s.Status);
            entity.Property(s => s.Type).HasMaxLength(20);
            entity.Property(s => s.Grade).HasMaxLength(1);
            entity.Property(s => s.Status).HasMaxLength(20);
            entity.HasOne(s => s.CreatedBy)
                .WithMany()
                .HasForeignKey(s => s.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StocktakeItem>(entity =>
        {
            entity.HasIndex(s => new { s.StocktakeId, s.InventoryItemId }).IsUnique();
            entity.Property(s => s.Note).HasMaxLength(500);
            entity.HasOne(s => s.Stocktake)
                .WithMany(s => s.Items)
                .HasForeignKey(s => s.StocktakeId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.InventoryItem)
                .WithMany()
                .HasForeignKey(s => s.InventoryItemId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(s => s.CheckedBy)
                .WithMany()
                .HasForeignKey(s => s.CheckedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DamageReport>(entity =>
        {
            entity.HasIndex(d => d.InventoryItemId);
            entity.Property(d => d.Type).HasMaxLength(20);
            entity.Property(d => d.Description).IsRequired();
            entity.Property(d => d.Liability).HasMaxLength(20);
            entity.Property(d => d.Resolution).HasMaxLength(1000);
            // Restrict：报损记录是定责证据，删除不联动
            entity.HasOne(d => d.Item)
                .WithMany()
                .HasForeignKey(d => d.InventoryItemId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(d => d.User)
                .WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StorageLayout>(entity =>
        {
            entity.HasIndex(l => l.RoomCode).IsUnique();
            entity.Property(l => l.RoomCode).IsRequired().HasMaxLength(10);
            entity.Property(l => l.RoomName).IsRequired().HasMaxLength(50);
        });

        modelBuilder.Entity<OperationLog>(entity =>
        {
            entity.HasIndex(o => new { o.UserName, o.CreatedAt });
            entity.HasIndex(o => new { o.Action, o.CreatedAt });
            entity.Property(o => o.UserName).IsRequired().HasMaxLength(50);
            entity.Property(o => o.Action).IsRequired().HasMaxLength(50);
            entity.Property(o => o.TargetType).HasMaxLength(50);
            entity.Property(o => o.TargetId).HasMaxLength(200);
        });

        modelBuilder.Entity<SkillCertification>(entity =>
        {
            entity.HasIndex(s => s.UserId);
            entity.Property(s => s.CertName).IsRequired().HasMaxLength(100);
            entity.Property(s => s.Level).HasMaxLength(20);
            entity.Property(s => s.Status).HasMaxLength(20);
            entity.Property(s => s.Notes).HasMaxLength(500);
            entity.HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DepartmentExam>(entity =>
        {
            entity.HasIndex(e => e.DepartmentId);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ExamType).HasMaxLength(20);
            entity.Property(e => e.Status).HasMaxLength(20);
            entity.HasOne(e => e.Department)
                .WithMany()
                .HasForeignKey(e => e.DepartmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DepartmentExamResult>(entity =>
        {
            entity.HasIndex(r => new { r.ExamId, r.UserId }).IsUnique();
            entity.Property(r => r.Notes).HasMaxLength(500);
            entity.HasOne(r => r.Exam)
                .WithMany()
                .HasForeignKey(r => r.ExamId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── 邀请码创建人 & 队员邀请人（2026-09）──
        modelBuilder.Entity<InviteCode>(entity =>
        {
            entity.HasIndex(c => c.CreatedByUserId);
            entity.HasOne(c => c.CreatedByUser)
                .WithMany()
                .HasForeignKey(c => c.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(u => u.InvitedByUserId);
            entity.HasOne(u => u.InvitedByUser)
                .WithMany()
                .HasForeignKey(u => u.InvitedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ── 标签导出模板（task-17，管理员维护、全队共用）──
        modelBuilder.Entity<LabelTemplate>(entity =>
        {
            entity.Property(t => t.Name).IsRequired().HasMaxLength(100);
            entity.Property(t => t.Background).IsRequired().HasMaxLength(9);
            entity.Property(t => t.ElementsJson).IsRequired();
            entity.Property(t => t.UpdatedBy).HasMaxLength(100);
        });

        // ── 诊断历史（诊断功能第二轮）──
        // 列表按"谁能看全部"过滤 CreatedByUserId、按时间倒序；fileName 用于同一日志的回看/对比。
        modelBuilder.Entity<FlightDiagnosisRecord>(entity =>
        {
            entity.Property(r => r.FileName).IsRequired().HasMaxLength(300);
            entity.Property(r => r.Vehicle).IsRequired().HasMaxLength(64);
            entity.Property(r => r.VehicleKind).IsRequired().HasMaxLength(32);
            entity.Property(r => r.FirmwareVersion).IsRequired().HasMaxLength(64);
            entity.Property(r => r.CreatedBy).HasMaxLength(100);
            entity.Property(r => r.WarningsJson).IsRequired();
            entity.Property(r => r.FindingsJson).IsRequired();
            entity.HasIndex(r => new { r.CreatedByUserId, r.CreatedAt });
            entity.HasIndex(r => r.FileName);
            entity.HasIndex(r => r.CreatedAt);
        });

        // ── 设备接入（ESP32 等）：设备凭据 + 遥测流水 ──
        modelBuilder.Entity<Device>(entity =>
        {
            entity.Property(d => d.Name).IsRequired().HasMaxLength(100);
            entity.Property(d => d.DeviceKey).IsRequired().HasMaxLength(40);
            entity.HasIndex(d => d.DeviceKey).IsUnique();
            entity.Property(d => d.SecretHash).IsRequired().HasMaxLength(200);
            entity.Property(d => d.Type).HasMaxLength(20);
            entity.Property(d => d.LocationCode).HasMaxLength(50);
            entity.Property(d => d.FirmwareVersion).HasMaxLength(50);
            entity.Property(d => d.LastSeenIp).HasMaxLength(64);
        });

        modelBuilder.Entity<DeviceTelemetry>(entity =>
        {
            entity.HasIndex(t => t.DeviceId);
            entity.HasIndex(t => t.CreatedAt);
            entity.HasIndex(t => new { t.DeviceId, t.RequestId }).IsUnique()
                .HasFilter("\"RequestId\" IS NOT NULL");
            entity.Property(t => t.Kind).IsRequired().HasMaxLength(32);
            entity.Property(t => t.RequestId).HasMaxLength(64);
            entity.Property(t => t.PayloadJson).IsRequired();
            entity.HasOne(t => t.Device)
                .WithMany()
                .HasForeignKey(t => t.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeviceActionRequest>(entity =>
        {
            entity.HasIndex(r => new { r.DeviceId, r.RequestId }).IsUnique();
            entity.HasIndex(r => r.CreatedAt);
            entity.Property(r => r.RequestId).IsRequired().HasMaxLength(64);
            entity.Property(r => r.Action).IsRequired().HasMaxLength(16);
            entity.Property(r => r.BatteryCode).IsRequired().HasMaxLength(50);
            entity.Property(r => r.StudentNo).IsRequired().HasMaxLength(60);
            entity.HasOne<Device>()
                .WithMany()
                .HasForeignKey(r => r.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── 电池单件台账 + 借还流水 ──
        modelBuilder.Entity<BatteryItem>(entity =>
        {
            entity.Property(b => b.Code).IsRequired().HasMaxLength(50);
            // 编码全队唯一；扫码查询大小写不敏感（查询侧统一转大写）
            entity.HasIndex(b => b.Code).IsUnique();
            entity.Property(b => b.Model).HasMaxLength(100);
            entity.Property(b => b.Status).HasMaxLength(20);
            entity.Property(b => b.Health).HasMaxLength(20);
            entity.Property(b => b.Notes).HasMaxLength(500);
            entity.HasOne(b => b.CurrentBorrower)
                .WithMany()
                .HasForeignKey(b => b.CurrentBorrowerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<BatteryLoan>(entity =>
        {
            entity.HasIndex(l => l.BatteryId);
            entity.HasIndex(l => new { l.UserId, l.ReturnedAt });
            entity.HasIndex(l => l.BorrowedAt);
            // Restrict：删电池不许抹掉借还历史（追责记录）；有流水的电池只能退役不能删除
            entity.HasOne(l => l.Battery)
                .WithMany()
                .HasForeignKey(l => l.BatteryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(l => l.User)
                .WithMany()
                .HasForeignKey(l => l.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(l => l.ReturnedBy)
                .WithMany()
                .HasForeignKey(l => l.ReturnedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ── 设备内用户会话（设备登录后借还，不复用用户 JWT）──
        modelBuilder.Entity<DeviceSession>(entity =>
        {
            entity.Property(s => s.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(s => s.TokenHash).IsUnique();
            entity.HasIndex(s => s.ExpiresAt);
            entity.Property(s => s.CreatedIp).HasMaxLength(64);
            entity.HasOne(s => s.Device)
                .WithMany()
                .HasForeignKey(s => s.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── 内容管理：界面文案覆盖 + 引导内容覆盖 + 每人的引导进度 ──
        modelBuilder.Entity<SiteText>(entity =>
        {
            entity.HasKey(t => t.Key);
            entity.Property(t => t.Key).HasMaxLength(120);
            entity.Property(t => t.Value).IsRequired().HasMaxLength(4000);
            entity.Property(t => t.Group).HasMaxLength(40);
            entity.HasIndex(t => t.Group);
        });

        modelBuilder.Entity<GuideContent>(entity =>
        {
            entity.HasKey(g => g.TourKey);
            entity.Property(g => g.TourKey).HasMaxLength(60);
            entity.Property(g => g.Title).HasMaxLength(200);
            entity.Property(g => g.StepsJson).IsRequired();
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            // 一个角色对一个权限只有一条覆盖；没这条 = 用 PermissionCatalog 的默认值
            entity.HasKey(r => new { r.Role, r.Permission });
            entity.Property(r => r.Role).HasMaxLength(20);
            entity.Property(r => r.Permission).HasMaxLength(80);
        });

        modelBuilder.Entity<UserTourProgress>(entity =>
        {
            // 一个人对一条引导只有一条进度；读写都按 (UserId, TourKey) 命中
            entity.HasIndex(p => new { p.UserId, p.TourKey }).IsUnique();
            entity.Property(p => p.TourKey).IsRequired().HasMaxLength(60);
            entity.Property(p => p.Status).IsRequired().HasMaxLength(20);
            entity.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
