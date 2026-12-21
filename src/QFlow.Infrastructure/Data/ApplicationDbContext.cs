using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using QFlow.Core.Entities;
using QFlow.Core.Enums;

namespace QFlow.Infrastructure.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BranchOperatingHours> BranchOperatingHours => Set<BranchOperatingHours>();
    public DbSet<BranchSettings> BranchSettings => Set<BranchSettings>();
    public DbSet<BranchClosure> BranchClosures => Set<BranchClosure>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<BranchService> BranchServices => Set<BranchService>();
    public DbSet<ServiceCounter> ServiceCounters => Set<ServiceCounter>();
    public DbSet<CounterService> CounterServices => Set<CounterService>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<TicketSequence> TicketSequences => Set<TicketSequence>();
    public DbSet<QueueTicket> QueueTickets => Set<QueueTicket>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // Row versions are a SQL Server feature. Other providers (SQLite in tests) rely on transactions and atomic updates.
        var isSqlServer = Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

        b.Entity<ApplicationUser>(e =>
        {
            e.HasOne(u => u.Branch).WithMany(x => x.Staff).HasForeignKey(u => u.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Organisation>(e =>
        {
            e.HasIndex(o => o.OrganisationName).IsUnique();
        });

        b.Entity<Branch>(e =>
        {
            e.HasOne(x => x.Organisation).WithMany(o => o.Branches).HasForeignKey(x => x.OrganisationId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.OrganisationId, x.BranchName }).IsUnique();
        });

        b.Entity<BranchSettings>(e =>
        {
            e.HasKey(s => s.BranchId);
            e.HasOne(s => s.Branch).WithOne(x => x.Settings).HasForeignKey<BranchSettings>(s => s.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BranchOperatingHours>(e =>
        {
            e.HasKey(h => h.OperatingHoursId);
            e.HasOne(h => h.Branch).WithMany(x => x.OperatingHours).HasForeignKey(h => h.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(h => new { h.BranchId, h.DayOfWeek }).IsUnique();
        });

        b.Entity<BranchClosure>(e =>
        {
            e.HasOne(c => c.Branch).WithMany(x => x.Closures).HasForeignKey(c => c.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Service>(e =>
        {
            e.HasIndex(s => s.ServiceName).IsUnique();
        });

        b.Entity<BranchService>(e =>
        {
            e.HasOne(x => x.Branch).WithMany(br => br.BranchServices).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.BranchId, x.ServiceId }).IsUnique();
        });

        b.Entity<ServiceCounter>(e =>
        {
            e.HasKey(c => c.CounterId);
            e.HasOne(c => c.Branch).WithMany(x => x.Counters).HasForeignKey(c => c.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.AssignedAgent).WithMany().HasForeignKey(c => c.AssignedAgentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.BranchId, c.CounterNumber }).IsUnique();
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<CounterService>(e =>
        {
            e.HasOne(x => x.Counter).WithMany(c => c.Services).HasForeignKey(x => x.CounterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CounterId, x.ServiceId }).IsUnique();
        });

        b.Entity<Appointment>(e =>
        {
            e.HasOne(a => a.Customer).WithMany().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Branch).WithMany().HasForeignKey(a => a.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Service).WithMany().HasForeignKey(a => a.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(a => a.BookingReference).IsUnique();
            e.HasIndex(a => new { a.BranchId, a.AppointmentDate, a.ServiceId, a.Status });
            e.HasIndex(a => new { a.CustomerId, a.AppointmentDate });
        });

        b.Entity<TicketSequence>(e =>
        {
            e.HasOne(s => s.Branch).WithMany().HasForeignKey(s => s.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => new { s.BranchId, s.QueueDate, s.Prefix }).IsUnique();
        });

        b.Entity<QueueTicket>(e =>
        {
            e.HasOne(t => t.Appointment).WithOne(a => a.Ticket).HasForeignKey<QueueTicket>(t => t.AppointmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Branch).WithMany().HasForeignKey(t => t.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Service).WithMany().HasForeignKey(t => t.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Counter).WithMany().HasForeignKey(t => t.CounterId).OnDelete(DeleteBehavior.Restrict);
            e.Property(t => t.QueueStatus).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(t => t.AppointmentId).IsUnique();
            e.HasIndex(t => new { t.BranchId, t.QueueDate, t.TicketNumber }).IsUnique();
            e.HasIndex(t => new { t.BranchId, t.QueueDate, t.QueueStatus });
        });

        b.Entity<Notification>(e =>
        {
            e.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(n => n.NotificationType).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasIndex(n => new { n.UserId, n.DedupKey }).IsUnique().HasFilter("[DedupKey] IS NOT NULL");
        });

        b.Entity<ActivityLog>(e =>
        {
            e.HasIndex(l => l.CreatedAt);
        });

        if (isSqlServer)
        {
            b.Entity<Appointment>().Property(a => a.RowVersion).IsRowVersion();
            b.Entity<QueueTicket>().Property(t => t.RowVersion).IsRowVersion();
            b.Entity<ServiceCounter>().Property(c => c.RowVersion).IsRowVersion();
            b.Entity<TicketSequence>().Property(s => s.RowVersion).IsRowVersion();
        }
        else
        {
            b.Entity<Appointment>().Ignore(a => a.RowVersion);
            b.Entity<QueueTicket>().Ignore(t => t.RowVersion);
            b.Entity<ServiceCounter>().Ignore(c => c.RowVersion);
            b.Entity<TicketSequence>().Ignore(s => s.RowVersion);
        }
    }
}
