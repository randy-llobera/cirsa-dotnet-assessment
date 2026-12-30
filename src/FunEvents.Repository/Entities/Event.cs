namespace FunEvents.Repository;

public class Event
{
    public long Id { get; set; }
    public string EventCode { get; set; } = null!;

    public ICollection<Ticket> Tickets { get; set; } = new List<Ticket>();
}
