using Microsoft.EntityFrameworkCore;

namespace FunEvents.Repository;

public class FunEventsDbContext : DbContext
{
    public FunEventsDbContext(DbContextOptions<FunEventsDbContext> options)
        : base(options)
    {
    }

    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationTicket> ReservationTickets => Set<ReservationTicket>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<User> Users => Set<User>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Event>()
            .HasIndex(e => e.EventCode)
            .IsUnique();

        modelBuilder.Entity<Ticket>()
            .HasIndex(t => t.TicketCode)
            .IsUnique();

        modelBuilder.Entity<ReservationTicket>()
            .HasKey(rt => new { rt.ReservationId, rt.TicketId });

        modelBuilder.Entity<IdempotencyRecord>()
            .HasKey(ir => new { ir.Operation, ir.Key });

        modelBuilder.Entity<IdempotencyRecord>()
            .HasOne(ir => ir.Reservation)
            .WithMany()
            .HasForeignKey(ir => ir.ReservationId);

        modelBuilder.Entity<IdempotencyRecord>()
            .HasOne(ir => ir.Payment)
            .WithMany()
            .HasForeignKey(ir => ir.PaymentId);


        modelBuilder.Entity<Order>()
            .HasOne(o => o.Reservation)
            .WithOne(r => r.Order)
            .HasForeignKey<Order>(o => o.ReservationId);

        modelBuilder.Entity<Order>()
            .HasOne(o => o.Payment)
            .WithOne(p => p.Order)
            .HasForeignKey<Order>(o => o.PaymentId);

        modelBuilder.SeedDemoData();
    }
}
