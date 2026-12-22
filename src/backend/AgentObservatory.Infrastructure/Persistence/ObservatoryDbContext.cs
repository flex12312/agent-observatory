using AgentObservatory.Domain;
using AgentObservatory.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AgentObservatory.Infrastructure.Persistence;

public sealed class ObservatoryDbContext(DbContextOptions<ObservatoryDbContext> options)
    : IdentityUserContext<ObservatoryUser, Guid>(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Run> Runs => Set<Run>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("projects");
            entity.HasKey(x => x.Id).HasName("pk_projects");
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        modelBuilder.Entity<Run>(entity =>
        {
            entity.ToTable("runs", table =>
            {
                table.HasCheckConstraint("ck_runs_status",
                    "status IN ('Running', 'Succeeded', 'Failed', 'Cancelled')");
                table.HasCheckConstraint("ck_runs_finished_at",
                    "(status = 'Running' AND finished_at IS NULL) OR " +
                    "(status <> 'Running' AND finished_at IS NOT NULL AND finished_at >= started_at)");
            });
            entity.HasKey(x => new { x.ProjectId, x.Id }).HasName("pk_runs");
            entity.Property(x => x.ProjectId).HasColumnName("project_id").ValueGeneratedNever();
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.StartedAt).HasColumnName("started_at");
            entity.Property(x => x.FinishedAt).HasColumnName("finished_at");
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_runs_projects");
            entity.HasIndex(x => new { x.ProjectId, x.StartedAt, x.Id }).HasDatabaseName("ix_runs_project_started");
        });
    }
}
