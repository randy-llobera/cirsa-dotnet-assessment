namespace FunEvents.Contracts;

public class TicketResponse
{
    public long TicketId { get; set; }
    public string TicketCode { get; set; } = string.Empty;
}

public class EventAvailabilityResponse
{
    public string EventCode { get; set; } = string.Empty;
    public List<TicketResponse> Tickets { get; set; } = new List<TicketResponse>();
}

public class CreateReservationRequest
{
    public long UserId { get; set; }
    public string EventCode { get; set; } = string.Empty;
    public List<long> TicketIds { get; set; } = new List<long>();
    public string IdempotencyKey { get; set; } = string.Empty;
}

public class CreateReservationResponse
{
    public long ReservationId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public List<TicketResponse> Tickets { get; set; } = new List<TicketResponse>();
}

public class StartPurchaseRequest
{
    public string IdempotencyKey { get; set; } = string.Empty;
}

public class PurchaseStatusResponse
{
    public PurchaseStatus Status { get; set; }
    public long? PaymentId { get; set; }
    public long? OrderId { get; set; }
}

public class CreateOrRetrievePaymentRequest
{
    public long ReservationId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
}

public class PaymentResponse
{
    public long PaymentId { get; set; }
    public long ReservationId { get; set; }
    public PaymentState Status { get; set; }
}

public class PaymentProviderCallbackRequest
{
    public PaymentState Status { get; set; }
}

public class ConfirmedPaymentNotification
{
    public long PaymentId { get; set; }
    public long ReservationId { get; set; }
}

public class ProblemResponse
{
    public string Code { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}

public enum PurchaseStatus
{
    Processing,
    Confirmed,
    Failed
}

public enum PaymentState
{
    Pending,
    Confirmed,
    Failed
}
