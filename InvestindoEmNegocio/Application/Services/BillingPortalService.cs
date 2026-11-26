using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace InvestindoEmNegocio.Application.Services;

/// <summary>
/// O Mercado Pago não tem portal de cobrança hospedado: o "portal" leva para a tela de assinatura
/// do app, que cancela e troca de plano pela API própria. A troca de cartão ainda precisa de um
/// fluxo definido (ver decisão DEC-2).
/// </summary>
public sealed class BillingPortalService(
    IUserSubscriptionRepository userSubscriptionRepository,
    IOptions<MercadoPagoOptions> mercadoPagoOptions,
    IOptions<BillingOptions> billingOptions) : IBillingPortalService
{
    public async Task<BillingPortalSessionResponse> CreatePortalSessionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        _ = await userSubscriptionRepository.GetByUserIdAsync(userId, cancellationToken)
            ?? throw new AppProblemException("Assinatura não encontrada", "Nenhuma assinatura foi encontrada para este usuário.", StatusCodes.Status404NotFound);

        var frontendBase = mercadoPagoOptions.Value.FrontendBaseUrl.TrimEnd('/');
        return new BillingPortalSessionResponse($"{frontendBase}{billingOptions.Value.PortalReturnPath}");
    }
}
