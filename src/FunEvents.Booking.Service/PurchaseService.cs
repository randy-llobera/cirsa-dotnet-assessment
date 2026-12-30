using System.Security.Cryptography;
using System.Text;
using FunEvents.Contracts;
using FunEvents.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FunEvents.Booking.Service;

internal class PurchaseService
{
    private const string StartPurchaseOperation = "StartPurchase";

    private readonly FunEventsDbContext _dbContext;
    private readonly IHttpClientFactory _httpClientFactory;

    public PurchaseService(
        FunEventsDbContext dbContext,
        IHttpClientFactory httpClientFactory)
    {
        _dbContext = dbContext;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<PurchaseOperationResult> StartAsync(
        long reservationId,
        StartPurchaseRequest request,
        CancellationToken cancellationToken)
    {
        if (reservationId <= 0 || string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status400BadRequest);
        }

        var requestFingerprint = CreateFingerprint(reservationId);
        IdempotencyRecord? idempotencyRecord = null;
        var returnCurrentStatus = false;

        try
        {
            await using (var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken))
            {
                var existingRecord = await FindIdempotencyRecordAsync(request.IdempotencyKey, cancellationToken);
                if (existingRecord != null)
                {
                    if (existingRecord.RequestFingerprint != requestFingerprint
                        || existingRecord.ReservationId != reservationId)
                    {
                        return PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
                    }

                    returnCurrentStatus = true;
                }
                else
                {
                    var reservationExists = await _dbContext.Reservations
                        .AnyAsync(r => r.Id == reservationId, cancellationToken);
                    if (!reservationExists)
                    {
                        return PurchaseOperationResult.Failure(StatusCodes.Status404NotFound);
                    }

                    var reservation = await LockActiveReservationAsync(reservationId, cancellationToken);
                    if (reservation == null)
                    {
                        return PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
                    }

                    var existingPurchase = await _dbContext.IdempotencyRecords
                        .SingleOrDefaultAsync(
                            ir => ir.Operation == StartPurchaseOperation
                                && ir.ReservationId == reservationId,
                            cancellationToken);
                    if (existingPurchase != null)
                    {
                        returnCurrentStatus = true;
                    }
                    else
                    {
                        idempotencyRecord = new IdempotencyRecord
                        {
                            Operation = StartPurchaseOperation,
                            Key = request.IdempotencyKey,
                            RequestFingerprint = requestFingerprint,
                            ReservationId = reservationId
                        };
                        _dbContext.IdempotencyRecords.Add(idempotencyRecord);

                        await _dbContext.SaveChangesAsync(cancellationToken);
                    }
                }

                await transaction.CommitAsync(cancellationToken);
            }

            if (returnCurrentStatus)
            {
                return await GetStatusAsync(reservationId, cancellationToken);
            }

            await StartPaymentAsync(reservationId, request.IdempotencyKey, idempotencyRecord!);

            return PurchaseOperationResult.Processing();
        }
        catch (DbUpdateException)
        {
            _dbContext.ChangeTracker.Clear();

            var existingRecord = await FindIdempotencyRecordAsync(request.IdempotencyKey, cancellationToken);
            if (existingRecord == null)
            {
                throw;
            }

            return existingRecord.RequestFingerprint == requestFingerprint
                && existingRecord.ReservationId == reservationId
                ? await GetStatusAsync(reservationId, cancellationToken)
                : PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
        }
    }

    public async Task<PurchaseOperationResult> GetStatusAsync(
        long reservationId,
        CancellationToken cancellationToken)
    {
        var order = await _dbContext.Orders
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.ReservationId == reservationId, cancellationToken);
        if (order != null)
        {
            return PurchaseOperationResult.Confirmed(order.PaymentId, order.Id);
        }

        var purchase = await _dbContext.IdempotencyRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(
                ir => ir.Operation == StartPurchaseOperation
                    && ir.ReservationId == reservationId,
                cancellationToken);
        if (purchase == null)
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status404NotFound);
        }

        if (purchase.PaymentId == null)
        {
            return PurchaseOperationResult.Processing();
        }

        var payment = await GetPaymentAsync(purchase.PaymentId.Value, cancellationToken);
        if (payment?.Status == PaymentState.Failed)
        {
            return PurchaseOperationResult.Failed(payment.PaymentId);
        }

        return PurchaseOperationResult.Processing(purchase.PaymentId);
    }

    public async Task<PurchaseOperationResult> CompleteConfirmedPaymentAsync(
        ConfirmedPaymentNotification notification,
        CancellationToken cancellationToken)
    {
        if (notification.PaymentId <= 0 || notification.ReservationId <= 0)
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status400BadRequest);
        }

        var payment = await GetPaymentAsync(notification.PaymentId, cancellationToken);
        if (payment == null
            || payment.ReservationId != notification.ReservationId
            || payment.Status != PaymentState.Confirmed)
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var reservationExists = await _dbContext.Reservations
            .AnyAsync(r => r.Id == notification.ReservationId, cancellationToken);
        if (!reservationExists)
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status404NotFound);
        }

        var reservation = await LockActiveReservationAsync(notification.ReservationId, cancellationToken);
        if (reservation == null)
        {
            var completedOrder = await _dbContext.Orders
                .SingleOrDefaultAsync(o => o.ReservationId == notification.ReservationId, cancellationToken);

            if (completedOrder?.PaymentId == notification.PaymentId)
            {
                return PurchaseOperationResult.Confirmed(completedOrder.PaymentId, completedOrder.Id);
            }

            return PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
        }

        var tickets = await LockReservationTicketsAsync(notification.ReservationId, cancellationToken);
        if (tickets.Count == 0 || tickets.Any(t => t.Status != TicketStatus.Available))
        {
            return PurchaseOperationResult.Failure(StatusCodes.Status409Conflict);
        }

        foreach (var ticket in tickets)
        {
            ticket.Status = TicketStatus.Sold;
        }

        reservation.Status = ReservationStatus.Completed;

        var order = new Order
        {
            ReservationId = reservation.Id,
            PaymentId = notification.PaymentId,
            UserId = reservation.UserId,
            CompletedAtUtc = DateTime.UtcNow
        };
        _dbContext.Orders.Add(order);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return PurchaseOperationResult.Confirmed(order.PaymentId, order.Id);
    }

    private async Task StartPaymentAsync(
        long reservationId,
        string idempotencyKey,
        IdempotencyRecord idempotencyRecord)
    {
        var request = new CreateOrRetrievePaymentRequest
        {
            ReservationId = reservationId,
            IdempotencyKey = idempotencyKey
        };
        var client = _httpClientFactory.CreateClient("Payment");

        try
        {
            using var response = await client.PostAsJsonAsync(
                "/v1/payments",
                request,
                CancellationToken.None);
            if (!response.IsSuccessStatusCode)
            {
                return;
            }

            var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>(CancellationToken.None);
            if (payment == null || payment.ReservationId != reservationId)
            {
                return;
            }

            idempotencyRecord.PaymentId = payment.PaymentId;
            await _dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (HttpRequestException)
        {
        }
    }

    private async Task<PaymentResponse?> GetPaymentAsync(
        long paymentId,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient("Payment");

        try
        {
            using var response = await client.GetAsync($"/v1/payments/{paymentId}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<PaymentResponse>(cancellationToken);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private async Task<Reservation?> LockActiveReservationAsync(
        long reservationId,
        CancellationToken cancellationToken)
    {
        var reservationIdParameter = new NpgsqlParameter<long>("reservationId", reservationId);
        var activeStatusParameter = new NpgsqlParameter<int>("activeStatus", (int)ReservationStatus.Active);

        return await _dbContext.Reservations
            .FromSqlRaw(
                """
                SELECT *
                FROM "Reservations"
                WHERE "Id" = @reservationId
                    AND "Status" = @activeStatus
                    AND "ExpiresAtUtc" > CURRENT_TIMESTAMP
                FOR UPDATE
                """,
                reservationIdParameter,
                activeStatusParameter)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<List<Ticket>> LockReservationTicketsAsync(
        long reservationId,
        CancellationToken cancellationToken)
    {
        var reservationIdParameter = new NpgsqlParameter<long>("reservationId", reservationId);

        return await _dbContext.Tickets
            .FromSqlRaw(
                """
                SELECT "Tickets".*
                FROM "Tickets"
                INNER JOIN "ReservationTickets"
                    ON "ReservationTickets"."TicketId" = "Tickets"."Id"
                WHERE "ReservationTickets"."ReservationId" = @reservationId
                ORDER BY "Tickets"."Id"
                FOR UPDATE
                """,
                reservationIdParameter)
            .ToListAsync(cancellationToken);
    }

    private async Task<IdempotencyRecord?> FindIdempotencyRecordAsync(
        string key,
        CancellationToken cancellationToken)
    {
        return await _dbContext.IdempotencyRecords
            .SingleOrDefaultAsync(
                ir => ir.Operation == StartPurchaseOperation
                    && ir.Key == key,
                cancellationToken);
    }

    private static string CreateFingerprint(long reservationId)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reservationId.ToString())));
    }
}

internal class PurchaseOperationResult
{
    private PurchaseOperationResult(PurchaseStatusResponse? response, int statusCode)
    {
        Response = response;
        StatusCode = statusCode;
    }

    public PurchaseStatusResponse? Response { get; }
    public int StatusCode { get; }

    public static PurchaseOperationResult Failure(int statusCode)
    {
        return new PurchaseOperationResult(null, statusCode);
    }

    public static PurchaseOperationResult Processing(long? paymentId = null)
    {
        return new PurchaseOperationResult(
            new PurchaseStatusResponse
            {
                Status = PurchaseStatus.Processing,
                PaymentId = paymentId
            },
            StatusCodes.Status200OK);
    }

    public static PurchaseOperationResult Confirmed(long paymentId, long orderId)
    {
        return new PurchaseOperationResult(
            new PurchaseStatusResponse
            {
                Status = PurchaseStatus.Confirmed,
                PaymentId = paymentId,
                OrderId = orderId
            },
            StatusCodes.Status200OK);
    }

    public static PurchaseOperationResult Failed(long paymentId)
    {
        return new PurchaseOperationResult(
            new PurchaseStatusResponse
            {
                Status = PurchaseStatus.Failed,
                PaymentId = paymentId
            },
            StatusCodes.Status200OK);
    }
}
