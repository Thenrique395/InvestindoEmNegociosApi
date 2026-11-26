using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Application.Interfaces;

/// <summary>Uma obrigação ainda devida: parcela de plano ou de empréstimo, pelo saldo que falta.</summary>
public sealed record OpenObligation(DateOnly DueDate, decimal Amount, MoneyInstallment? Installment = null, LoanInstallment? LoanInstallment = null);

/// <summary>
/// Fonte única do "o que ainda é devido" para projeção, risco, insights e saldo real (COR-5).
/// Ver <see cref="Domain.Finance.OpenObligations"/> para a regra.
/// </summary>
public interface IOpenObligationsReader
{
    /// <param name="until">Inclui tudo com vencimento até esta data, inclusive atrasados de qualquer período.</param>
    /// <param name="includeLoans">Só faz sentido para despesas: soma as parcelas de empréstimo.</param>
    Task<IReadOnlyList<OpenObligation>> ListAsync(Guid userId, MoneyType type, DateOnly until, bool includeLoans = false, CancellationToken cancellationToken = default);
}
