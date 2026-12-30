using System.Security.Cryptography;
using System.Text;
using FunEvents.Contracts;
using FunEvents.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FunEvents.Booking.Service;

internal class ReservationService
{
    private const string CreateReservationOperation = "CreateReservation";

    private readonly FunEventsDbContext _dbContext;
    private readonly int _reservationLifetimeMinutes;

    public ReservationService(
        FunEventsDbContext dbContext,
        int reservationLifetimeMinutes)
    {
        _dbContext = dbContext;
        _reservationLifetimeMinutes = reservationLifetimeMinutes;
    }

    public async Task<EventAvailabilityResponse?> GetAvailabilityAsync(
        string eventCode,
        CancellationToken cancellationToken)
    {
        var eventEntity = await _dbContext.Events
            .SingleOrDefaultAsync(e => e.EventCode == eventCode, cancellationToken);

        if (eventEntity == null)
        {
            return null;
        }

        var tickets = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t =>
                t.EventId == eventEntity.Id
                && t.Status == TicketStatus.Available
                && !t.ReservationTickets.Any(rt =>
                    rt.Reservation.Status == ReservationStatus.Active
                    && rt.Reservation.ExpiresAtUtc > DateTime.UtcNow))
            .OrderBy(t => t.Id)
            .Select(t => new TicketResponse
            {
                TicketId = t.Id,
                TicketCode = t.TicketCode
            })
            .ToListAsync(cancellationToken);

        return new EventAvailabilityResponse
        {
            EventCode = eventEntity.EventCode,
            Tickets = tickets
        };
    }

    public async Task<CreateReservationResult> CreateAsync(
        CreateReservationRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsValid(request))
        {
            return CreateReservationResult.Failure(StatusCodes.Status400BadRequest);
        }

        var ticketIds = request.TicketIds.OrderBy(ticketId => ticketId).ToArray();
        var requestFingerprint = CreateFingerprint(request.UserId, request.EventCode, ticketIds);

        IdempotencyRecord? existingRecord;

        try
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            existingRecord = await FindIdempotencyRecordAsync(request.IdempotencyKey, cancellationToken);
            if (existingRecord != null)
            {
                return await ResolveExistingRequestAsync(existingRecord, requestFingerprint, cancellationToken);
            }

            var userExists = await _dbContext.Users
                .AnyAsync(u => u.Id == request.UserId, cancellationToken);
            if (!userExists)
            {
                return CreateReservationResult.Failure(StatusCodes.Status404NotFound);
            }

            var eventEntity = await _dbContext.Events
                .SingleOrDefaultAsync(e => e.EventCode == request.EventCode, cancellationToken);
            if (eventEntity == null)
            {
                return CreateReservationResult.Failure(StatusCodes.Status404NotFound);
            }

            var lockedTickets = await LockTicketsAsync(ticketIds, cancellationToken);
            var unavailable = lockedTickets.Count != ticketIds.Length
                || lockedTickets.Any(t => t.EventId != eventEntity.Id || t.Status != TicketStatus.Available)
                || await HasActiveClaimAsync(ticketIds, cancellationToken);

            if (unavailable)
            {
                _dbContext.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    Operation = CreateReservationOperation,
                    Key = request.IdempotencyKey,
                    RequestFingerprint = requestFingerprint
                });

                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return CreateReservationResult.Failure(StatusCodes.Status409Conflict);
            }

            var reservation = new Reservation
            {
                UserId = request.UserId,
                Status = ReservationStatus.Active,
                CreatedAtUtc = DateTime.UtcNow,
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(_reservationLifetimeMinutes),
                ReservationTickets = lockedTickets
                    .Select(t => new ReservationTicket { TicketId = t.Id })
                    .ToList()
            };

            _dbContext.Reservations.Add(reservation);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _dbContext.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Operation = CreateReservationOperation,
                Key = request.IdempotencyKey,
                RequestFingerprint = requestFingerprint,
                ReservationId = reservation.Id
            });

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return CreateReservationResult.Created(reservation, lockedTickets);
        }
        catch (DbUpdateException)
        {
            _dbContext.ChangeTracker.Clear();
            existingRecord = await FindIdempotencyRecordAsync(request.IdempotencyKey, cancellationToken);
            if (existingRecord == null)
            {
                throw;
            }

            return await ResolveExistingRequestAsync(existingRecord, requestFingerprint, cancellationToken);
        }
    }

    private async Task<List<Ticket>> LockTicketsAsync(long[] ticketIds, CancellationToken cancellationToken)
    {
        var ticketIdsParameter = new NpgsqlParameter<long[]>("ticketIds", ticketIds);

        return await _dbContext.Tickets
            .FromSqlRaw(
                """
                SELECT *
                FROM "Tickets"
                WHERE "Id" = ANY (@ticketIds)
                ORDER BY "Id"
                FOR UPDATE
                """,
                ticketIdsParameter)
            .ToListAsync(cancellationToken);
    }

    private async Task<bool> HasActiveClaimAsync(long[] ticketIds, CancellationToken cancellationToken)
    {
        return await _dbContext.ReservationTickets
            .AnyAsync(
                rt =>
                    ticketIds.Contains(rt.TicketId)
                    && rt.Reservation.Status == ReservationStatus.Active
                    && rt.Reservation.ExpiresAtUtc > DateTime.UtcNow,
                cancellationToken);
    }

    private async Task<IdempotencyRecord?> FindIdempotencyRecordAsync(string key, CancellationToken cancellationToken)
    {
        return await _dbContext.IdempotencyRecords
            .SingleOrDefaultAsync(
                ir => ir.Operation == CreateReservationOperation
                    && ir.Key == key,
                cancellationToken);
    }

    private async Task<CreateReservationResult> ResolveExistingRequestAsync(
        IdempotencyRecord record,
        string requestFingerprint,
        CancellationToken cancellationToken)
    {
        if (record.RequestFingerprint != requestFingerprint || record.ReservationId == null)
        {
            return CreateReservationResult.Failure(StatusCodes.Status409Conflict);
        }

        var reservation = await _dbContext.Reservations
            .Include(r => r.ReservationTickets)
            .ThenInclude(rt => rt.Ticket)
            .SingleAsync(r => r.Id == record.ReservationId, cancellationToken);

        return CreateReservationResult.Created(
            reservation,
            reservation.ReservationTickets.Select(rt => rt.Ticket).OrderBy(t => t.Id));
    }

    private static bool IsValid(CreateReservationRequest request)
    {
        return !string.IsNullOrWhiteSpace(request.EventCode)
            && !string.IsNullOrWhiteSpace(request.IdempotencyKey)
            && request.TicketIds.Count > 0
            && request.TicketIds.Distinct().Count() == request.TicketIds.Count;
    }

    private static string CreateFingerprint(long userId, string eventCode, IEnumerable<long> ticketIds)
    {
        var value = $"{userId}|{eventCode}|{string.Join(',', ticketIds)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}

internal class CreateReservationResult
{
    public CreateReservationResult(
        CreateReservationResponse? response,
        int statusCode)
    {
        Response = response;
        StatusCode = statusCode;
    }

    public CreateReservationResponse? Response { get; }
    public int StatusCode { get; }

    public static CreateReservationResult Failure(int statusCode)
    {
        return new CreateReservationResult(null, statusCode);
    }

    public static CreateReservationResult Created(Reservation reservation, IEnumerable<Ticket> tickets)
    {
        var response = new CreateReservationResponse
        {
            ReservationId = reservation.Id,
            ExpiresAtUtc = reservation.ExpiresAtUtc,
            Tickets = tickets.Select(t => new TicketResponse
            {
                TicketId = t.Id,
                TicketCode = t.TicketCode
            }).ToList()
        };

        return new CreateReservationResult(response, StatusCodes.Status201Created);
    }
}
