using DormHub.Application.Abstractions;
using DormHub.Domain;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Infrastructure.Persistence;

public class AppDbContext : DbContext, IAppDbContext
{
    private readonly IClock? _clock;
    private readonly IQrTokenService? _qr;
    private readonly IVacantRoomCache? _vacantRoomCache;

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        IClock? clock = null,
        IQrTokenService? qr = null,
        IVacantRoomCache? vacantRoomCache = null) : base(options)
    {
        _clock = clock;
        _qr = qr;
        _vacantRoomCache = vacantRoomCache;
    }

    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<DormApplication> Applications => Set<DormApplication>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractHistory> ContractHistories => Set<ContractHistory>();
    public DbSet<ContractTemplate> ContractTemplates => Set<ContractTemplate>();
    public DbSet<ContractFile> ContractFiles => Set<ContractFile>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<UtilityReading> UtilityReadings => Set<UtilityReading>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<GateAccessCode> GateAccessCodes => Set<GateAccessCode>();
    public DbSet<GateAccessLog> GateLogs => Set<GateAccessLog>();

    public void SetContractRoom(Contract contract, Guid targetRoomId) =>
        Entry(contract).Property(c => c.RoomId).CurrentValue = targetRoomId;

    public override async Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        var shouldInvalidateVacantCache = await RoomAndGateSyncHook.BeforeSaveAsync(
            this, _clock, _qr, cancellationToken);

        var saved = await base.SaveChangesAsync(cancellationToken);

        if (shouldInvalidateVacantCache && _vacantRoomCache is not null)
            await _vacantRoomCache.InvalidateAsync(cancellationToken);

        return saved;
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Building>(e =>
        {
            e.ToTable("buildings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Address).HasMaxLength(250);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Rooms)
                .WithOne(r => r.Building)
                .HasForeignKey(r => r.BuildingId);
        });

        b.Entity<Room>(e =>
        {
            e.ToTable("rooms");
            e.HasKey(x => x.Id);
            e.Property(x => x.Number).HasMaxLength(20).IsRequired();
            e.Property(x => x.MonthlyPrice).HasPrecision(18, 0);
            e.Property(x => x.LastElectricReading).HasPrecision(18, 2).IsConcurrencyToken();
            e.Property(x => x.LastWaterReading).HasPrecision(18, 2).IsConcurrencyToken();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.BuildingId, x.Number }).IsUnique();
        });

        b.Entity<Student>(e =>
        {
            e.ToTable("students");
            e.HasKey(x => x.Id);
            e.Property(x => x.StudentCode).HasMaxLength(30).IsRequired();
            e.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasIndex(x => x.StudentCode).IsUnique();
        });

        b.Entity<DormApplication>(e =>
        {
            e.ToTable("dorm_applications");
            e.HasKey(x => x.Id);
            e.Property(x => x.PreferredRoomType)
                .HasMaxLength(DormApplication.MaxRoomTypeLength);
            e.Property(x => x.Note)
                .HasMaxLength(DormApplication.MaxNoteLength);
            e.Property(x => x.RejectReason)
                .HasMaxLength(DormApplication.MaxRejectReasonLength);

            // Concurrency token: prevents two people from processing
            // the same pending application simultaneously.
            e.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsConcurrencyToken();

            e.HasOne(x => x.Student)
                .WithMany()
                .HasForeignKey(x => x.StudentId)
                .OnDelete(DeleteBehavior.Restrict);

            // At most one pending application per student.
            e.HasIndex(x => x.StudentId)
                .IsUnique()
                .HasFilter("\"Status\" = 'Pending'");
        });

        b.Entity<Contract>(e =>
        {
            e.ToTable("contracts");
            e.HasKey(x => x.Id);
            e.Property(x => x.ContractNumber).HasMaxLength(20);
            e.HasIndex(x => x.ContractNumber).IsUnique();
            e.Property(x => x.MonthlyPrice).HasPrecision(18, 0);

            e.Property(x => x.TerminationReason)
                .HasMaxLength(Contract.MaxTerminationReasonLength);

            e.Property(x => x.RejectionReason)
                .HasMaxLength(Contract.MaxTerminationReasonLength);

            // Concurrency token: prevents conflicting contract state transitions.
            e.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(40)
                .IsConcurrencyToken();

            e.HasOne(x => x.Student)
                .WithMany()
                .HasForeignKey(x => x.StudentId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.Room)
                .WithMany()
                .HasForeignKey(x => x.RoomId)
                .OnDelete(DeleteBehavior.Restrict);

            // At most one active or pending contract per student.
            e.HasIndex(x => x.StudentId)
                .IsUnique()
                .HasFilter(
                    "\"Status\" IN ('Active', 'PendingStaffConfirmation', 'PendingStudentConfirmation')");

            e.HasIndex(x => x.RoomId);
        });

        b.Entity<ContractHistory>(e =>
        {
            e.ToTable("contract_histories");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note)
                .HasMaxLength(Contract.MaxTerminationReasonLength);

            e.HasOne(x => x.Contract)
                .WithMany()
                .HasForeignKey(x => x.ContractId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ContractTemplate>(e =>
        {
            e.ToTable("contract_templates");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(ContractTemplate.MaxTitleLength).IsRequired();
            e.Property(x => x.PartyAName).HasMaxLength(ContractTemplate.MaxPartyNameLength).IsRequired();
            e.Property(x => x.PaymentTerms).HasMaxLength(ContractTemplate.MaxClauseLength).IsRequired();
            e.Property(x => x.RenewalAndTerminationTerms).HasMaxLength(ContractTemplate.MaxClauseLength).IsRequired();
            e.Property(x => x.GateAccessTerms).HasMaxLength(ContractTemplate.MaxClauseLength).IsRequired();
            e.Property(x => x.AdditionalTerms).HasMaxLength(ContractTemplate.MaxClauseLength);
            e.HasIndex(x => x.Version).IsUnique();
        });

        b.Entity<ContractFile>(e =>
        {
            e.ToTable("contract_files");
            e.HasKey(x => x.Id);
            e.Property(x => x.FileName).HasMaxLength(ContractFile.MaxFileNameLength).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            e.Property(x => x.Content).IsRequired();

            e.HasOne(x => x.Contract)
                .WithMany()
                .HasForeignKey(x => x.ContractId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => x.ContractId).IsUnique();
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoices");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ElectricKwh).HasPrecision(18, 2);
            e.Property(x => x.WaterM3).HasPrecision(18, 2);
            e.Property(x => x.ElectricAmount).HasPrecision(18, 0);
            e.Property(x => x.WaterAmount).HasPrecision(18, 0);
            e.Property(x => x.RoomFee).HasPrecision(18, 0);
            e.Property(x => x.TotalAmount).HasPrecision(18, 0);

            e.HasOne(x => x.Contract)
                .WithMany()
                .HasForeignKey(x => x.ContractId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => new { x.ContractId, x.Month, x.Year }).IsUnique();
        });

        b.Entity<UtilityReading>(e =>
        {
            e.ToTable("utility_readings");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.ElectricUsage);
            e.Ignore(x => x.WaterUsage);
            e.Property(x => x.PreviousElectric).HasPrecision(18, 2);
            e.Property(x => x.PreviousWater).HasPrecision(18, 2);
            e.Property(x => x.ElectricReading).HasPrecision(18, 2);
            e.Property(x => x.WaterReading).HasPrecision(18, 2);

            e.HasOne(x => x.Room)
                .WithMany()
                .HasForeignKey(x => x.RoomId)
                .OnDelete(DeleteBehavior.Restrict);

            // One reading per room per month.
            e.HasIndex(x => new { x.RoomId, x.Month, x.Year }).IsUnique();
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(50).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(100).IsRequired();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Username).IsUnique();
        });

        b.Entity<GateAccessCode>(e =>
        {
            e.ToTable("gate_access_codes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Token).HasMaxLength(500).IsRequired();

            e.HasOne(x => x.Contract)
                .WithMany()
                .HasForeignKey(x => x.ContractId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => x.ContractId).IsUnique();
        });

        b.Entity<GateAccessLog>(e =>
        {
            e.ToTable("gate_access_logs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => x.ScannedAtUtc);
        });
    }
}
