using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Data;

public class MesDbContext : DbContext
{
    public MesDbContext(DbContextOptions<MesDbContext> options) : base(options)
    {
    }

    public DbSet<WipUnit> WipUnits => Set<WipUnit>();
    public DbSet<UnitId> UnitIds => Set<UnitId>();
    public DbSet<PalletBinding> PalletBindings => Set<PalletBinding>();
    public DbSet<LineCfgEntity> LineCfgs => Set<LineCfgEntity>();
    public DbSet<StationCfgEntity> StationCfgs => Set<StationCfgEntity>();
    public DbSet<OpCfgEntity> OpCfgs => Set<OpCfgEntity>();
    public DbSet<StationOpCfg> StationOpCfgs => Set<StationOpCfg>();
    public DbSet<PartRouteCfg> PartRouteCfgs => Set<PartRouteCfg>();
    public DbSet<PartCodeCfg> PartCodeCfgs => Set<PartCodeCfg>();
    public DbSet<LineRoutingCfg> LineRoutingCfgs => Set<LineRoutingCfg>();
    public DbSet<RoutingStepCfg> RoutingStepCfgs => Set<RoutingStepCfg>();
    public DbSet<LineSegmentCfg> LineSegmentCfgs => Set<LineSegmentCfg>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WipUnit>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.UnitSN).IsRequired();
            e.HasIndex(x => x.UnitSN).IsUnique();
            e.HasMany(x => x.UnitIds)
                .WithOne(u => u.Unit)
                .HasForeignKey(u => u.UnitIdRef)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UnitId>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.IdValue).IsRequired();
            e.HasIndex(x => x.IdValue);
        });

        modelBuilder.Entity<PalletBinding>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PalletNo).IsRequired();
            e.HasIndex(x => new { x.LineNo, x.PalletNo }).IsUnique();
        });

        // ===== 产线 / 工站基础配置（对齐原 ACC acc_line_cfg / acc_line_stn_cfg）=====
        modelBuilder.Entity<LineCfgEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Line).IsUnique();
        });

        modelBuilder.Entity<StationCfgEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.StationNo }).IsUnique();
        });

        // ===== 工艺路由配置（对齐原 ACC acc_* 路由表）=====
        modelBuilder.Entity<OpCfgEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.Op }).IsUnique();
        });

        modelBuilder.Entity<StationOpCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.StationNo }).IsUnique();
        });

        modelBuilder.Entity<PartRouteCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.PartNo }).IsUnique();
        });

        // 机型条码定义：同一产线同一机型下按类型与顺序保存
        modelBuilder.Entity<PartCodeCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.PartNo, x.CodeType });
        });

        modelBuilder.Entity<LineRoutingCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.RouteName, x.Rev }).IsUnique();
        });

        modelBuilder.Entity<RoutingStepCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.RouteName, x.Rev, x.Op }).IsUnique();
        });

        modelBuilder.Entity<LineSegmentCfg>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Line, x.SegmentCode }).IsUnique();
        });
    }
}
