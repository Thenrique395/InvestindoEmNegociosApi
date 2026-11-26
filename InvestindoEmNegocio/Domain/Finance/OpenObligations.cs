using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Domain.Finance;

/// <summary>
/// Regra única do que ainda é devido (COR-5, 2026-11-26). Antes, cada motor (projeção, risco,
/// insights, saldo real) tinha a sua: parcial contava pelo valor cheio (o pago saía duas vezes,
/// da conta e da projeção), antecipada sumia em alguns motores, e atrasado de mês anterior sumia
/// do saldo real quando o mês virava.
///
/// Regra:
/// - em aberto = Open, PartiallyPaid ou Anticipated (antecipar só muda o vencimento, não paga);
/// - valor devido = valor da parcela − pagamentos líquidos (estornos entram negativos), nunca &lt; 0;
/// - empréstimo: qualquer parcela não paga, pelo total − o já pago.
/// A janela de tempo ("até o fim do período, incluindo atrasados") é aplicada por quem lê.
/// </summary>
public static class OpenObligations
{
    public static bool IsOutstanding(InstallmentStatus status) =>
        status is InstallmentStatus.Open or InstallmentStatus.PartiallyPaid or InstallmentStatus.Anticipated;

    public static decimal Remaining(decimal amount, decimal netPaid) => Math.Max(amount - Math.Max(netPaid, 0m), 0m);

    public static bool IsOutstanding(LoanInstallment installment) => installment.Status != LoanInstallmentStatus.Paid;

    public static decimal Remaining(LoanInstallment installment) =>
        Math.Max(installment.TotalAmount - Math.Max(installment.PaidAmount, 0m), 0m);
}
