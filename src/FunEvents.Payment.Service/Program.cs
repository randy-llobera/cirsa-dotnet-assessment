using FunEvents.Contracts;
using FunEvents.Payment.Service;
using FunEvents.Repository;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("FunEvents");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Set ConnectionStrings__FunEvents before starting the Payment Service outside Development.");
}

var bookingBaseUrl = builder.Configuration["Services:Booking:BaseUrl"];

if (string.IsNullOrWhiteSpace(bookingBaseUrl))
{
    throw new InvalidOperationException(
        "Set Services__Booking__BaseUrl before starting the Payment Service.");
}

var paymentBaseUrl = builder.Configuration["Services:Payment:BaseUrl"];

if (string.IsNullOrWhiteSpace(paymentBaseUrl))
{
    throw new InvalidOperationException(
        "Set Services__Payment__BaseUrl before starting the Payment Service.");
}

var callbackDelayMilliseconds = builder.Configuration.GetValue<int>(
    "DemoPaymentProvider:CallbackDelayMilliseconds");

if (callbackDelayMilliseconds <= 0)
{
    throw new InvalidOperationException(
        "DemoPaymentProvider:CallbackDelayMilliseconds must be greater than zero.");
}

builder.Services.AddDbContext<FunEventsDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddHttpClient("BookingCompletion", client =>
{
    client.BaseAddress = new Uri(bookingBaseUrl);
});
builder.Services.AddHttpClient("PaymentCallback", client =>
{
    client.BaseAddress = new Uri(paymentBaseUrl);
});
builder.Services.AddSingleton(provider => new DemoPaymentProvider(
    provider.GetRequiredService<IHttpClientFactory>(),
    TimeSpan.FromMilliseconds(callbackDelayMilliseconds)));
builder.Services.AddHostedService(provider => provider.GetRequiredService<DemoPaymentProvider>());
builder.Services.AddScoped<PaymentService>();

var app = builder.Build();

app.UseHttpsRedirection();

app.MapPost("/v1/payments", async (
    CreateOrRetrievePaymentRequest request,
    PaymentService paymentService,
    CancellationToken cancellationToken) =>
{
    var result = await paymentService.CreateOrRetrieveAsync(request, cancellationToken);

    return result.Response != null
        ? Results.Json(result.Response, statusCode: result.StatusCode)
        : Results.StatusCode(result.StatusCode);
});

app.MapGet("/v1/payments/{paymentId:long}", async (
    long paymentId,
    PaymentService paymentService,
    CancellationToken cancellationToken) =>
{
    var result = await paymentService.GetAsync(paymentId, cancellationToken);

    return result.Response != null
        ? Results.Ok(result.Response)
        : Results.StatusCode(result.StatusCode);
});

app.MapPost("/v1/payments/{paymentId:long}/provider-callback", async (
    long paymentId,
    PaymentProviderCallbackRequest request,
    PaymentService paymentService,
    CancellationToken cancellationToken) =>
{
    var result = await paymentService.ProcessProviderCallbackAsync(paymentId, request, cancellationToken);

    return result.Response != null
        ? Results.Json(result.Response, statusCode: result.StatusCode)
        : Results.StatusCode(result.StatusCode);
});

app.Run();
