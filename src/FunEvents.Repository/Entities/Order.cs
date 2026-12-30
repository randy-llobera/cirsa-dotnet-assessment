namespace FunEvents.Repository;

public class Order
{
    public long Id { get; set; }
    public long ReservationId { get; set; }
    public long PaymentId { get; set; }
    public long UserId { get; set; }
    public DateTime CompletedAtUtc { get; set; }

    public Reservation Reservation { get; set; } = null!;
    public Payment Payment { get; set; } = null!;
    public User User { get; set; } = null!;
}
