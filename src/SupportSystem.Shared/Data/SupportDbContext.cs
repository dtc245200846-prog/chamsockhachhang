using Microsoft.EntityFrameworkCore;
using SupportSystem.Shared.Domain;

namespace SupportSystem.Shared.Data;

public class SupportDbContext(DbContextOptions<SupportDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketHistory> TicketHistories => Set<TicketHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Ticket>(entity =>
        {
            entity.ToTable("tickets");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.UserId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SenderName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(250).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(x => x.AssignedTo).HasMaxLength(200);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();

            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.CreatedAt);

            entity.HasMany(x => x.Histories)
                .WithOne(h => h.Ticket)
                .HasForeignKey(h => h.TicketId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TicketHistory>(entity =>
        {
            entity.ToTable("ticket_histories");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.PreviousStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.NewStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(x => x.PreviousAssignee).HasMaxLength(200);
            entity.Property(x => x.NewAssignee).HasMaxLength(200);
            entity.Property(x => x.ChangedBy).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();

            entity.HasIndex(x => x.TicketId);
            entity.HasIndex(x => x.ChangedAt);
        });
    }
}
