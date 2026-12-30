namespace FunEvents.Repository;

public class Ticket
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public string TicketCode { get; set; } = null!;
    public TicketStatus Status { get; set; }

    public Event Event { get; set; } = null!;
    public ICollection<ReservationTicket> ReservationTickets { get; set; } = new List<ReservationTicket>();
}

public enum TicketStatus
{
    Available,
    Sold
}
