using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Domain.Repositories;

public interface IMoneyPaymentRepository
{
    Task<MoneyPayment?> GetByIdAsync(Guid paymentId, Guid userId, CancellationToken cancellationToken = default);
    Task<List<MoneyPayment>> ListByInstallmentIdAsync(Guid installmentId, CancellationToken cancellationToken = default);
    Task<List<MoneyPayment>> ListByInstallmentIdsAsync(IEnumerable<Guid> installmentIds, CancellationToken cancellationToken = default);
    Task<decimal> SumPaidAmountAsync(Guid installmentId, CancellationToken cancellationToken = default);
    /// <summary>Inclui pagamentos com exclusão lógica: a chave continua reservada.</summary>
    Task<MoneyPayment?> GetByIdempotencyKeyAsync(Guid userId, string idempotencyKey, CancellationToken cancellationToken = default);
    Task AddAsync(MoneyPayment payment, CancellationToken cancellationToken = default);
    void RemoveRange(IEnumerable<MoneyPayment> payments);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
