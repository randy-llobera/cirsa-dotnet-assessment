using System.Net.Http.Json;
using System.Text.Json;
using FunEvents.Contracts;

namespace ConsoleTester;

class BookingClient
{
    private readonly HttpClient _client;

    public BookingClient(HttpClient client)
    {
        _client = client;
    }

    public EventAvailabilityResponse? GetAvailability(string eventCode)
    {
        try
        {
            using var response = _client.GetAsync(
                $"/v1/events/{Uri.EscapeDataString(eventCode)}/availability").GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return response.Content.ReadFromJsonAsync<EventAvailabilityResponse>()
                .GetAwaiter()
                .GetResult();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public CreateReservationResponse? CreateReservation(long userId, string eventCode, List<long> ticketIds)
    {
        var request = new CreateReservationRequest
        {
            UserId = userId,
            EventCode = eventCode,
            TicketIds = ticketIds,
            IdempotencyKey = Guid.NewGuid().ToString("N")
        };

        try
        {
            using var response = _client.PostAsJsonAsync("/v1/reservations", request)
                .GetAwaiter()
                .GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return response.Content.ReadFromJsonAsync<CreateReservationResponse>()
                .GetAwaiter()
                .GetResult();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public PurchaseStatusResponse? StartPurchase(long reservationId)
    {
        var request = new StartPurchaseRequest
        {
            IdempotencyKey = Guid.NewGuid().ToString("N")
        };

        try
        {
            using var response = _client.PostAsJsonAsync(
                $"/v1/reservations/{reservationId}/purchase",
                request).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return response.Content.ReadFromJsonAsync<PurchaseStatusResponse>()
                .GetAwaiter()
                .GetResult();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public PurchaseStatusResponse? GetPurchaseStatus(long reservationId)
    {
        try
        {
            using var response = _client.GetAsync($"/v1/reservations/{reservationId}/purchase")
                .GetAwaiter()
                .GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return response.Content.ReadFromJsonAsync<PurchaseStatusResponse>()
                .GetAwaiter()
                .GetResult();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
