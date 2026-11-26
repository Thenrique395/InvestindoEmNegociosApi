using InvestindoEmNegocio.Application.DTOs;

namespace InvestindoEmNegocio.Application.Interfaces;

public interface ISubscriptionManagementService
{
    Task<SubscriptionChangeResponse> ChangeAsync(Guid userId, ChangeSubscriptionRequest request, CancellationToken cancellationToken = default);
    Task<SubscriptionChangeResponse> CancelAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<SubscriptionChangeResponse> RequestRefundAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<SubscriptionChangeResponse> RequestTrialAsync(Guid userId, CancellationToken cancellationToken = default);
    Task RetryPaymentAsync(Guid userId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Encerra a cobrança recorrente antes de excluir a conta (COR-8). Lança
    /// <see cref="Exceptions.AppProblemException"/> se o gateway não confirmar o cancelamento,
    /// para a exclusão não seguir deixando uma cobrança órfã.
    /// </summary>
    Task CancelForAccountDeletionAsync(Guid userId, CancellationToken cancellationToken = default);
}
