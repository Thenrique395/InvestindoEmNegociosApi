using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Application.Interfaces;

public interface IBillingSubscriptionSyncService
{
    Task SyncByExternalSubscriptionAsync(string subscriptionId, BillingCheckout? checkout, CancellationToken cancellationToken = default);
    Task SyncAsync(ProviderSubscriptionSnapshot subscription, string eventType, CancellationToken cancellationToken = default, BillingCheckout? knownCheckout = null);
    Task<BillingCheckout?> FindCheckoutByPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default);
    Task DowngradeUserAfterRefundAsync(BillingCheckout checkout, CancellationToken cancellationToken = default);
}
