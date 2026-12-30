using System.Threading.Channels;
using FunEvents.Contracts;

namespace FunEvents.Payment.Service;

internal class DemoPaymentProvider : BackgroundService
{
    private readonly Channel<long> _paymentIds = Channel.CreateUnbounded<long>();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeSpan _callbackDelay;

    public DemoPaymentProvider(
        IHttpClientFactory httpClientFactory,
        TimeSpan callbackDelay)
    {
        _httpClientFactory = httpClientFactory;
        _callbackDelay = callbackDelay;
    }

    public void QueueConfirmation(long paymentId)
    {
        _paymentIds.Writer.TryWrite(paymentId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var paymentId in _paymentIds.Reader.ReadAllAsync(stoppingToken))
        {
            await Task.Delay(_callbackDelay, stoppingToken);

            var request = new PaymentProviderCallbackRequest
            {
                Status = PaymentState.Confirmed
            };
            var client = _httpClientFactory.CreateClient("PaymentCallback");

            try
            {
                using var response = await client.PostAsJsonAsync(
                    $"/v1/payments/{paymentId}/provider-callback",
                    request,
                    stoppingToken);
                response.EnsureSuccessStatusCode();
            }
            catch (HttpRequestException)
            {
            }
        }
    }
}
