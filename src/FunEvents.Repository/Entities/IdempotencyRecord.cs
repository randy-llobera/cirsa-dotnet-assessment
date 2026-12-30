namespace FunEvents.Repository;

public class IdempotencyRecord
{
    public string Operation { get; set; } = null!;
    public string Key { get; set; } = null!;
    public string RequestFingerprint { get; set; } = null!;
    public long? ReservationId { get; set; }
    public long? PaymentId { get; set; }

    public Reservation? Reservation { get; set; }
    public Payment? Payment { get; set; }
}
