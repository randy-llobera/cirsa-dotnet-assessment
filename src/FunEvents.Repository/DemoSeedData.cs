using Microsoft.EntityFrameworkCore;

namespace FunEvents.Repository;

internal static class DemoSeedData
{
    public static void SeedDemoData(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>()
            .HasData(new User { Id = 001 });

        modelBuilder.Entity<Event>()
            .HasData(new Event
            {
                Id = 1,
                EventCode = "MUSIC-FEST"
            });

        modelBuilder.Entity<Ticket>()
            .HasData(
                new Ticket { Id = 1, EventId = 1, TicketCode = "MF-01", Status = TicketStatus.Available },
                new Ticket { Id = 2, EventId = 1, TicketCode = "MF-02", Status = TicketStatus.Available },
                new Ticket { Id = 3, EventId = 1, TicketCode = "MF-03", Status = TicketStatus.Available },
                new Ticket { Id = 4, EventId = 1, TicketCode = "MF-04", Status = TicketStatus.Available });
    }
}
