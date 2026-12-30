namespace FunEvents.Repository;

public class Payment
{
    public long Id { get; set; }
    public long ReservationId { get; set; }
    public PaymentStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Reservation Reservation { get; set; } = null!;
    public Order? Order { get; set; }
}

public enum PaymentStatus
{
    Pending,
    Confirmed,
    Failed
}
