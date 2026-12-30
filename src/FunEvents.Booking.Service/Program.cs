using FunEvents.Booking.Service;
using FunEvents.Contracts;
using FunEvents.Repository;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("FunEvents");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Set ConnectionStrings__FunEvents before starting the Booking Service outside Development.");
}

var reservationLifetimeMinutes = builder.Configuration.GetValue<int>(
    "Reservation:LifetimeMinutes");

var paymentBaseUrl = builder.Configuration["Services:Payment:BaseUrl"];

if (string.IsNullOrWhiteSpace(paymentBaseUrl))
{
    throw new InvalidOperationException(
        "Set Services__Payment__BaseUrl before starting the Booking Service.");
}

builder.Services.AddDbContext<FunEventsDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddHttpClient("Payment", client =>
{
    client.BaseAddress = new Uri(paymentBaseUrl);
});
builder.Services.AddScoped(provider => new ReservationService(
    provider.GetRequiredService<FunEventsDbContext>(),
    reservationLifetimeMinutes));
builder.Services.AddScoped<PurchaseService>();

var app = builder.Build();

app.UseHttpsRedirection();

app.MapGet("/v1/events/{eventCode}/availability", async (
    string eventCode,
    ReservationService reservationService,
    CancellationToken cancellationToken) =>
{
    var availability = await reservationService.GetAvailabilityAsync(eventCode, cancellationToken);

    return availability != null
        ? Results.Ok(availability)
        : Results.NotFound();
});

app.MapPost("/v1/reservations", async (
    CreateReservationRequest request,
    ReservationService reservationService,
    CancellationToken cancellationToken) =>
{
    var result = await reservationService.CreateAsync(request, cancellationToken);

    return result.Response != null
        ? Results.Created($"/v1/reservations/{result.Response.ReservationId}", result.Response)
        : Results.StatusCode(result.StatusCode);
});

app.MapPost("/v1/reservations/{reservationId:long}/purchase", async (
    long reservationId,
    StartPurchaseRequest request,
    PurchaseService purchaseService,
    CancellationToken cancellationToken) =>
{
    var result = await purchaseService.StartAsync(reservationId, request, cancellationToken);

    return result.Response != null
        ? Results.Ok(result.Response)
        : Results.StatusCode(result.StatusCode);
});

app.MapGet("/v1/reservations/{reservationId:long}/purchase", async (
    long reservationId,
    PurchaseService purchaseService,
    CancellationToken cancellationToken) =>
{
    var result = await purchaseService.GetStatusAsync(reservationId, cancellationToken);

    return result.Response != null
        ? Results.Ok(result.Response)
        : Results.StatusCode(result.StatusCode);
});

app.MapPost("/v1/payments/confirmed", async (
    ConfirmedPaymentNotification notification,
    PurchaseService purchaseService,
    CancellationToken cancellationToken) =>
{
    var result = await purchaseService.CompleteConfirmedPaymentAsync(notification, cancellationToken);

    return result.Response != null
        ? Results.Ok(result.Response)
        : Results.StatusCode(result.StatusCode);
});

app.Run();
