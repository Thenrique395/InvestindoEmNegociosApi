namespace InvestindoEmNegocio.Application.Interfaces;

/// <summary>
/// Estado de uma assinatura no gateway de pagamento, em vocabulário genérico — usado para
/// reconciliação (webhook e robô) sem vazar o tipo do gateway para a camada de Application.
/// </summary>
public sealed record ProviderSubscriptionSnapshot(
    string ExternalId,
    string? CustomerId,
    string? Status,
    string? PriceId,
    DateTime? CurrentPeriodEnd,
    bool? CancelAtPeriodEnd,
    IReadOnlyDictionary<string, string>? Metadata);

/// <summary>
/// Leitura do estado de uma assinatura no gateway, para a reconciliação (webhook e robô de
/// expiração). Implementada pelo Mercado Pago, único gateway desde 2026-11-23 (DEC-2).
/// </summary>
public interface IPaymentProvider
{
    Task<ProviderSubscriptionSnapshot> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default);
}
