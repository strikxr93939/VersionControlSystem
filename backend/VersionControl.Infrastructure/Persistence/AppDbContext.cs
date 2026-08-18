using Microsoft.EntityFrameworkCore;
using VersionControl.Domain.Entities;

namespace VersionControl.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Computer>          Computers         => Set<Computer>();
    public DbSet<ProgramEntity>     Programs          => Set<ProgramEntity>();
    public DbSet<InstalledVersion>  Versions          => Set<InstalledVersion>();
    public DbSet<Policy>            Policies          => Set<Policy>();
    public DbSet<Violation>         Violations        => Set<Violation>();
    public DbSet<AgentTask>         AgentTasks        => Set<AgentTask>();
    public DbSet<PolicyDeletionLog> PolicyDeletionLogs => Set<PolicyDeletionLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Computer>()
            .HasIndex(x => x.Name)
            .IsUnique();

        builder.Entity<Computer>()
            .HasIndex(x => x.LastSeen);

        builder.Entity<ProgramEntity>()
            .HasIndex(x => x.Name);

        builder.Entity<Violation>()
            .HasIndex(x => x.Timestamp);

        builder.Entity<AgentTask>()
            .HasIndex(x => new { x.ComputerName, x.Status });

        builder.Entity<PolicyDeletionLog>()
            .HasIndex(x => x.DeletedAt);
    }
}
