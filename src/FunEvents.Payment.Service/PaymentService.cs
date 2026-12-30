using System.Security.Cryptography;
using System.Text;
using FunEvents.Contracts;
using FunEvents.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaymentEntity = FunEvents.Repository.Payment;

namespace FunEvents.Payment.Service;

internal class PaymentService
{
    private const string CreatePaymentOperation = "CreatePayment";

    private readonly FunEventsDbContext _dbContext;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly DemoPaymentProvider _demoPaymentProvider;

    public PaymentService(
        FunEventsDbContext dbContext,
        IHttpClientFactory httpClientFactory,
        DemoPaymentProvider demoPaymentProvider)
    {
        _dbContext = dbContext;
        _httpClientFactory = httpClientFactory;
        _demoPaymentProvider = demoPaymentProvider;
    }

    public async Task<PaymentOperationResult> CreateOrRetrieveAsync(
        CreateOrRetrievePaymentRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ReservationId <= 0 || string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return PaymentOperationResult.Failure(StatusCodes.Status400BadRequest);
        }

        var requestFingerprint = CreateFingerprint(request.ReservationId);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var claimedIdempotencyKey = await TryClaimIdempotencyKeyAsync(
            request.IdempotencyKey,
            requestFingerprint,
            cancellationToken);
        var idempotencyRecord = await FindIdempotencyRecordAsync(request.IdempotencyKey, cancellationToken);

        if (!claimedIdempotencyKey)
        {
            return await ResolveExistingRequestAsync(idempotencyRecord!, requestFingerprint, cancellationToken);
        }

        var reservationExists = await _dbContext.Reservations
            .AnyAsync(r => r.Id == request.ReservationId, cancellationToken);
        if (!reservationExists)
        {
            return PaymentOperationResult.Failure(StatusCodes.Status404NotFound);
        }

        var payment = new PaymentEntity
        {
            ReservationId = request.ReservationId,
            Status = PaymentStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow
        };

        _dbContext.Payments.Add(payment);
        await _dbContext.SaveChangesAsync(cancellationToken);

        idempotencyRecord!.PaymentId = payment.Id;
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        _demoPaymentProvider.QueueConfirmation(payment.Id);

        return PaymentOperationResult.Created(payment);
    }

    public async Task<PaymentOperationResult> ProcessProviderCallbackAsync(
        long paymentId,
        PaymentProviderCallbackRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Status != PaymentState.Confirmed && request.Status != PaymentState.Failed)
        {
            return PaymentOperationResult.Failure(StatusCodes.Status400BadRequest);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        var paymentIdParameter = new NpgsqlParameter<long>("paymentId", paymentId);
        var payment = await _dbContext.Payments
            .FromSqlRaw(
                """
                SELECT *
                FROM "Payments"
                WHERE "Id" = @paymentId
                FOR UPDATE
                """,
                paymentIdParameter)
            .SingleOrDefaultAsync(cancellationToken);

        if (payment == null)
        {
            return PaymentOperationResult.Failure(StatusCodes.Status404NotFound);
        }

        if (payment.Status != PaymentStatus.Pending)
        {
            return (int)payment.Status == (int)request.Status
                ? PaymentOperationResult.Completed(payment)
                : PaymentOperationResult.Failure(StatusCodes.Status409Conflict);
        }

        payment.Status = (PaymentStatus)request.Status;

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (payment.Status == PaymentStatus.Confirmed)
        {
            await NotifyBookingAsync(payment, cancellationToken);
        }

        return PaymentOperationResult.Completed(payment);
    }

    public async Task<PaymentOperationResult> GetAsync(
        long paymentId,
        CancellationToken cancellationToken)
    {
        var payment = await _dbContext.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);

        return payment != null
            ? PaymentOperationResult.Existing(payment)
            : PaymentOperationResult.Failure(StatusCodes.Status404NotFound);
    }

    private async Task NotifyBookingAsync(PaymentEntity payment, CancellationToken cancellationToken)
    {
        var notification = new ConfirmedPaymentNotification
        {
            PaymentId = payment.Id,
            ReservationId = payment.ReservationId
        };
        var client = _httpClientFactory.CreateClient("BookingCompletion");

        using var response = await client.PostAsJsonAsync("/v1/payments/confirmed", notification, cancellationToken);
    }

    private async Task<IdempotencyRecord?> FindIdempotencyRecordAsync(string key, CancellationToken cancellationToken)
    {
        return await _dbContext.IdempotencyRecords
            .SingleOrDefaultAsync(
                ir => ir.Operation == CreatePaymentOperation
                    && ir.Key == key,
                cancellationToken);
    }

    private async Task<bool> TryClaimIdempotencyKeyAsync(
        string key,
        string requestFingerprint,
        CancellationToken cancellationToken)
    {
        var operationParameter = new NpgsqlParameter<string>("operation", CreatePaymentOperation);
        var keyParameter = new NpgsqlParameter<string>("key", key);
        var fingerprintParameter = new NpgsqlParameter<string>("requestFingerprint", requestFingerprint);

        var rowsAffected = await _dbContext.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "IdempotencyRecords" ("Operation", "Key", "RequestFingerprint")
            VALUES (@operation, @key, @requestFingerprint)
            ON CONFLICT ("Operation", "Key") DO NOTHING
            """,
            new object[] { operationParameter, keyParameter, fingerprintParameter },
            cancellationToken);

        return rowsAffected == 1;
    }

    private async Task<PaymentOperationResult> ResolveExistingRequestAsync(
        IdempotencyRecord record,
        string requestFingerprint,
        CancellationToken cancellationToken)
    {
        if (record.RequestFingerprint != requestFingerprint || record.PaymentId == null)
        {
            return PaymentOperationResult.Failure(StatusCodes.Status409Conflict);
        }

        var payment = await _dbContext.Payments
            .SingleAsync(p => p.Id == record.PaymentId, cancellationToken);

        return PaymentOperationResult.Existing(payment);
    }

    private static string CreateFingerprint(long reservationId)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reservationId.ToString())));
    }
}

internal class PaymentOperationResult
{
    private PaymentOperationResult(PaymentResponse? response, int statusCode)
    {
        Response = response;
        StatusCode = statusCode;
    }

    public PaymentResponse? Response { get; }
    public int StatusCode { get; }

    public static PaymentOperationResult Failure(int statusCode)
    {
        return new PaymentOperationResult(null, statusCode);
    }

    public static PaymentOperationResult Created(PaymentEntity payment)
    {
        return new PaymentOperationResult(ToResponse(payment), StatusCodes.Status201Created);
    }

    public static PaymentOperationResult Existing(PaymentEntity payment)
    {
        return new PaymentOperationResult(ToResponse(payment), StatusCodes.Status200OK);
    }

    public static PaymentOperationResult Completed(PaymentEntity payment)
    {
        return new PaymentOperationResult(ToResponse(payment), StatusCodes.Status200OK);
    }

    private static PaymentResponse ToResponse(PaymentEntity payment)
    {
        return new PaymentResponse
        {
            PaymentId = payment.Id,
            ReservationId = payment.ReservationId,
            Status = (PaymentState)payment.Status
        };
    }
}
