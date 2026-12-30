using ConsoleTester;
using FunEvents.Contracts;
using Microsoft.Extensions.Configuration;

var environmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Production";

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddJsonFile($"appsettings.{environmentName}.json", optional: true)
    .Build();

var bookingBaseUrl = configuration["Services:Booking:BaseUrl"];
if (string.IsNullOrWhiteSpace(bookingBaseUrl))
{
    throw new InvalidOperationException(
        "Set Services:Booking:BaseUrl in configuration before starting the Console Tester.");
}

using var httpClient = new HttpClient { BaseAddress = new Uri(bookingBaseUrl) };
var bookingClient = new BookingClient(httpClient);

Console.WriteLine("=====================================");
Console.WriteLine("FunEvents Booking - Console Tester");
Console.WriteLine("=====================================");
Console.WriteLine();
Console.WriteLine("This console demonstrates a complete ticket-purchase journey.");
Console.WriteLine("Enter a known Event Code and User ID, select available Ticket Codes,");
Console.WriteLine("then the console creates a 10-minute reservation and completes a simulated payment.");
Console.WriteLine();
Console.WriteLine("Demo data for a fresh database:");
Console.WriteLine("  Event Code: MUSIC-FEST");
Console.WriteLine("  User ID:    001");
Console.WriteLine();
Console.WriteLine("Ticket availability is retrieved live and can change after previous demo runs.");
Console.WriteLine();

Console.Write("Event code: ");
var eventCode = Console.ReadLine();

Console.Write("User ID: ");
var userId = Console.ReadLine();

Console.WriteLine();
Console.WriteLine("Retrieving available Tickets...");

var availability = BookingProcessor.GetAvailability(bookingClient, eventCode);
if (availability == null)
{
    Console.WriteLine("Booking Service could not retrieve available Tickets.");
    return;
}

if (availability.Tickets.Count == 0)
{
    Console.WriteLine("No Tickets are available for this Event.");
    return;
}

Console.WriteLine();
Console.WriteLine($"Available Tickets for {availability.EventCode}:");

for (int i = 0; i < availability.Tickets.Count; i++)
{
    Console.WriteLine($"{i + 1}: {availability.Tickets[i].TicketCode}");
}
Console.WriteLine();
Console.WriteLine("Enter the Ticket codes you would like to purchase, separated by commas (example: MF-01, MF-02)");
Console.WriteLine();
Console.Write("Ticket code(s): ");
var ticketCodes = Console.ReadLine();

var reservation = BookingProcessor.CreateReservation(bookingClient, availability, userId, ticketCodes);
if (reservation == null)
{
    Console.WriteLine("Booking Service could not create the Reservation.");
    return;
}

Console.WriteLine();
Console.WriteLine($"Reservation {reservation.ReservationId} created. Expires at {reservation.ExpiresAtUtc:u}.");

var purchase = BookingProcessor.StartPurchase(bookingClient, reservation.ReservationId);
if (purchase == null)
{
    Console.WriteLine("Booking Service could not start the purchase.");
    return;
}

while (purchase.Status == PurchaseStatus.Processing)
{
    Console.WriteLine("Purchase is processing...");
    Thread.Sleep(TimeSpan.FromMilliseconds(250));

    purchase = BookingProcessor.GetPurchaseStatus(bookingClient, reservation.ReservationId);
    if (purchase == null)
    {
        Console.WriteLine("Booking Service could not retrieve the purchase status.");
        return;
    }
}

if (purchase.Status == PurchaseStatus.Confirmed && purchase.OrderId != null)
{
    Console.WriteLine($"Purchase confirmed. Order ID: {purchase.OrderId}.");
    return;
}

if (purchase.Status == PurchaseStatus.Failed)
{
    Console.WriteLine("Purchase failed. No Order was created.");
}

static class BookingProcessor
{
    public static EventAvailabilityResponse? GetAvailability(BookingClient bookingClient, string? eventCode)
    {
        if (string.IsNullOrWhiteSpace(eventCode))
        {
            return null;
        }

        return bookingClient.GetAvailability(eventCode.Trim());
    }

    public static CreateReservationResponse? CreateReservation(
        BookingClient bookingClient,
        EventAvailabilityResponse availability,
        string? userId,
        string? ticketCodes)
    {
        if (!long.TryParse(userId?.Trim(), out var parsedUserId) || parsedUserId <= 0)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(ticketCodes))
        {
            return null;
        }

        var selectedTicketCodes = ticketCodes.Split(',').Select(ticketCode => ticketCode.Trim()).ToList();

        if (selectedTicketCodes.Count == 0
            || selectedTicketCodes.Any(string.IsNullOrWhiteSpace)
            || selectedTicketCodes.Distinct().Count() != selectedTicketCodes.Count)
        {
            return null;
        }

        var parsedTicketIds = new List<long>();

        foreach (var ticketCode in selectedTicketCodes)
        {
            var ticket = availability.Tickets.FirstOrDefault(t => t.TicketCode == ticketCode);

            if (ticket == null)
            {
                return null;
            }

            parsedTicketIds.Add(ticket.TicketId);
        }

        return bookingClient.CreateReservation(parsedUserId, availability.EventCode, parsedTicketIds);
    }

    public static PurchaseStatusResponse? StartPurchase(BookingClient bookingClient, long reservationId)
    {
        return bookingClient.StartPurchase(reservationId);
    }

    public static PurchaseStatusResponse? GetPurchaseStatus(BookingClient bookingClient, long reservationId)
    {
        return bookingClient.GetPurchaseStatus(reservationId);
    }
}
