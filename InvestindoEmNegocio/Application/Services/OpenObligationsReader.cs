using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Finance;
using InvestindoEmNegocio.Domain.Repositories;

namespace InvestindoEmNegocio.Application.Services;

public sealed class OpenObligationsReader(
    IMoneyInstallmentRepository installmentRepository,
    IMoneyPaymentRepository paymentRepository,
    ILoanInstallmentRepository loanInstallmentRepository) : IOpenObligationsReader
{
    public async Task<IReadOnlyList<OpenObligation>> ListAsync(
        Guid userId,
        MoneyType type,
        DateOnly until,
        bool includeLoans = false,
        CancellationToken cancellationToken = default)
    {
        var installments = (await installmentRepository.ListByUserAsync(userId, null, null, until, type, cancellationToken) ?? [])
            .Where(i => OpenObligations.IsOutstanding(i.Status))
            .ToList();

        // Uma consulta para todos: o pagamento parcial (e o estorno) mudam o que ainda falta.
        var payments = installments.Count == 0
            ? []
            : await paymentRepository.ListByInstallmentIdsAsync(installments.Select(i => i.Id), cancellationToken) ?? [];
        var netPaid = payments
            .GroupBy(p => p.InstallmentId)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.PaidAmount));

        var result = installments
            .Select(i => new OpenObligation(i.DueDate, OpenObligations.Remaining(i.Amount, netPaid.GetValueOrDefault(i.Id)), Installment: i))
            .Where(o => o.Amount > 0m)
            .ToList();

        if (includeLoans && type == MoneyType.Expense)
        {
            var loans = await loanInstallmentRepository.ListByUserAsync(userId, cancellationToken) ?? [];
            result.AddRange(loans
                .Where(l => OpenObligations.IsOutstanding(l) && l.DueDate <= until)
                .Select(l => new OpenObligation(l.DueDate, OpenObligations.Remaining(l), LoanInstallment: l))
                .Where(o => o.Amount > 0m));
        }

        return result;
    }
}
