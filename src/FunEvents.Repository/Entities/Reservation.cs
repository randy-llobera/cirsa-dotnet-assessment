namespace FunEvents.Repository;

public class Reservation
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public ReservationStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }

    public User User { get; set; } = null!;

    public ICollection<ReservationTicket> ReservationTickets { get; set; } = new List<ReservationTicket>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
    public Order? Order { get; set; }
}

public class ReservationTicket
{
    // Composite key of ReservationId and TicketId
    public long ReservationId { get; set; }
    public long TicketId { get; set; }

    public Reservation Reservation { get; set; } = null!;
    public Ticket Ticket { get; set; } = null!;
}

public enum ReservationStatus
{
    Active,
    Completed,
    Cancelled,
    Expired
}
